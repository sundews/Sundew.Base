// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AsyncLock.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Threading;

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// A lock for asynchronous code, which the flow that holds it can acquire again.
/// </summary>
/// <remarks>
/// <para>
/// The lock is held by a flow of execution and not by a thread: the code that acquired the lock and everything it calls can acquire the lock again without waiting.
/// The lock is released when each of its acquisitions has been disposed, after which the flows that wait for it acquire it in the order they asked.
/// It can be held 8,388,607 times at once: acquiring it once more throws a <see cref="LockRecursionException"/>.
/// </para>
/// <para>
/// The flow that holds the lock is recognized through the <see cref="ExecutionContext"/>, which has two consequences.
/// Acquire the lock in the method that needs it: when an async method acquires the lock and returns the result, its caller holds the lock without being recognized as the holder, and would wait for itself if it tried to acquire the lock again.
/// Everything that is started while the lock is held belongs to the flow that holds it, tasks and threads included: it acquires the lock without waiting for as long as the lock is held, so the lock does not keep code that runs concurrently within one flow apart.
/// </para>
/// <para>
/// A wait for the lock ends when the lock is acquired, when the timeout elapses or when cancellation is requested.
/// The methods that wait asynchronously return value tasks, which are awaited once: <see cref="ValueTask{TResult}.AsTask"/> gives a task for anything else.
/// The lock holds no resources that have to be released, so it is not disposable.
/// </para>
/// </remarks>
public sealed class AsyncLock
{
    private const int HoldBits = 23;
    private const long HoldMask = (1L << HoldBits) - 1;
    private const long WaitingFlag = 1L << HoldBits;
    private const long PeriodUnit = WaitingFlag << 1;
    private const long PeriodMask = -PeriodUnit;
    private const long NoPeriod = -1;
    private const string TooManyHoldsText = "The lock is held too many times at once.";

    // The owners that the flow of execution has asked a lock for, the most recent one first.
    // All locks share this one value of the execution context, and it is only changed when a flow starts to hold a lock or to wait for one: an owner that has ended stays until the flow asks for a lock again.
    private static readonly AsyncLocal<Owner?> FlowOwners = new();

#if NET9_0_OR_GREATER
    private System.Threading.Lock? gate;
#else
    private object? gate;
#endif

    // The period of holding that the lock is in, a flag that is set when owners wait for it, and how many times it is held.
    // Each time the lock is acquired while it is free or is passed on, a new period starts, and the owner with that period holds the lock.
    // The state changes atomically, so that the lock is acquired and released without the gate for as long as nobody waits. The gate guards the queue,
    // and once the flag is set the last hold is only released with the gate. The lock is free when it is not held and the flag is not set.
    private long state;
    private Waiter? firstWaiting;
    private Waiter? lastWaiting;

    // What became of a request for the lock.
    private enum Entry
    {
        Unavailable,
        Acquired,
        Reentered,
        Waiting,
    }

    // What a flow that has to wait for the lock is waiting for.
    private enum WaitFor
    {
        Signal,
        Hold,
        Result,
    }

    // The gate, which is created when it is first needed: a lock that nobody waits for does without it.
#if NET9_0_OR_GREATER
    private System.Threading.Lock Gate => Volatile.Read(ref this.gate) ?? Interlocked.CompareExchange(ref this.gate, new System.Threading.Lock(), null) ?? this.gate!;
#else
    private object Gate => Volatile.Read(ref this.gate) ?? Interlocked.CompareExchange(ref this.gate, new object(), null) ?? this.gate!;
#endif

    /// <summary>
    /// Tries to acquire the lock and waits asynchronously until it is acquired.
    /// </summary>
    /// <returns>A value task with the result, which converts to <c>true</c> when the lock was acquired and releases the lock when it is disposed.</returns>
    public ValueTask<LockResult> TryLockAsync()
    {
        return this.TryEnterAsync(Limit.None);
    }

    /// <summary>
    /// Tries to acquire the lock and waits asynchronously until it is acquired or cancellation is requested.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
    /// <returns>A value task with the result, which converts to <c>true</c> when the lock was acquired and releases the lock when it is disposed.</returns>
    public ValueTask<LockResult> TryLockAsync(CancellationToken cancellationToken)
    {
        return this.TryEnterAsync(new Limit(Timeout.InfiniteTimeSpan, cancellationToken));
    }

    /// <summary>
    /// Tries to acquire the lock and waits asynchronously until it is acquired or the timeout elapses.
    /// </summary>
    /// <param name="timeout">The time to wait for the lock: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
    /// <returns>A value task with the result, which converts to <c>true</c> when the lock was acquired and releases the lock when it is disposed.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    public ValueTask<LockResult> TryLockAsync(TimeSpan timeout)
    {
        return this.TryEnterAsync(new Limit(timeout, CancellationToken.None));
    }

    /// <summary>
    /// Tries to acquire the lock and waits asynchronously until it is acquired, the timeout elapses or cancellation is requested.
    /// </summary>
    /// <param name="timeout">The time to wait for the lock: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
    /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
    /// <returns>A value task with the result, which converts to <c>true</c> when the lock was acquired and releases the lock when it is disposed.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    public ValueTask<LockResult> TryLockAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        return this.TryEnterAsync(new Limit(timeout, cancellationToken));
    }

    /// <summary>
    /// Tries to acquire the lock and waits asynchronously until it is acquired or the cancellation ends the wait.
    /// </summary>
    /// <param name="cancellation">The cancellation, whose timeout and token end the wait.</param>
    /// <returns>A value task with the result, which converts to <c>true</c> when the lock was acquired and releases the lock when it is disposed.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    public ValueTask<LockResult> TryLockAsync(Cancellation cancellation)
    {
        return this.TryEnterAsync(new Limit(cancellation));
    }

    /// <summary>
    /// Acquires the lock and waits asynchronously until it is acquired.
    /// </summary>
    /// <returns>A value task with a disposable that releases the lock.</returns>
    public ValueTask<IDisposable> LockAsync()
    {
        return this.EnterAsync(Limit.None);
    }

    /// <summary>
    /// Acquires the lock and waits asynchronously until it is acquired or cancellation is requested.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
    /// <returns>A value task with a disposable that releases the lock.</returns>
    /// <exception cref="OperationCanceledException">Cancellation was requested before the lock was acquired.</exception>
    public ValueTask<IDisposable> LockAsync(CancellationToken cancellationToken)
    {
        return this.EnterAsync(new Limit(Timeout.InfiniteTimeSpan, cancellationToken));
    }

    /// <summary>
    /// Acquires the lock and waits asynchronously until it is acquired or the timeout elapses.
    /// </summary>
    /// <param name="timeout">The time to wait for the lock: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
    /// <returns>A value task with a disposable that releases the lock.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    /// <exception cref="LockNotAcquiredException">The timeout elapsed before the lock was acquired.</exception>
    public ValueTask<IDisposable> LockAsync(TimeSpan timeout)
    {
        return this.EnterAsync(new Limit(timeout, CancellationToken.None));
    }

    /// <summary>
    /// Acquires the lock and waits asynchronously until it is acquired, the timeout elapses or cancellation is requested.
    /// </summary>
    /// <param name="timeout">The time to wait for the lock: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
    /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
    /// <returns>A value task with a disposable that releases the lock.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    /// <exception cref="LockNotAcquiredException">The timeout elapsed before the lock was acquired.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested before the lock was acquired.</exception>
    public ValueTask<IDisposable> LockAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        return this.EnterAsync(new Limit(timeout, cancellationToken));
    }

    /// <summary>
    /// Acquires the lock and waits asynchronously until it is acquired or the cancellation ends the wait.
    /// </summary>
    /// <param name="cancellation">The cancellation, whose timeout and token end the wait.</param>
    /// <returns>A value task with a disposable that releases the lock.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    /// <exception cref="LockNotAcquiredException">The timeout elapsed before the lock was acquired.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested before the lock was acquired.</exception>
    public ValueTask<IDisposable> LockAsync(Cancellation cancellation)
    {
        return this.EnterAsync(new Limit(cancellation));
    }

    /// <summary>
    /// Tries to acquire the lock and blocks the thread until it is acquired.
    /// </summary>
    /// <returns>The result, which converts to <c>true</c> when the lock was acquired and releases the lock when it is disposed.</returns>
    public LockResult TryLock()
    {
        return this.TryEnter(Limit.None);
    }

    /// <summary>
    /// Tries to acquire the lock and blocks the thread until it is acquired or cancellation is requested.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
    /// <returns>The result, which converts to <c>true</c> when the lock was acquired and releases the lock when it is disposed.</returns>
    public LockResult TryLock(CancellationToken cancellationToken)
    {
        return this.TryEnter(new Limit(Timeout.InfiniteTimeSpan, cancellationToken));
    }

    /// <summary>
    /// Tries to acquire the lock and blocks the thread until it is acquired or the timeout elapses.
    /// </summary>
    /// <param name="timeout">The time to wait for the lock: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
    /// <returns>The result, which converts to <c>true</c> when the lock was acquired and releases the lock when it is disposed.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    public LockResult TryLock(TimeSpan timeout)
    {
        return this.TryEnter(new Limit(timeout, CancellationToken.None));
    }

    /// <summary>
    /// Tries to acquire the lock and blocks the thread until it is acquired, the timeout elapses or cancellation is requested.
    /// </summary>
    /// <param name="timeout">The time to wait for the lock: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
    /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
    /// <returns>The result, which converts to <c>true</c> when the lock was acquired and releases the lock when it is disposed.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    public LockResult TryLock(TimeSpan timeout, CancellationToken cancellationToken)
    {
        return this.TryEnter(new Limit(timeout, cancellationToken));
    }

    /// <summary>
    /// Tries to acquire the lock and blocks the thread until it is acquired or the cancellation ends the wait.
    /// </summary>
    /// <param name="cancellation">The cancellation, whose timeout and token end the wait.</param>
    /// <returns>The result, which converts to <c>true</c> when the lock was acquired and releases the lock when it is disposed.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    public LockResult TryLock(Cancellation cancellation)
    {
        return this.TryEnter(new Limit(cancellation));
    }

    /// <summary>
    /// Acquires the lock and blocks the thread until it is acquired.
    /// </summary>
    /// <returns>A disposable that releases the lock.</returns>
    public IDisposable Lock()
    {
        return this.Enter(Limit.None);
    }

    /// <summary>
    /// Acquires the lock and blocks the thread until it is acquired or cancellation is requested.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
    /// <returns>A disposable that releases the lock.</returns>
    /// <exception cref="OperationCanceledException">Cancellation was requested before the lock was acquired.</exception>
    public IDisposable Lock(CancellationToken cancellationToken)
    {
        return this.Enter(new Limit(Timeout.InfiniteTimeSpan, cancellationToken));
    }

    /// <summary>
    /// Acquires the lock and blocks the thread until it is acquired or the timeout elapses.
    /// </summary>
    /// <param name="timeout">The time to wait for the lock: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
    /// <returns>A disposable that releases the lock.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    /// <exception cref="LockNotAcquiredException">The timeout elapsed before the lock was acquired.</exception>
    public IDisposable Lock(TimeSpan timeout)
    {
        return this.Enter(new Limit(timeout, CancellationToken.None));
    }

    /// <summary>
    /// Acquires the lock and blocks the thread until it is acquired, the timeout elapses or cancellation is requested.
    /// </summary>
    /// <param name="timeout">The time to wait for the lock: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
    /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
    /// <returns>A disposable that releases the lock.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    /// <exception cref="LockNotAcquiredException">The timeout elapsed before the lock was acquired.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested before the lock was acquired.</exception>
    public IDisposable Lock(TimeSpan timeout, CancellationToken cancellationToken)
    {
        return this.Enter(new Limit(timeout, cancellationToken));
    }

    /// <summary>
    /// Acquires the lock and blocks the thread until it is acquired or the cancellation ends the wait.
    /// </summary>
    /// <param name="cancellation">The cancellation, whose timeout and token end the wait.</param>
    /// <returns>A disposable that releases the lock.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    /// <exception cref="LockNotAcquiredException">The timeout elapsed before the lock was acquired.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested before the lock was acquired.</exception>
    public IDisposable Lock(Cancellation cancellation)
    {
        return this.Enter(new Limit(cancellation));
    }

    // Releases one hold of the owner. When it was the last one, the lock is free, or passes to the owner that has waited the longest.
    internal void Exit(Owner exitingOwner)
    {
        var current = Volatile.Read(ref this.state);
        while ((current & HoldMask) > 1 || (current & WaitingFlag) == 0)
        {
            Debug.Assert(exitingOwner.IsOwner(this, current & PeriodMask) && (current & HoldMask) > 0, "Only the owner of the lock can release it.");
            var observed = Interlocked.CompareExchange(ref this.state, current - 1, current);
            if (observed == current)
            {
                if ((current & HoldMask) == 1)
                {
                    exitingOwner.End();
                }

                return;
            }

            current = observed;
        }

        this.PassOn(exitingOwner);
    }

    // Gets the period that follows the one in the state. After the last period the first one follows, which no owner that is still in an execution context has, because an owner gives up its period when it ends.
    private static long GetNextPeriod(long state)
    {
        return unchecked((state & PeriodMask) + PeriodUnit);
    }

    private static CancellationTokenRegistration WithdrawWhenCanceled(Waiter waitingOwner, CancellationToken cancellationToken)
    {
        if (!cancellationToken.CanBeCanceled)
        {
            return default;
        }

#if NET6_0_OR_GREATER
        return cancellationToken.UnsafeRegister(static state => ((Waiter)state!).Withdraw(), waitingOwner);
#else
        return cancellationToken.Register(static state => ((Waiter)state!).Withdraw(), waitingOwner, false);
#endif
    }

    private static Timer WithdrawWhenElapsed(Waiter waitingOwner, TimeSpan timeout)
    {
        return new Timer(static state => ((Waiter)state!).Withdraw(), waitingOwner, timeout, Timeout.InfiniteTimeSpan);
    }

    private ValueTask<LockResult> TryEnterAsync(in Limit limit)
    {
        var owner = this.Request(limit, limit.EndsThroughCancellation ? WaitFor.Signal : WaitFor.Result, out var entry);
        if (entry != Entry.Waiting)
        {
            return new ValueTask<LockResult>(new LockResult(owner));
        }

        return new ValueTask<LockResult>(owner is ResultWaiter resultWaiter
            ? this.WaitWithLimitAsync(resultWaiter, resultWaiter.Result, limit)
            : this.WaitToTryEnterAsync((SignalWaiter)owner!, limit));
    }

    private ValueTask<IDisposable> EnterAsync(in Limit limit)
    {
        var owner = this.Request(limit, limit.EndsThroughCancellation ? WaitFor.Signal : WaitFor.Hold, out var entry);
        switch (entry)
        {
            case Entry.Acquired:
                return new ValueTask<IDisposable>(owner!);
            case Entry.Reentered:
                return new ValueTask<IDisposable>(new Releaser(owner!));
            default:
                return new ValueTask<IDisposable>(owner is HoldWaiter holdWaiter
                    ? this.WaitWithLimitAsync(holdWaiter, holdWaiter.Hold, limit)
                    : this.WaitToEnterAsync((SignalWaiter?)owner, limit));
        }
    }

    private LockResult TryEnter(in Limit limit)
    {
        var owner = this.Request(limit, WaitFor.Signal, out var entry);
        return new LockResult(entry != Entry.Waiting || this.Wait((SignalWaiter)owner!, limit, false) ? owner : null);
    }

    private IDisposable Enter(in Limit limit)
    {
        var owner = this.Request(limit, WaitFor.Signal, out var entry);
        switch (entry)
        {
            case Entry.Acquired:
                return owner!;
            case Entry.Reentered:
                return new Releaser(owner!);
            case Entry.Waiting:
                this.Wait((SignalWaiter)owner!, limit, true);
                return owner!;
            default:
                throw limit.CreateNotAcquiredException(null);
        }
    }

    // Requests the lock for the calling flow.
    // Returns the owner that holds the lock for the flow, the owner that waits for it, or null when the lock is not available and the limit rules out waiting.
    private Owner? Request(in Limit limit, WaitFor waitFor, out Entry entry)
    {
        if (limit.Token.IsCancellationRequested)
        {
            entry = Entry.Unavailable;
            return null;
        }

        var flowOwners = FlowOwners.Value;
        var current = Volatile.Read(ref this.state);
        while (true)
        {
            long observed;
            var holds = current & HoldMask;
            if ((current & (HoldMask | WaitingFlag)) == 0)
            {
                // The lock is free, and nobody waits for it, because releasing the lock passes it on to the owner that has waited the longest.
                // The owner gets its period before the lock is in it: an owner must never be taken for the owner of a period that is not its own.
                var period = GetNextPeriod(current);
                var newOwner = new Owner(this, this.GetOuterOwners(flowOwners), period);
                observed = Interlocked.CompareExchange(ref this.state, period | 1, current);
                if (observed == current)
                {
                    // This is the only point at which the execution context of the caller can be changed, which is why the methods that acquire the lock are not async.
                    FlowOwners.Value = newOwner;
                    entry = Entry.Acquired;
                    return newOwner;
                }
            }
            else if (holds != 0 && this.FindOwner(flowOwners, current & PeriodMask) is { } owner)
            {
                if (holds == HoldMask)
                {
                    throw new LockRecursionException(TooManyHoldsText);
                }

                observed = Interlocked.CompareExchange(ref this.state, current + 1, current);
                if (observed == current)
                {
                    entry = Entry.Reentered;
                    return owner;
                }
            }
            else if (limit.Timeout == TimeSpan.Zero)
            {
                entry = Entry.Unavailable;
                return null;
            }
            else
            {
                var waitingOwner = this.TryEnqueue(flowOwners, waitFor, limit);
                if (waitingOwner != null)
                {
                    // The owner is set before the lock is granted to it, for the same reason. An owner that waits is not recognized as the holder: only the owner that the lock was granted to is.
                    FlowOwners.Value = waitingOwner;
                    entry = Entry.Waiting;
                    return waitingOwner;
                }

                observed = Volatile.Read(ref this.state);
            }

            current = observed;
        }
    }

    // Lines up an owner for the lock, which another owner holds. Returns null when the lock is no longer held, in which case it has to be requested again.
    // The gate makes the caller wait while the lock is passed on, after which another owner holds it.
    private Waiter? TryEnqueue(Owner? flowOwners, WaitFor waitFor, in Limit limit)
    {
        lock (this.Gate)
        {
            var current = Volatile.Read(ref this.state);
            while ((current & HoldMask) != 0)
            {
                // Once the flag is set, the last hold can only be released with the gate, so the lock stays held until the owner is in the queue.
                if ((current & WaitingFlag) != 0 || Interlocked.CompareExchange(ref this.state, current | WaitingFlag, current) == current)
                {
                    var outerOwners = this.GetOuterOwners(flowOwners);
                    Waiter waitingOwner = waitFor switch
                    {
                        WaitFor.Hold => new HoldWaiter(this, outerOwners, limit.CreateLimiter()),
                        WaitFor.Result => new ResultWaiter(this, outerOwners, limit.CreateLimiter()),
                        _ => new SignalWaiter(this, outerOwners),
                    };
                    this.Append(waitingOwner);
                    return waitingOwner;
                }

                current = Volatile.Read(ref this.state);
            }

            return null;
        }
    }

    // Finds the owner among the owners of a flow that holds this lock in the given period.
    private Owner? FindOwner(Owner? flowOwners, long period)
    {
        while (flowOwners != null && !flowOwners.IsOwner(this, period))
        {
            flowOwners = flowOwners.Outer;
        }

        return flowOwners;
    }

    // Gets the owners of a flow that a new owner of this lock is put in front of.
    // The most recent owners are left out when they have ended, which keeps the owners of a flow from piling up, or when they asked for this lock, because the new owner takes their place.
    private Owner? GetOuterOwners(Owner? flowOwners)
    {
        while (flowOwners != null && flowOwners.IsReplacedByOwnerOf(this))
        {
            flowOwners = flowOwners.Outer;
        }

        return flowOwners;
    }

    private async Task<LockResult> WaitToTryEnterAsync(SignalWaiter waitingOwner, Limit limit)
    {
        using var withdrawal = this.WithdrawAtLimit(waitingOwner, limit);
        return new LockResult(await waitingOwner.Acquisition.ConfigureAwait(false) ? waitingOwner : null);
    }

    private async Task<IDisposable> WaitToEnterAsync(SignalWaiter? waitingOwner, Limit limit)
    {
        if (waitingOwner == null)
        {
            throw limit.CreateNotAcquiredException(null);
        }

        using var withdrawal = this.WithdrawAtLimit(waitingOwner, limit);
        if (await waitingOwner.Acquisition.ConfigureAwait(false))
        {
            return waitingOwner;
        }

        throw limit.CreateNotAcquiredException(withdrawal.Enabler);
    }

    // Blocks the thread until the lock is granted to the waiting owner or the limit is reached, and returns whether the lock was acquired.
    private bool Wait(SignalWaiter waitingOwner, in Limit limit, bool isRequired)
    {
        Cancellation.Enabler? enabler = null;
        var isSettled = false;
        try
        {
            enabler = limit.EnableCancellation();
            bool isAcquired;
            try
            {
                isAcquired = waitingOwner.Wait(limit.TimeoutMilliseconds, enabler?.Token ?? limit.Token);
            }
            catch (OperationCanceledException)
            {
                isAcquired = false;
            }

            // The lock can be granted at the moment the wait ends. The request can then no longer be withdrawn, and the lock is acquired after all.
            isAcquired = isAcquired || !this.TryWithdraw(waitingOwner);
            isSettled = true;
            if (!isAcquired && isRequired)
            {
                throw limit.CreateNotAcquiredException(enabler);
            }

            return isAcquired;
        }
        finally
        {
            if (!isSettled)
            {
                this.Abandon(waitingOwner);
            }

            enabler?.Dispose();
        }
    }

    // Arranges for the wait of the owner to end when its timeout elapses or cancellation is requested, and returns the wait.
    private Task<TResult> WaitWithLimitAsync<TResult>(Waiter waitingOwner, Task<TResult> wait, in Limit limit)
    {
        var limiter = waitingOwner.Limiter;
        if (limiter == null)
        {
            return wait;
        }

        CancellationTokenRegistration registration = default;
        Timer? timer = null;
        Exception? failure = null;
        try
        {
            registration = WithdrawWhenCanceled(waitingOwner, limiter.CancellationToken);
            timer = limit.HasTimeout ? WithdrawWhenElapsed(waitingOwner, limit.Timeout) : null;
        }
        catch (Exception exception)
        {
            failure = exception;
        }

        // Whoever ends the wait releases what was set up to end it, and has to know about it: the limiter gets it with the gate while the owner waits.
        // A wait that has ended already has nothing left to end, and a wait that cannot get its limit is withdrawn.
        lock (this.Gate)
        {
            if (!waitingOwner.IsWaiting)
            {
                failure = null;
            }
            else if (failure == null)
            {
                limiter.Set(registration, timer);
                return wait;
            }
            else
            {
                this.Remove(waitingOwner);
                waitingOwner.End();
            }
        }

        timer?.Dispose();
        registration.Dispose();
        return failure == null ? wait : Task.FromException<TResult>(failure);
    }

    // Arranges for the request of the waiting owner to be withdrawn when the cancellation ends the wait, until the result is disposed.
    private Withdrawal WithdrawAtLimit(SignalWaiter waitingOwner, Limit limit)
    {
        Cancellation.Enabler? enabler = null;
        try
        {
            enabler = limit.EnableCancellation();
            return new Withdrawal(enabler, WithdrawWhenCanceled(waitingOwner, enabler?.Token ?? limit.Token));
        }
        catch
        {
            enabler?.Dispose();
            this.Abandon(waitingOwner);
            throw;
        }
    }

    // Releases a hold of the owner with the gate, which the last hold requires when owners wait: the lock passes to the owner that has waited the longest.
    private void PassOn(Owner exitingOwner)
    {
        Waiter? nextOwner;
        lock (this.Gate)
        {
            // In the meantime a flow of the owner can have acquired the lock, so that this is no longer the last hold.
            long current;
            do
            {
                current = Volatile.Read(ref this.state);
            }
            while (Interlocked.CompareExchange(ref this.state, current - 1, current) != current);

            if ((current & HoldMask) != 1)
            {
                return;
            }

            // The lock is no longer held but still has the flag, so that it can be neither acquired nor acquired again: its state is in the hands of this thread until it is passed on.
            // The owners that waited can have withdrawn, in which case the lock is free.
            nextOwner = this.firstWaiting;
            if (nextOwner == null)
            {
                Volatile.Write(ref this.state, current & PeriodMask);
            }
            else
            {
                // The owner gets its period before the lock is in it: an owner must never be taken for the owner of a period that is not its own.
                var period = GetNextPeriod(current);
                this.Remove(nextOwner);
                nextOwner.HoldIn(period);
                Volatile.Write(ref this.state, period | (this.firstWaiting == null ? 0 : WaitingFlag) | 1);
            }
        }

        exitingOwner.End();
        nextOwner?.Admit();
    }

    // Takes the owner out of the queue. Returns false when it no longer waits: the lock was granted to it or its request was withdrawn before.
    private bool TryWithdraw(Waiter waitingOwner)
    {
        lock (this.Gate)
        {
            if (!waitingOwner.IsWaiting)
            {
                return false;
            }

            this.Remove(waitingOwner);
            waitingOwner.End();
        }

        waitingOwner.Refuse();
        return true;
    }

    // Gives up a request whose wait failed: it is withdrawn, or the lock is released when it was granted in the meantime.
    // Nothing else withdraws the request of an owner that waits for a signal, so when it no longer waits the lock was granted to it.
    private void Abandon(SignalWaiter waitingOwner)
    {
        if (!this.TryWithdraw(waitingOwner))
        {
            this.Exit(waitingOwner);
        }
    }

    private void Append(Waiter waitingOwner)
    {
        var last = this.lastWaiting;
        if (last == null)
        {
            this.firstWaiting = waitingOwner;
        }
        else
        {
            last.Next = waitingOwner;
            waitingOwner.Previous = last;
        }

        this.lastWaiting = waitingOwner;
        waitingOwner.IsWaiting = true;
    }

    private void Remove(Waiter waitingOwner)
    {
        var previous = waitingOwner.Previous;
        var next = waitingOwner.Next;
        if (previous == null)
        {
            this.firstWaiting = next;
        }
        else
        {
            previous.Next = next;
        }

        if (next == null)
        {
            this.lastWaiting = previous;
        }
        else
        {
            next.Previous = previous;
        }

        waitingOwner.Previous = null;
        waitingOwner.Next = null;
        waitingOwner.IsWaiting = false;
    }

    // The limit of a wait for the lock: a timeout and a cancellation token, which belong to a Cancellation when the caller passed one.
    private readonly struct Limit
    {
        private const string InvalidTimeoutText = "The timeout must be Timeout.InfiniteTimeSpan, or between zero and int.MaxValue milliseconds.";

        private readonly Cancellation cancellation;
        private readonly bool isCancellation;

        public Limit(TimeSpan timeout, CancellationToken cancellationToken)
        {
            this.Timeout = GetTimeout(timeout, nameof(timeout));
            this.Token = cancellationToken;
            this.cancellation = default;
            this.isCancellation = false;
        }

        public Limit(Cancellation cancellation)
        {
            this.Timeout = GetTimeout(cancellation.Timeout, nameof(cancellation));
            this.Token = cancellation.Token;
            this.cancellation = cancellation;
            this.isCancellation = true;
        }

        public static Limit None => new(System.Threading.Timeout.InfiniteTimeSpan, CancellationToken.None);

        public TimeSpan Timeout { get; }

        public CancellationToken Token { get; }

        public int TimeoutMilliseconds => this.HasTimeout ? (int)this.Timeout.TotalMilliseconds : System.Threading.Timeout.Infinite;

        public bool HasTimeout => this.Timeout != System.Threading.Timeout.InfiniteTimeSpan;

        // Whether the wait can end before the lock is acquired.
        public bool CanEnd => this.HasTimeout || this.Token.CanBeCanceled;

        // Whether a Cancellation ends the wait, which has its own deadline and tells why it ended the wait.
        public bool EndsThroughCancellation => this.isCancellation && this.CanEnd;

        // Creates what ends a wait that does not block a thread, unless nothing ends it. A wait that a Cancellation ends has no limiter.
        public Limiter? CreateLimiter()
        {
            return this.CanEnd ? new Limiter(this.Token) : null;
        }

        // Starts the cancellation that ends the wait, when a Cancellation does.
        // It is enabled so that the wait shares its deadline and is cancelled along with the other operations that use it.
        public Cancellation.Enabler? EnableCancellation()
        {
            return this.EndsThroughCancellation ? this.cancellation.EnableCancellation() : null;
        }

        // Creates the exception that tells why the lock was not acquired: cancellation was requested or the timeout elapsed.
        public Exception CreateNotAcquiredException(Cancellation.Enabler? enabler)
        {
            if (enabler == null && this.isCancellation)
            {
                using var reasonEnabler = this.cancellation.EnableCancellation(false);
                return this.CreateNotAcquiredException(reasonEnabler, reasonEnabler.CancelReason);
            }

            return this.CreateNotAcquiredException(enabler, enabler?.CancelReason);
        }

        private static TimeSpan GetTimeout(TimeSpan timeout, string parameterName)
        {
            if (timeout == System.Threading.Timeout.InfiniteTimeSpan)
            {
                return timeout;
            }

            if (timeout < TimeSpan.Zero || timeout.TotalMilliseconds > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(parameterName, timeout, InvalidTimeoutText);
            }

            // A timeout of less than a millisecond is too short to wait for.
            return timeout.Ticks < TimeSpan.TicksPerMillisecond ? TimeSpan.Zero : timeout;
        }

        private Exception CreateNotAcquiredException(Cancellation.Enabler? enabler, CancelReason? cancelReason)
        {
            if (cancelReason == CancelReason.Timeout)
            {
                return new LockNotAcquiredException();
            }

            if (this.Token.IsCancellationRequested)
            {
                return new OperationCanceledException(this.Token);
            }

            return enabler != null && cancelReason.HasValue ? new OperationCanceledException(enabler.Token) : new LockNotAcquiredException();
        }
    }

    // Withdraws the request of a waiting owner when the limit of its wait is reached, until it is disposed.
    private readonly struct Withdrawal : IDisposable
    {
        private readonly CancellationTokenRegistration registration;

        public Withdrawal(Cancellation.Enabler? enabler, CancellationTokenRegistration registration)
        {
            this.Enabler = enabler;
            this.registration = registration;
        }

        public Cancellation.Enabler? Enabler { get; }

        public void Dispose()
        {
            this.registration.Dispose();
            this.Enabler?.Dispose();
        }
    }

    // A flow of execution that holds the lock or waits for it. A flow carries its owners in the execution context, which is how a lock recognizes its holder: by the owner of the period that the lock is in.
    // An owner is used for one period of holding the lock, so an owner that is left in an execution context can never hold the lock again.
    // The owner is also what the first acquisition of its period returns: disposing it releases that hold.
    internal class Owner : IDisposable
    {
        private AsyncLock? asyncLock;
        private long period;
        private int isFirstHoldReleased;

        public Owner(AsyncLock asyncLock, Owner? outer, long period)
        {
            this.asyncLock = asyncLock;
            this.Outer = outer;
            this.period = period;
        }

        // The owners that the flow asked a lock for before this one.
        public Owner? Outer { get; }

        // The lock that the owner holds or waits for, which is null once the owner has ended.
        protected AsyncLock? AsyncLock => Volatile.Read(ref this.asyncLock);

        // Tells whether the owner holds the lock in the given period.
        public bool IsOwner(AsyncLock asyncLock, long period)
        {
            return ReferenceEquals(this.asyncLock, asyncLock) && Volatile.Read(ref this.period) == period;
        }

        // Tells whether a new owner of the lock takes the place of this owner among the owners of a flow: when this owner has ended or asked for the same lock.
        public bool IsReplacedByOwnerOf(AsyncLock asyncLock)
        {
            var ownLock = this.asyncLock;
            return ownLock == null || ReferenceEquals(ownLock, asyncLock);
        }

        // Makes the owner the holder of the lock in the given period, which happens when the lock is passed on to an owner that waits.
        public void HoldIn(long period)
        {
            Volatile.Write(ref this.period, period);
        }

        // Ends the owner, which has released the lock or has given up waiting for it.
        public void End()
        {
            Volatile.Write(ref this.asyncLock, null);
        }

        // Releases one hold of the owner, which only ends when all of its holds are released: until then it has its lock.
        public void Exit()
        {
            this.asyncLock!.Exit(this);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this.isFirstHoldReleased, 1) == 0)
            {
                this.Exit();
            }
        }
    }

    // An owner that waits for the lock. Its place in the queue is guarded by the gate of the lock.
    // A flow that waits must not continue inside the call that grants it the lock or withdraws its request, so the continuations of a wait run asynchronously.
    private abstract class Waiter : Owner
    {
        protected Waiter(AsyncLock asyncLock, Owner? outer, Limiter? limiter)
            : base(asyncLock, outer, NoPeriod)
        {
            this.Limiter = limiter;
        }

        // What ends the wait at its limit, which is null when nothing does or when the flow that waits sees to it.
        public Limiter? Limiter { get; }

        public Waiter? Previous { get; set; }

        public Waiter? Next { get; set; }

        public bool IsWaiting { get; set; }

        // Lets the flow continue as the holder of the lock, which was granted to the owner.
        public abstract void Admit();

        // Lets the flow continue without the lock, because its request was withdrawn.
        public abstract void Refuse();

        // Withdraws the request because the limit of the wait is reached, unless the wait has ended.
        public void Withdraw()
        {
            this.AsyncLock?.TryWithdraw(this);
        }
    }

    // Waits for the lock with a signal that tells whether it was acquired: the wait of a thread that blocks, and a wait that a Cancellation can end.
    private sealed class SignalWaiter : Waiter
    {
        private readonly TaskCompletionSource<bool> acquisition = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public SignalWaiter(AsyncLock asyncLock, Owner? outer)
            : base(asyncLock, outer, null)
        {
        }

        public Task<bool> Acquisition => this.acquisition.Task;

        public override void Admit()
        {
            this.acquisition.TrySetResult(true);
        }

        public override void Refuse()
        {
            this.acquisition.TrySetResult(false);
        }

        public bool Wait(int millisecondsTimeout, CancellationToken cancellationToken)
        {
            var task = this.acquisition.Task;
            return task.Wait(millisecondsTimeout, cancellationToken) && task.Result;
        }
    }

    // Waits for the lock on behalf of LockAsync and completes its task.
    private sealed class HoldWaiter : Waiter
    {
        private readonly TaskCompletionSource<IDisposable> hold = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public HoldWaiter(AsyncLock asyncLock, Owner? outer, Limiter? limiter)
            : base(asyncLock, outer, limiter)
        {
        }

        public Task<IDisposable> Hold => this.hold.Task;

        public override void Admit()
        {
            this.Limiter?.Release();
            this.hold.TrySetResult(this);
        }

        // The wait ended because cancellation was requested, or else because the timeout elapsed.
        public override void Refuse()
        {
            var limiter = this.Limiter;
            limiter?.Release();
            if (limiter != null && limiter.CancellationToken.IsCancellationRequested)
            {
                this.hold.TrySetCanceled(limiter.CancellationToken);
            }
            else
            {
                this.hold.TrySetException(new LockNotAcquiredException());
            }
        }
    }

    // Waits for the lock on behalf of TryLockAsync and completes its task.
    private sealed class ResultWaiter : Waiter
    {
        private readonly TaskCompletionSource<LockResult> result = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ResultWaiter(AsyncLock asyncLock, Owner? outer, Limiter? limiter)
            : base(asyncLock, outer, limiter)
        {
        }

        public Task<LockResult> Result => this.result.Task;

        public override void Admit()
        {
            this.Limiter?.Release();
            this.result.TrySetResult(new LockResult(this));
        }

        public override void Refuse()
        {
            this.Limiter?.Release();
            this.result.TrySetResult(new LockResult(null));
        }
    }

    // Ends the wait of an owner that does not block a thread, when its timeout elapses or cancellation is requested.
    private sealed class Limiter
    {
        private CancellationTokenRegistration registration;
        private Timer? timer;

        public Limiter(CancellationToken cancellationToken)
        {
            this.CancellationToken = cancellationToken;
        }

        public CancellationToken CancellationToken { get; }

        // Takes what was set up to end the wait, which requires the gate of the lock and that the owner waits.
        public void Set(CancellationTokenRegistration registration, Timer? timer)
        {
            this.registration = registration;
            this.timer = timer;
        }

        // Releases what was set up to end the wait, which whoever ended the wait does.
        public void Release()
        {
            this.timer?.Dispose();
            this.registration.Dispose();
        }
    }

    // Releases a hold of an owner that held the lock already.
    private sealed class Releaser : IDisposable
    {
        private readonly Owner owner;
        private int isReleased;

        public Releaser(Owner owner)
        {
            this.owner = owner;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this.isReleased, 1) == 0)
            {
                this.owner.Exit();
            }
        }
    }
}
