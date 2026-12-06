// --------------------------------------------------------------------------------------------------------------------
// <copyright file="MultiLock{TKey}.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Threading;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// A lock for several things at once: it is acquired for a set of keys, and two flows keep each other out only when their sets share a key.
/// </summary>
/// <typeparam name="TKey">The type of the keys.</typeparam>
/// <remarks>
/// <para>
/// A set is acquired as a whole or not at all: while a request waits it takes none of the keys it asks for, so requests that ask for everything at once cannot wait for each other in a circle.
/// Requests that share a key acquire their sets in the order they asked. A request passes the requests that wait only when it shares no key with any of them, so a request for many keys is not kept waiting by later requests for some of them.
/// </para>
/// <para>
/// A key is held by a flow of execution and not by a thread: the code that acquired a set and everything it calls can acquire its keys again without waiting, alone or as part of another set.
/// A key is released when each of its acquisitions has been disposed.
/// When a flow asks for keys it holds together with keys it does not hold, it acquires the first again at once and waits for the others as a whole.
/// It then waits while it holds keys, which is what makes a deadlock possible: ask for everything a piece of code needs in one acquisition.
/// </para>
/// <para>
/// The flow that holds a key is recognized through the <see cref="ExecutionContext"/>, which has two consequences.
/// Acquire a set in the method that needs it: when an async method acquires a set and returns the result, its caller holds the keys without being recognized as the holder, and would wait for itself if it asked for one of them again.
/// Everything that is started while a key is held belongs to the flow that holds it, tasks and threads included: it acquires the key without waiting for as long as the key is held, so the lock does not keep code that runs concurrently within one flow apart.
/// </para>
/// <para>
/// Keys are told apart by the equality comparer of the lock, and neither the lock nor a flow refers to a key that is not held or waited for.
/// A wait ends when the set is acquired, when the timeout elapses or when cancellation is requested.
/// The methods that wait asynchronously return value tasks, which are awaited once: <see cref="ValueTask{TResult}.AsTask"/> gives a task for anything else.
/// The methods that take keys take them first, as a span such as <c>[one, two]</c> or an array, and a limit of the wait after them. The methods of the lock need at least one key, while <see cref="For"/> accepts a set without keys.
/// The lock holds no resources that have to be released, so it is not disposable.
/// </para>
/// </remarks>
public class MultiLock<TKey>
    where TKey : notnull
{
    private const int LinearSearchLimit = 16;
    private const string NullKeyText = "A key cannot be null.";
    private const string NoKeysGivenText = "At least one key has to be given. Acquire a set that can be empty through For.";
    private const string NoIdentityText = "Value types and strings cannot be locked by reference: a value type is boxed anew by every call, and strings with the same text can be different objects. Use a MultiLock<TKey> to lock by value.";

    // The owners that the flow of execution has asked locks of this key type for, the most recent one first.
    // The locks share this one value of the execution context, and it is only changed when a flow takes keys or starts to wait for them: an owner that has ended stays until the flow asks again.
    private static readonly AsyncLocal<Owner?> FlowOwners = new();
    private static readonly TKey[] NoKeys = [];
    private static readonly Link[] NoLinks = [];

    private readonly IEqualityComparer<TKey> comparer;
    private readonly bool isByReference;

    // The keys that are held, each with the owner that took it and the number of times the flow of that owner has acquired it again. A flow holds a key when it carries the owner of the key.
    private readonly Dictionary<TKey, KeyHold> held;

    // The gate guards the keys that are held and the queues. It is only held for the moment it takes to change them.
#if NET9_0_OR_GREATER
    private readonly System.Threading.Lock gate = new();
#else
    private readonly object gate = new();
#endif

    // The requests that wait, per key and in the order they asked. A key that nobody waits for has no queue.
    private Dictionary<TKey, KeyQueue>? wanted;

    // How many holds there are on top of the hold of the acquisition that took a key, because flows acquired keys again.
    // While there are none, releasing a hold of a key frees the key, which takes no look at the key first.
    private int reentries;

    /// <summary>
    /// Initializes a new instance of the <see cref="MultiLock{TKey}"/> class.
    /// </summary>
    public MultiLock()
        : this(null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MultiLock{TKey}"/> class.
    /// </summary>
    /// <param name="comparer">The equality comparer that tells keys apart, or <c>null</c> for the default equality comparer of the key type.</param>
    public MultiLock(IEqualityComparer<TKey>? comparer)
        : this(comparer ?? EqualityComparer<TKey>.Default, false)
    {
    }

    private protected MultiLock(IEqualityComparer<TKey> comparer, bool isByReference)
    {
        this.comparer = comparer;
        this.isByReference = isByReference;
        this.held = new Dictionary<TKey, KeyHold>(comparer);
    }

    // What became of a request for a set.
    private enum Entry
    {
        Unavailable,
        Acquired,
        Reentered,
        Waiting,
    }

    // What a request that has to wait is waiting for.
    private enum WaitFor
    {
        Signal,
        Hold,
        Result,
    }

    /// <summary>
    /// Gets the set of the given keys, which is acquired and released as a whole. A set can be kept and acquired any number of times.
    /// </summary>
    /// <param name="keys">The keys, which can be none. A key that occurs more than once counts once, and the set does not change when the memory of the keys does.</param>
    /// <returns>The set.</returns>
    /// <exception cref="ArgumentException">A key is <c>null</c> or cannot be a key of this lock.</exception>
    public LockSet For(ReadOnlySpan<TKey> keys)
    {
        return new LockSet(this, this.GetDistinctKeys(keys));
    }

    /// <summary>
    /// Tries to acquire the set of the given keys and waits asynchronously until it is acquired.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <returns>A value task with the result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    public ValueTask<MultiLockResult> TryLockAsync(ReadOnlySpan<TKey> keys)
    {
        return this.TryEnterAsync(this.GetKeysToLock(keys), Limit.None);
    }

    /// <summary>
    /// Tries to acquire the set of the given keys and waits asynchronously until it is acquired or cancellation is requested.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
    /// <returns>A value task with the result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    public ValueTask<MultiLockResult> TryLockAsync(ReadOnlySpan<TKey> keys, CancellationToken cancellationToken)
    {
        return this.TryEnterAsync(this.GetKeysToLock(keys), new Limit(Timeout.InfiniteTimeSpan, cancellationToken));
    }

    /// <summary>
    /// Tries to acquire the set of the given keys and waits asynchronously until it is acquired or the timeout elapses.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <param name="timeout">The time to wait for the set: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
    /// <returns>A value task with the result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    public ValueTask<MultiLockResult> TryLockAsync(ReadOnlySpan<TKey> keys, TimeSpan timeout)
    {
        return this.TryEnterAsync(this.GetKeysToLock(keys), new Limit(timeout, CancellationToken.None));
    }

    /// <summary>
    /// Tries to acquire the set of the given keys and waits asynchronously until it is acquired, the timeout elapses or cancellation is requested.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <param name="timeout">The time to wait for the set: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
    /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
    /// <returns>A value task with the result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    public ValueTask<MultiLockResult> TryLockAsync(ReadOnlySpan<TKey> keys, TimeSpan timeout, CancellationToken cancellationToken)
    {
        return this.TryEnterAsync(this.GetKeysToLock(keys), new Limit(timeout, cancellationToken));
    }

    /// <summary>
    /// Tries to acquire the set of the given keys and waits asynchronously until it is acquired or the cancellation ends the wait.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <param name="cancellation">The cancellation, whose timeout and token end the wait.</param>
    /// <returns>A value task with the result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    public ValueTask<MultiLockResult> TryLockAsync(ReadOnlySpan<TKey> keys, Cancellation cancellation)
    {
        return this.TryEnterAsync(this.GetKeysToLock(keys), new Limit(cancellation));
    }

    /// <summary>
    /// Acquires the set of the given keys and waits asynchronously until it is acquired.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <returns>A value task with a disposable that releases the keys.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    public ValueTask<IDisposable> LockAsync(ReadOnlySpan<TKey> keys)
    {
        return this.EnterAsync(this.GetKeysToLock(keys), Limit.None);
    }

    /// <summary>
    /// Acquires the set of the given keys and waits asynchronously until it is acquired or cancellation is requested.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
    /// <returns>A value task with a disposable that releases the keys.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested before the set was acquired.</exception>
    public ValueTask<IDisposable> LockAsync(ReadOnlySpan<TKey> keys, CancellationToken cancellationToken)
    {
        return this.EnterAsync(this.GetKeysToLock(keys), new Limit(Timeout.InfiniteTimeSpan, cancellationToken));
    }

    /// <summary>
    /// Acquires the set of the given keys and waits asynchronously until it is acquired or the timeout elapses.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <param name="timeout">The time to wait for the set: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
    /// <returns>A value task with a disposable that releases the keys.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    /// <exception cref="LockNotAcquiredException">The timeout elapsed before the set was acquired.</exception>
    public ValueTask<IDisposable> LockAsync(ReadOnlySpan<TKey> keys, TimeSpan timeout)
    {
        return this.EnterAsync(this.GetKeysToLock(keys), new Limit(timeout, CancellationToken.None));
    }

    /// <summary>
    /// Acquires the set of the given keys and waits asynchronously until it is acquired, the timeout elapses or cancellation is requested.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <param name="timeout">The time to wait for the set: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
    /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
    /// <returns>A value task with a disposable that releases the keys.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    /// <exception cref="LockNotAcquiredException">The timeout elapsed before the set was acquired.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested before the set was acquired.</exception>
    public ValueTask<IDisposable> LockAsync(ReadOnlySpan<TKey> keys, TimeSpan timeout, CancellationToken cancellationToken)
    {
        return this.EnterAsync(this.GetKeysToLock(keys), new Limit(timeout, cancellationToken));
    }

    /// <summary>
    /// Acquires the set of the given keys and waits asynchronously until it is acquired or the cancellation ends the wait.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <param name="cancellation">The cancellation, whose timeout and token end the wait.</param>
    /// <returns>A value task with a disposable that releases the keys.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    /// <exception cref="LockNotAcquiredException">The timeout elapsed before the set was acquired.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested before the set was acquired.</exception>
    public ValueTask<IDisposable> LockAsync(ReadOnlySpan<TKey> keys, Cancellation cancellation)
    {
        return this.EnterAsync(this.GetKeysToLock(keys), new Limit(cancellation));
    }

    /// <summary>
    /// Tries to acquire the set of the given keys and blocks the thread until it is acquired.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <returns>The result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    public MultiLockResult TryLock(ReadOnlySpan<TKey> keys)
    {
        return this.TryEnter(this.GetKeysToLock(keys), Limit.None);
    }

    /// <summary>
    /// Tries to acquire the set of the given keys and blocks the thread until it is acquired or cancellation is requested.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
    /// <returns>The result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    public MultiLockResult TryLock(ReadOnlySpan<TKey> keys, CancellationToken cancellationToken)
    {
        return this.TryEnter(this.GetKeysToLock(keys), new Limit(Timeout.InfiniteTimeSpan, cancellationToken));
    }

    /// <summary>
    /// Tries to acquire the set of the given keys and blocks the thread until it is acquired or the timeout elapses.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <param name="timeout">The time to wait for the set: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
    /// <returns>The result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    public MultiLockResult TryLock(ReadOnlySpan<TKey> keys, TimeSpan timeout)
    {
        return this.TryEnter(this.GetKeysToLock(keys), new Limit(timeout, CancellationToken.None));
    }

    /// <summary>
    /// Tries to acquire the set of the given keys and blocks the thread until it is acquired, the timeout elapses or cancellation is requested.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <param name="timeout">The time to wait for the set: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
    /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
    /// <returns>The result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    public MultiLockResult TryLock(ReadOnlySpan<TKey> keys, TimeSpan timeout, CancellationToken cancellationToken)
    {
        return this.TryEnter(this.GetKeysToLock(keys), new Limit(timeout, cancellationToken));
    }

    /// <summary>
    /// Tries to acquire the set of the given keys and blocks the thread until it is acquired or the cancellation ends the wait.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <param name="cancellation">The cancellation, whose timeout and token end the wait.</param>
    /// <returns>The result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    public MultiLockResult TryLock(ReadOnlySpan<TKey> keys, Cancellation cancellation)
    {
        return this.TryEnter(this.GetKeysToLock(keys), new Limit(cancellation));
    }

    /// <summary>
    /// Acquires the set of the given keys and blocks the thread until it is acquired.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <returns>A disposable that releases the keys.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    public IDisposable Lock(ReadOnlySpan<TKey> keys)
    {
        return this.Enter(this.GetKeysToLock(keys), Limit.None);
    }

    /// <summary>
    /// Acquires the set of the given keys and blocks the thread until it is acquired or cancellation is requested.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
    /// <returns>A disposable that releases the keys.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested before the set was acquired.</exception>
    public IDisposable Lock(ReadOnlySpan<TKey> keys, CancellationToken cancellationToken)
    {
        return this.Enter(this.GetKeysToLock(keys), new Limit(Timeout.InfiniteTimeSpan, cancellationToken));
    }

    /// <summary>
    /// Acquires the set of the given keys and blocks the thread until it is acquired or the timeout elapses.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <param name="timeout">The time to wait for the set: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
    /// <returns>A disposable that releases the keys.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    /// <exception cref="LockNotAcquiredException">The timeout elapsed before the set was acquired.</exception>
    public IDisposable Lock(ReadOnlySpan<TKey> keys, TimeSpan timeout)
    {
        return this.Enter(this.GetKeysToLock(keys), new Limit(timeout, CancellationToken.None));
    }

    /// <summary>
    /// Acquires the set of the given keys and blocks the thread until it is acquired, the timeout elapses or cancellation is requested.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <param name="timeout">The time to wait for the set: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
    /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
    /// <returns>A disposable that releases the keys.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    /// <exception cref="LockNotAcquiredException">The timeout elapsed before the set was acquired.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested before the set was acquired.</exception>
    public IDisposable Lock(ReadOnlySpan<TKey> keys, TimeSpan timeout, CancellationToken cancellationToken)
    {
        return this.Enter(this.GetKeysToLock(keys), new Limit(timeout, cancellationToken));
    }

    /// <summary>
    /// Acquires the set of the given keys and blocks the thread until it is acquired or the cancellation ends the wait.
    /// </summary>
    /// <param name="keys">The keys, at least one. A key that occurs more than once counts once.</param>
    /// <param name="cancellation">The cancellation, whose timeout and token end the wait.</param>
    /// <returns>A disposable that releases the keys.</returns>
    /// <exception cref="ArgumentException">There are no keys, or a key is <c>null</c> or cannot be a key of this lock.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    /// <exception cref="LockNotAcquiredException">The timeout elapsed before the set was acquired.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested before the set was acquired.</exception>
    public IDisposable Lock(ReadOnlySpan<TKey> keys, Cancellation cancellation)
    {
        return this.Enter(this.GetKeysToLock(keys), new Limit(cancellation));
    }

    // Lets the flows of the admitted requests continue. This happens without the gate, and a flow never continues inside this call.
    private static void AdmitAll(Waiter? admitted)
    {
        while (admitted != null)
        {
            var next = admitted.NextAdmitted;
            admitted.NextAdmitted = null;
            admitted.Admit();
            admitted = next;
        }
    }

    private static CancellationTokenRegistration WithdrawWhenCanceled(Waiter waiter, CancellationToken cancellationToken)
    {
        if (!cancellationToken.CanBeCanceled)
        {
            return default;
        }

#if NET6_0_OR_GREATER
        return cancellationToken.UnsafeRegister(static state => ((Waiter)state!).Withdraw(), waiter);
#else
        return cancellationToken.Register(static state => ((Waiter)state!).Withdraw(), waiter, false);
#endif
    }

    private static Timer WithdrawWhenElapsed(Waiter waiter, TimeSpan timeout)
    {
        return new Timer(static state => ((Waiter)state!).Withdraw(), waiter, timeout, Timeout.InfiniteTimeSpan);
    }

    // Gets the owners of a flow that a new owner is put in front of, without the ones that have ended.
    // The most recent ones are skipped, and the ones behind an owner that is still there are left out by getting what is behind it:
    // a flow that takes a key and then releases the one it took before would collect its owners otherwise.
    private static Owner? GetOuterOwners(Owner? flowOwners)
    {
        while (flowOwners != null && flowOwners.IsEnded)
        {
            flowOwners = flowOwners.Outer;
        }

        var owner = flowOwners;
        while (owner != null)
        {
            owner = owner.Outer;
        }

        return flowOwners;
    }

    // Tells whether the flow carries the owner, which is how the holder of a key is recognized.
    private static bool IsInFlow(Owner owner, Owner? flowOwners)
    {
        for (; flowOwners != null; flowOwners = flowOwners.Outer)
        {
            if (ReferenceEquals(flowOwners, owner))
            {
                return true;
            }
        }

        return false;
    }

    // Gets the keys that a method of the lock is asked to acquire, which have to be at least one, so that a call that was meant to protect something cannot acquire nothing.
    // An array that is null comes as an empty span. A set that can be empty is acquired through For.
    private TKey[] GetKeysToLock(ReadOnlySpan<TKey> keys)
    {
        if (keys.IsEmpty)
        {
            throw new ArgumentException(NoKeysGivenText, nameof(keys));
        }

        return this.GetDistinctKeys(keys);
    }

    // Copies the keys, so that a set does not change when the memory of the caller does, and leaves out the keys that occur again.
    private TKey[] GetDistinctKeys(ReadOnlySpan<TKey> keys)
    {
        var distinctKeys = new TKey[keys.Length];
        var seenKeys = keys.Length > LinearSearchLimit ? new HashSet<TKey>(this.comparer) : null;
        var count = 0;
        foreach (var key in keys)
        {
            if (key == null)
            {
                throw new ArgumentException(NullKeyText, nameof(keys));
            }

            if (this.isByReference && key is ValueType or string)
            {
                throw new ArgumentException(NoIdentityText, nameof(keys));
            }

            if (seenKeys != null ? seenKeys.Add(key) : !this.Contains(distinctKeys, count, key))
            {
                distinctKeys[count++] = key;
            }
        }

        if (count < distinctKeys.Length)
        {
            Array.Resize(ref distinctKeys, count);
        }

        return distinctKeys;
    }

    private bool Contains(TKey[] keys, int count, TKey key)
    {
        for (var index = 0; index < count; index++)
        {
            if (this.comparer.Equals(keys[index], key))
            {
                return true;
            }
        }

        return false;
    }

    private ValueTask<MultiLockResult> TryEnterAsync(TKey[] keys, in Limit limit)
    {
        var hold = this.Request(keys, limit, limit.EndsThroughCancellation ? WaitFor.Signal : WaitFor.Result, out var entry);
        if (entry != Entry.Waiting)
        {
            return new ValueTask<MultiLockResult>(new MultiLockResult(hold));
        }

        return new ValueTask<MultiLockResult>(hold is ResultWaiter resultWaiter
            ? this.WaitWithLimitAsync(resultWaiter, resultWaiter.Result, limit)
            : this.WaitToTryEnterAsync((SignalWaiter)hold!, limit));
    }

    private ValueTask<IDisposable> EnterAsync(TKey[] keys, in Limit limit)
    {
        var hold = this.Request(keys, limit, limit.EndsThroughCancellation ? WaitFor.Signal : WaitFor.Hold, out var entry);
        switch (entry)
        {
            case Entry.Acquired:
            case Entry.Reentered:
                return new ValueTask<IDisposable>(hold!);
            default:
                return new ValueTask<IDisposable>(hold is HoldWaiter holdWaiter
                    ? this.WaitWithLimitAsync(holdWaiter, holdWaiter.Hold, limit)
                    : this.WaitToEnterAsync((SignalWaiter?)hold, limit));
        }
    }

    private MultiLockResult TryEnter(TKey[] keys, in Limit limit)
    {
        var hold = this.Request(keys, limit, WaitFor.Signal, out var entry);
        return new MultiLockResult(entry != Entry.Waiting || this.Wait((SignalWaiter)hold!, limit, false) ? hold : null);
    }

    private IDisposable Enter(TKey[] keys, in Limit limit)
    {
        var hold = this.Request(keys, limit, WaitFor.Signal, out var entry);
        switch (entry)
        {
            case Entry.Acquired:
            case Entry.Reentered:
                return hold!;
            case Entry.Waiting:
                this.Wait((SignalWaiter)hold!, limit, true);
                return hold!;
            default:
                throw limit.CreateNotAcquiredException(null);
        }
    }

    // Requests the keys for the calling flow. Returns what holds them, the request that waits for them, or null when they are not available and the limit rules out waiting.
    private Hold? Request(TKey[] keys, in Limit limit, WaitFor waitFor, out Entry entry)
    {
        if (limit.Token.IsCancellationRequested)
        {
            entry = Entry.Unavailable;
            return null;
        }

        if (keys.Length == 0)
        {
            // A set without keys holds nothing, so there is nothing to wait for, no holder to recognize and nothing to release.
            entry = Entry.Reentered;
            return new Hold(null, keys);
        }

        // A flow that holds keys of this lock may hold all the keys it asks for, in which case it needs no owner. Every other flow gets its owner before the gate is taken.
        var flowOwners = FlowOwners.Value;
        var mayHoldKeys = this.MayHoldKeys(flowOwners);
        var owner = mayHoldKeys ? null : new Owner(this, keys, GetOuterOwners(flowOwners));
        Waiter? waiter = null;
        lock (this.gate)
        {
            // The keys that the flow holds are held once more as they are found, whatever becomes of the others, so that each of them is looked up once.
            var newKeys = keys;
            var reenteredKeys = NoKeys;
            if (mayHoldKeys)
            {
                this.Reenter(keys, flowOwners, out newKeys, out reenteredKeys);
            }

            if (newKeys.Length == 0)
            {
                entry = Entry.Reentered;
            }
            else
            {
                owner ??= new Owner(this, keys, GetOuterOwners(flowOwners));
                if (this.TryTake(newKeys, owner))
                {
                    entry = Entry.Acquired;
                }
                else if (limit.Timeout == TimeSpan.Zero)
                {
                    // The request does not wait for the other keys, so it gives back its holds of the keys that the flow holds. Those stay held, so nobody is admitted.
                    this.ReleaseHolds(reenteredKeys, null);
                    entry = Entry.Unavailable;
                    return null;
                }
                else
                {
                    // The keys that the flow holds stay held by the request while it waits for the others, so that they are still held when it gets those.
                    var outerOwners = GetOuterOwners(flowOwners);
                    waiter = waitFor switch
                    {
                        WaitFor.Hold => new HoldWaiter(this, keys, newKeys, reenteredKeys, outerOwners, limit.CreateLimiter()),
                        WaitFor.Result => new ResultWaiter(this, keys, newKeys, reenteredKeys, outerOwners, limit.CreateLimiter()),
                        _ => new SignalWaiter(this, keys, newKeys, reenteredKeys, outerOwners),
                    };
                    this.Enqueue(waiter);
                    entry = Entry.Waiting;
                }
            }
        }

        // This is the only point at which the execution context of the caller can be changed, which is why the methods that acquire a set are not async.
        // A request that waits is in the execution context before its keys are granted to it, and it is not recognized as their holder until then.
        switch (entry)
        {
            case Entry.Reentered:
                return new Hold(this, keys);
            case Entry.Waiting:
                FlowOwners.Value = waiter;
                return waiter;
            default:
                FlowOwners.Value = owner;
                return owner;
        }
    }

    // Tells whether the flow carries an owner that holds keys of this lock or waits for them.
    private bool MayHoldKeys(Owner? flowOwners)
    {
        for (; flowOwners != null; flowOwners = flowOwners.Outer)
        {
            if (flowOwners.IsOwnerIn(this))
            {
                return true;
            }
        }

        return false;
    }

    // Holds each of the keys that the flow holds once more, and tells them from the keys it has to take. The gate is held.
    private void Reenter(TKey[] keys, Owner? flowOwners, out TKey[] newKeys, out TKey[] reenteredKeys)
    {
        var reentered = 0;
        for (var index = 0; index < keys.Length; index++)
        {
            if (this.TryReenter(keys[index], flowOwners))
            {
                reentered++;
            }
        }

        if (reentered == 0)
        {
            newKeys = keys;
            reenteredKeys = NoKeys;
            return;
        }

        if (reentered == keys.Length)
        {
            newKeys = NoKeys;
            reenteredKeys = keys;
            return;
        }

        // Holding a key once more does not change who holds it, so the keys that were held once more are the ones that the flow holds.
        newKeys = new TKey[keys.Length - reentered];
        reenteredKeys = new TKey[reentered];
        var newIndex = 0;
        var reenteredIndex = 0;
        for (var index = 0; index < keys.Length; index++)
        {
            if (this.IsHeldByFlow(keys[index], flowOwners))
            {
                reenteredKeys[reenteredIndex++] = keys[index];
            }
            else
            {
                newKeys[newIndex++] = keys[index];
            }
        }
    }

    private bool IsHeldByFlow(TKey key, Owner? flowOwners)
    {
        return this.held.TryGetValue(key, out var keyHold) && IsInFlow(keyHold.Owner, flowOwners);
    }

    // Holds the key once more when the flow holds it, and returns whether it does. The gate is held.
    private bool TryReenter(TKey key, Owner? flowOwners)
    {
#if NET6_0_OR_GREATER
        ref var keyHold = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrNullRef(this.held, key);
        if (System.Runtime.CompilerServices.Unsafe.IsNullRef(ref keyHold) || !IsInFlow(keyHold.Owner, flowOwners))
        {
            return false;
        }

        keyHold.Reentries++;
#else
        if (!this.held.TryGetValue(key, out var keyHold) || !IsInFlow(keyHold.Owner, flowOwners))
        {
            return false;
        }

        this.held[key] = new KeyHold(keyHold.Owner, keyHold.Reentries + 1);
#endif
        this.reentries++;
        return true;
    }

    // Takes the keys for the owner, when none of them is held and no request waits for one of them:
    // a request never passes a request that it shares a key with. The gate is held.
    private bool TryTake(TKey[] keys, Owner owner)
    {
        var wanted = this.wanted;
        if (wanted != null && wanted.Count != 0)
        {
            for (var index = 0; index < keys.Length; index++)
            {
                if (wanted.ContainsKey(keys[index]))
                {
                    return false;
                }
            }
        }

        for (var index = 0; index < keys.Length; index++)
        {
            if (!this.TryHold(keys[index], owner))
            {
                // The key is held by another flow: the keys are taken as a whole or not at all.
                while (--index >= 0)
                {
                    this.held.Remove(keys[index]);
                }

                return false;
            }
        }

        owner.Own(keys.Length);
        return true;
    }

    private bool TryHold(TKey key, Owner owner)
    {
#if NETSTANDARD2_0
        if (this.held.ContainsKey(key))
        {
            return false;
        }

        this.held.Add(key, new KeyHold(owner, 0));
        return true;
#else
        return this.held.TryAdd(key, new KeyHold(owner, 0));
#endif
    }

    // Releases the holds of an acquisition, unless they were released before, and admits the requests that waited for its keys and can take their keys now.
    private void Release(Hold hold)
    {
        Waiter? admitted;
        lock (this.gate)
        {
            var keys = hold.TakeKeys();
            if (keys == null)
            {
                return;
            }

            admitted = this.ReleaseHolds(keys, null);
        }

        AdmitAll(admitted);
    }

    // Releases one hold of each key. A key that is not held any more is free: of the requests that wait for it, only the one that asked first can be admitted, the others are behind it.
    // Returns the admitted requests. The gate is held.
    private Waiter? ReleaseHolds(TKey[] keys, Waiter? admitted)
    {
        for (var index = 0; index < keys.Length; index++)
        {
            var key = keys[index];
            var owner = this.ReleaseHold(key);
            if (owner == null)
            {
                continue;
            }

            owner.Disown();
            var wanted = this.wanted;
            if (wanted != null && wanted.Count != 0 && wanted.TryGetValue(key, out var queue))
            {
                admitted = this.AdmitIfPossible(queue.First!.Waiter, admitted);
            }
        }

        return admitted;
    }

    // Releases one hold of the key. Returns the owner that took the key when that frees it, and null while the key is still held. The gate is held.
    private Owner? ReleaseHold(TKey key)
    {
        if (this.reentries != 0)
        {
#if NET6_0_OR_GREATER
            ref var keyHold = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrNullRef(this.held, key);
            if (keyHold.Reentries != 0)
            {
                keyHold.Reentries--;
                this.reentries--;
                return null;
            }
#else
            var keyHold = this.held[key];
            if (keyHold.Reentries != 0)
            {
                this.held[key] = new KeyHold(keyHold.Owner, keyHold.Reentries - 1);
                this.reentries--;
                return null;
            }
#endif
        }

#if NETSTANDARD2_0
        var owner = this.held[key].Owner;
        this.held.Remove(key);
        return owner;
#else
        this.held.Remove(key, out var released);
        return released.Owner;
#endif
    }

    // Lines the request up for each of the keys it has to take. The gate is held.
    private void Enqueue(Waiter waiter)
    {
        var wanted = this.wanted ??= new Dictionary<TKey, KeyQueue>(this.comparer);
        var keys = waiter.NewKeys;
        var links = waiter.Links;
        for (var index = 0; index < keys.Length; index++)
        {
            if (!wanted.TryGetValue(keys[index], out var queue))
            {
                queue = new KeyQueue();
                wanted.Add(keys[index], queue);
            }

            links[index] = queue.Append(waiter);
        }

        waiter.IsWaiting = true;
    }

    // Takes the request out of the queues of its keys. The gate is held.
    private void Dequeue(Waiter waiter)
    {
        var keys = waiter.NewKeys;
        var links = waiter.Links;
        for (var index = 0; index < links.Length; index++)
        {
            var queue = links[index].Queue;
            queue.Remove(links[index]);
            if (queue.First == null)
            {
                this.wanted!.Remove(keys[index]);
            }
        }

        waiter.IsWaiting = false;
    }

    // Gives the request that waits its keys when it can take them: none of them is held, and no request that asked before it waits for one of them.
    // Returns the admitted requests, with this one in front when it was admitted. The gate is held.
    private Waiter? AdmitIfPossible(Waiter waiter, Waiter? admitted)
    {
        if (!waiter.IsWaiting)
        {
            return admitted;
        }

        var keys = waiter.NewKeys;
        var links = waiter.Links;
        for (var index = 0; index < keys.Length; index++)
        {
            if (links[index].Previous != null || this.held.ContainsKey(keys[index]))
            {
                return admitted;
            }
        }

        for (var index = 0; index < keys.Length; index++)
        {
            this.held.Add(keys[index], new KeyHold(waiter, 0));
        }

        this.Dequeue(waiter);
        waiter.Own(keys.Length);
        waiter.ForgetRequest();
        waiter.NextAdmitted = admitted;
        return waiter;
    }

    // Takes a request that gives up out of the queues, releases the keys it held while it waited, and admits the requests that only waited behind it.
    // Returns the admitted requests. The gate is held.
    private Waiter? Leave(Waiter waiter)
    {
        // Where the request was first in the queue of a key, the request behind it is first now.
        var links = waiter.Links;
        Waiter?[]? followers = null;
        for (var index = 0; index < links.Length; index++)
        {
            if (links[index].Previous == null && links[index].Next != null)
            {
                followers ??= new Waiter?[links.Length];
                followers[index] = links[index].Next!.Waiter;
            }
        }

        this.Dequeue(waiter);
        var admitted = this.ReleaseHolds(waiter.ReenteredKeys, null);
        waiter.GiveUp();
        if (followers != null)
        {
            foreach (var follower in followers)
            {
                if (follower != null)
                {
                    admitted = this.AdmitIfPossible(follower, admitted);
                }
            }
        }

        return admitted;
    }

    // Withdraws the request. Returns false when it no longer waits: its keys were granted to it or it was withdrawn before.
    private bool TryWithdraw(Waiter waiter)
    {
        Waiter? admitted;
        lock (this.gate)
        {
            if (!waiter.IsWaiting)
            {
                return false;
            }

            admitted = this.Leave(waiter);
        }

        waiter.Refuse();
        AdmitAll(admitted);
        return true;
    }

    // Gives up a request whose wait failed: it is withdrawn, or its keys are released when they were granted in the meantime.
    // Nothing else withdraws a request that waits for a signal, so when it no longer waits its keys were granted to it.
    private void Abandon(SignalWaiter waiter)
    {
        if (!this.TryWithdraw(waiter))
        {
            waiter.Dispose();
        }
    }

    private async Task<MultiLockResult> WaitToTryEnterAsync(SignalWaiter waiter, Limit limit)
    {
        using var withdrawal = this.WithdrawAtLimit(waiter, limit);
        return new MultiLockResult(await waiter.Acquisition.ConfigureAwait(false) ? waiter : null);
    }

    private async Task<IDisposable> WaitToEnterAsync(SignalWaiter? waiter, Limit limit)
    {
        if (waiter == null)
        {
            throw limit.CreateNotAcquiredException(null);
        }

        using var withdrawal = this.WithdrawAtLimit(waiter, limit);
        if (await waiter.Acquisition.ConfigureAwait(false))
        {
            return waiter;
        }

        throw limit.CreateNotAcquiredException(withdrawal.Enabler);
    }

    // Blocks the thread until the keys are granted to the request or the limit is reached, and returns whether they were acquired.
    private bool Wait(SignalWaiter waiter, in Limit limit, bool isRequired)
    {
        Cancellation.Enabler? enabler = null;
        var isSettled = false;
        try
        {
            enabler = limit.EnableCancellation();
            bool isAcquired;
            try
            {
                isAcquired = waiter.Wait(limit.TimeoutMilliseconds, enabler?.Token ?? limit.Token);
            }
            catch (OperationCanceledException)
            {
                isAcquired = false;
            }

            // The keys can be granted at the moment the wait ends. The request can then no longer be withdrawn, and the set is acquired after all.
            isAcquired = isAcquired || !this.TryWithdraw(waiter);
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
                this.Abandon(waiter);
            }

            enabler?.Dispose();
        }
    }

    // Arranges for the wait of the request to end when its timeout elapses or cancellation is requested, and returns the wait.
    private Task<TResult> WaitWithLimitAsync<TResult>(Waiter waiter, Task<TResult> wait, in Limit limit)
    {
        var limiter = waiter.Limiter;
        if (limiter == null)
        {
            return wait;
        }

        CancellationTokenRegistration registration = default;
        Timer? timer = null;
        Exception? failure = null;
        try
        {
            registration = WithdrawWhenCanceled(waiter, limiter.CancellationToken);
            timer = limit.HasTimeout ? WithdrawWhenElapsed(waiter, limit.Timeout) : null;
        }
        catch (Exception exception)
        {
            failure = exception;
        }

        // Whoever ends the wait releases what was set up to end it, and has to know about it: the limiter gets it with the gate while the request waits.
        // A wait that has ended already has nothing left to end, and a wait that cannot get its limit is given up.
        Waiter? admitted = null;
        lock (this.gate)
        {
            if (!waiter.IsWaiting)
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
                admitted = this.Leave(waiter);
            }
        }

        timer?.Dispose();
        registration.Dispose();
        AdmitAll(admitted);
        return failure == null ? wait : Task.FromException<TResult>(failure);
    }

    // Arranges for the request to be withdrawn when the cancellation ends the wait, until the result is disposed.
    private Withdrawal WithdrawAtLimit(SignalWaiter waiter, Limit limit)
    {
        Cancellation.Enabler? enabler = null;
        try
        {
            enabler = limit.EnableCancellation();
            return new Withdrawal(enabler, WithdrawWhenCanceled(waiter, enabler?.Token ?? limit.Token));
        }
        catch
        {
            enabler?.Dispose();
            this.Abandon(waiter);
            throw;
        }
    }

    // How a key is held: by the owner that took it, and as many times more as the flow of that owner has acquired it again.
    private struct KeyHold
    {
        public KeyHold(Owner owner, int reentries)
        {
            this.Owner = owner;
            this.Reentries = reentries;
        }

        public Owner Owner { get; }

        public int Reentries { get; set; }
    }

    // The limit of a wait: a timeout and a cancellation token, which belong to a Cancellation when the caller passed one.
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

        // Whether the wait can end before the set is acquired.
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

        // Creates the exception that tells why the set was not acquired: cancellation was requested or the timeout elapsed.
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

    // Withdraws a request when the limit of its wait is reached, until it is disposed.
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

    /// <summary>
    /// A set of keys of a <see cref="MultiLock{TKey}"/>, which is acquired and released as a whole.
    /// </summary>
    /// <remarks>
    /// The set does not change, so it can be created once and acquired from any number of places and flows.
    /// </remarks>
    public sealed class LockSet
    {
        private readonly MultiLock<TKey> multiLock;
        private readonly TKey[] keys;

        internal LockSet(MultiLock<TKey> multiLock, TKey[] keys)
        {
            this.multiLock = multiLock;
            this.keys = keys;
        }

        /// <summary>
        /// Gets the number of keys in the set.
        /// </summary>
        public int Count => this.keys.Length;

        /// <summary>
        /// Tries to acquire the set and waits asynchronously until it is acquired.
        /// </summary>
        /// <returns>A value task with the result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
        public ValueTask<MultiLockResult> TryLockAsync()
        {
            return this.multiLock.TryEnterAsync(this.keys, Limit.None);
        }

        /// <summary>
        /// Tries to acquire the set and waits asynchronously until it is acquired or cancellation is requested.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
        /// <returns>A value task with the result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
        public ValueTask<MultiLockResult> TryLockAsync(CancellationToken cancellationToken)
        {
            return this.multiLock.TryEnterAsync(this.keys, new Limit(Timeout.InfiniteTimeSpan, cancellationToken));
        }

        /// <summary>
        /// Tries to acquire the set and waits asynchronously until it is acquired or the timeout elapses.
        /// </summary>
        /// <param name="timeout">The time to wait for the set: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
        /// <returns>A value task with the result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
        public ValueTask<MultiLockResult> TryLockAsync(TimeSpan timeout)
        {
            return this.multiLock.TryEnterAsync(this.keys, new Limit(timeout, CancellationToken.None));
        }

        /// <summary>
        /// Tries to acquire the set and waits asynchronously until it is acquired, the timeout elapses or cancellation is requested.
        /// </summary>
        /// <param name="timeout">The time to wait for the set: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
        /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
        /// <returns>A value task with the result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
        public ValueTask<MultiLockResult> TryLockAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            return this.multiLock.TryEnterAsync(this.keys, new Limit(timeout, cancellationToken));
        }

        /// <summary>
        /// Tries to acquire the set and waits asynchronously until it is acquired or the cancellation ends the wait.
        /// </summary>
        /// <param name="cancellation">The cancellation, whose timeout and token end the wait.</param>
        /// <returns>A value task with the result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
        public ValueTask<MultiLockResult> TryLockAsync(Cancellation cancellation)
        {
            return this.multiLock.TryEnterAsync(this.keys, new Limit(cancellation));
        }

        /// <summary>
        /// Acquires the set and waits asynchronously until it is acquired.
        /// </summary>
        /// <returns>A value task with a disposable that releases the keys.</returns>
        public ValueTask<IDisposable> LockAsync()
        {
            return this.multiLock.EnterAsync(this.keys, Limit.None);
        }

        /// <summary>
        /// Acquires the set and waits asynchronously until it is acquired or cancellation is requested.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
        /// <returns>A value task with a disposable that releases the keys.</returns>
        /// <exception cref="OperationCanceledException">Cancellation was requested before the set was acquired.</exception>
        public ValueTask<IDisposable> LockAsync(CancellationToken cancellationToken)
        {
            return this.multiLock.EnterAsync(this.keys, new Limit(Timeout.InfiniteTimeSpan, cancellationToken));
        }

        /// <summary>
        /// Acquires the set and waits asynchronously until it is acquired or the timeout elapses.
        /// </summary>
        /// <param name="timeout">The time to wait for the set: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
        /// <returns>A value task with a disposable that releases the keys.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
        /// <exception cref="LockNotAcquiredException">The timeout elapsed before the set was acquired.</exception>
        public ValueTask<IDisposable> LockAsync(TimeSpan timeout)
        {
            return this.multiLock.EnterAsync(this.keys, new Limit(timeout, CancellationToken.None));
        }

        /// <summary>
        /// Acquires the set and waits asynchronously until it is acquired, the timeout elapses or cancellation is requested.
        /// </summary>
        /// <param name="timeout">The time to wait for the set: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
        /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
        /// <returns>A value task with a disposable that releases the keys.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
        /// <exception cref="LockNotAcquiredException">The timeout elapsed before the set was acquired.</exception>
        /// <exception cref="OperationCanceledException">Cancellation was requested before the set was acquired.</exception>
        public ValueTask<IDisposable> LockAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            return this.multiLock.EnterAsync(this.keys, new Limit(timeout, cancellationToken));
        }

        /// <summary>
        /// Acquires the set and waits asynchronously until it is acquired or the cancellation ends the wait.
        /// </summary>
        /// <param name="cancellation">The cancellation, whose timeout and token end the wait.</param>
        /// <returns>A value task with a disposable that releases the keys.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
        /// <exception cref="LockNotAcquiredException">The timeout elapsed before the set was acquired.</exception>
        /// <exception cref="OperationCanceledException">Cancellation was requested before the set was acquired.</exception>
        public ValueTask<IDisposable> LockAsync(Cancellation cancellation)
        {
            return this.multiLock.EnterAsync(this.keys, new Limit(cancellation));
        }

        /// <summary>
        /// Tries to acquire the set and blocks the thread until it is acquired.
        /// </summary>
        /// <returns>The result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
        public MultiLockResult TryLock()
        {
            return this.multiLock.TryEnter(this.keys, Limit.None);
        }

        /// <summary>
        /// Tries to acquire the set and blocks the thread until it is acquired or cancellation is requested.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
        /// <returns>The result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
        public MultiLockResult TryLock(CancellationToken cancellationToken)
        {
            return this.multiLock.TryEnter(this.keys, new Limit(Timeout.InfiniteTimeSpan, cancellationToken));
        }

        /// <summary>
        /// Tries to acquire the set and blocks the thread until it is acquired or the timeout elapses.
        /// </summary>
        /// <param name="timeout">The time to wait for the set: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
        /// <returns>The result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
        public MultiLockResult TryLock(TimeSpan timeout)
        {
            return this.multiLock.TryEnter(this.keys, new Limit(timeout, CancellationToken.None));
        }

        /// <summary>
        /// Tries to acquire the set and blocks the thread until it is acquired, the timeout elapses or cancellation is requested.
        /// </summary>
        /// <param name="timeout">The time to wait for the set: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
        /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
        /// <returns>The result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
        public MultiLockResult TryLock(TimeSpan timeout, CancellationToken cancellationToken)
        {
            return this.multiLock.TryEnter(this.keys, new Limit(timeout, cancellationToken));
        }

        /// <summary>
        /// Tries to acquire the set and blocks the thread until it is acquired or the cancellation ends the wait.
        /// </summary>
        /// <param name="cancellation">The cancellation, whose timeout and token end the wait.</param>
        /// <returns>The result, which converts to <c>true</c> when the set was acquired and releases the keys when it is disposed.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
        public MultiLockResult TryLock(Cancellation cancellation)
        {
            return this.multiLock.TryEnter(this.keys, new Limit(cancellation));
        }

        /// <summary>
        /// Acquires the set and blocks the thread until it is acquired.
        /// </summary>
        /// <returns>A disposable that releases the keys.</returns>
        public IDisposable Lock()
        {
            return this.multiLock.Enter(this.keys, Limit.None);
        }

        /// <summary>
        /// Acquires the set and blocks the thread until it is acquired or cancellation is requested.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
        /// <returns>A disposable that releases the keys.</returns>
        /// <exception cref="OperationCanceledException">Cancellation was requested before the set was acquired.</exception>
        public IDisposable Lock(CancellationToken cancellationToken)
        {
            return this.multiLock.Enter(this.keys, new Limit(Timeout.InfiniteTimeSpan, cancellationToken));
        }

        /// <summary>
        /// Acquires the set and blocks the thread until it is acquired or the timeout elapses.
        /// </summary>
        /// <param name="timeout">The time to wait for the set: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
        /// <returns>A disposable that releases the keys.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
        /// <exception cref="LockNotAcquiredException">The timeout elapsed before the set was acquired.</exception>
        public IDisposable Lock(TimeSpan timeout)
        {
            return this.multiLock.Enter(this.keys, new Limit(timeout, CancellationToken.None));
        }

        /// <summary>
        /// Acquires the set and blocks the thread until it is acquired, the timeout elapses or cancellation is requested.
        /// </summary>
        /// <param name="timeout">The time to wait for the set: <see cref="TimeSpan.Zero"/> to not wait and <see cref="Timeout.InfiniteTimeSpan"/> to wait without a limit.</param>
        /// <param name="cancellationToken">The cancellation token that ends the wait.</param>
        /// <returns>A disposable that releases the keys.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
        /// <exception cref="LockNotAcquiredException">The timeout elapsed before the set was acquired.</exception>
        /// <exception cref="OperationCanceledException">Cancellation was requested before the set was acquired.</exception>
        public IDisposable Lock(TimeSpan timeout, CancellationToken cancellationToken)
        {
            return this.multiLock.Enter(this.keys, new Limit(timeout, cancellationToken));
        }

        /// <summary>
        /// Acquires the set and blocks the thread until it is acquired or the cancellation ends the wait.
        /// </summary>
        /// <param name="cancellation">The cancellation, whose timeout and token end the wait.</param>
        /// <returns>A disposable that releases the keys.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The timeout is negative without being <see cref="Timeout.InfiniteTimeSpan"/>, or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
        /// <exception cref="LockNotAcquiredException">The timeout elapsed before the set was acquired.</exception>
        /// <exception cref="OperationCanceledException">Cancellation was requested before the set was acquired.</exception>
        public IDisposable Lock(Cancellation cancellation)
        {
            return this.multiLock.Enter(this.keys, new Limit(cancellation));
        }
    }

    // One acquisition of a set, which releases its hold of each key when it is disposed.
    // On its own it is what a flow gets that held all the keys already.
    private class Hold : IDisposable
    {
        private MultiLock<TKey>? multiLock;
        private TKey[]? keys;

        public Hold(MultiLock<TKey>? multiLock, TKey[] keys)
        {
            this.multiLock = multiLock;
            this.keys = keys;
        }

        // The lock, which is null for a set without keys and once an owner has ended.
        protected MultiLock<TKey>? MultiLock => Volatile.Read(ref this.multiLock);

        // An owner only ends after its acquisition was disposed, so an acquisition without a lock has nothing to release.
        public void Dispose()
        {
            this.MultiLock?.Release(this);
        }

        // Gives the keys to whoever releases them, which only the first to ask gets: an acquisition that was disposed has none. The gate is held.
        public TKey[]? TakeKeys()
        {
            var keys = this.keys;
            this.keys = null;
            return keys;
        }

        // Lets go of the lock and the keys, so that an owner that is left in an execution context keeps neither alive.
        protected void LetGo()
        {
            Volatile.Write(ref this.multiLock, null);
            this.keys = null;
        }
    }

    // A flow of execution that holds keys or waits for them. A flow carries its owners in the execution context, which is how the lock recognizes the holder of a key: by the owner that took the key.
    // An owner takes keys once, so an owner that is left in an execution context can never hold a key again.
    // The owner is also what its acquisition returns: disposing it releases the holds of that acquisition.
    private class Owner : Hold
    {
        private Owner? outer;
        private int ownedKeys;

        public Owner(MultiLock<TKey> multiLock, TKey[] keys, Owner? outer)
            : base(multiLock, keys)
        {
            this.outer = outer;
        }

        // The owners that the flow asked for before this one. The ones that have ended are left out for good as soon as someone comes by,
        // so that a flow that keeps taking keys while it holds others does not collect its owners. Whoever comes by leaves out the same owners, so it takes no synchronization.
        public Owner? Outer
        {
            get
            {
                var current = this.outer;
                if (current != null && current.IsEnded)
                {
                    do
                    {
                        current = current.outer;
                    }
                    while (current != null && current.IsEnded);

                    this.outer = current;
                }

                return current;
            }
        }

        // Whether the owner neither holds keys nor waits for them any more.
        public bool IsEnded => this.MultiLock == null;

        // Tells whether the owner holds keys of the lock or waits for them.
        public bool IsOwnerIn(MultiLock<TKey> multiLock)
        {
            return ReferenceEquals(this.MultiLock, multiLock);
        }

        // Makes the owner the holder of the keys it took. The gate is held.
        public void Own(int keys)
        {
            this.ownedKeys = keys;
        }

        // Tells the owner that one of the keys it took is not held any more. It ends when none of them is. The gate is held.
        public void Disown()
        {
            if (--this.ownedKeys == 0)
            {
                this.End();
            }
        }

        // Ends the owner, which holds no keys any more or has given up waiting for them.
        public void End()
        {
            this.LetGo();
        }
    }

    // A request that waits for keys, and their owner once it is admitted. Its place in the queues is guarded by the gate of the lock.
    // A flow that waits must not continue inside the call that grants it the keys or withdraws its request, so the continuations of a wait run asynchronously.
    private abstract class Waiter : Owner
    {
        protected Waiter(MultiLock<TKey> multiLock, TKey[] keys, TKey[] newKeys, TKey[] reenteredKeys, Owner? outer, Limiter? limiter)
            : base(multiLock, keys, outer)
        {
            this.NewKeys = newKeys;
            this.ReenteredKeys = reenteredKeys;
            this.Links = new Link[newKeys.Length];
            this.Limiter = limiter;
        }

        // What ends the wait at its limit, which is null when nothing does or when the flow that waits sees to it.
        public Limiter? Limiter { get; }

        // The keys the request waits for.
        public TKey[] NewKeys { get; private set; }

        // The keys the flow held when it asked, which the request holds while it waits.
        public TKey[] ReenteredKeys { get; private set; }

        // The place of the request in the queue of each key it waits for.
        public Link[] Links { get; private set; }

        public Waiter? NextAdmitted { get; set; }

        public bool IsWaiting { get; set; }

        // Lets the flow continue with the keys, which were granted to the request.
        public abstract void Admit();

        // Lets the flow continue without the keys, because its request was withdrawn.
        public abstract void Refuse();

        // Withdraws the request because the limit of the wait is reached, unless the wait has ended.
        public void Withdraw()
        {
            this.MultiLock?.TryWithdraw(this);
        }

        // Lets go of what only a request that waits needs. The gate is held.
        public void ForgetRequest()
        {
            this.NewKeys = NoKeys;
            this.ReenteredKeys = NoKeys;
            this.Links = NoLinks;
        }

        // Ends the request, which has given up waiting. The gate is held.
        public void GiveUp()
        {
            this.ForgetRequest();
            this.End();
        }
    }

    // Waits with a signal that tells whether the keys were acquired: the wait of a thread that blocks, and a wait that a Cancellation can end.
    private sealed class SignalWaiter : Waiter
    {
        private readonly TaskCompletionSource<bool> acquisition = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public SignalWaiter(MultiLock<TKey> multiLock, TKey[] keys, TKey[] newKeys, TKey[] reenteredKeys, Owner? outer)
            : base(multiLock, keys, newKeys, reenteredKeys, outer, null)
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

    // Waits on behalf of LockAsync and completes its task.
    private sealed class HoldWaiter : Waiter
    {
        private readonly TaskCompletionSource<IDisposable> hold = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public HoldWaiter(MultiLock<TKey> multiLock, TKey[] keys, TKey[] newKeys, TKey[] reenteredKeys, Owner? outer, Limiter? limiter)
            : base(multiLock, keys, newKeys, reenteredKeys, outer, limiter)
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

    // Waits on behalf of TryLockAsync and completes its task.
    private sealed class ResultWaiter : Waiter
    {
        private readonly TaskCompletionSource<MultiLockResult> result = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ResultWaiter(MultiLock<TKey> multiLock, TKey[] keys, TKey[] newKeys, TKey[] reenteredKeys, Owner? outer, Limiter? limiter)
            : base(multiLock, keys, newKeys, reenteredKeys, outer, limiter)
        {
        }

        public Task<MultiLockResult> Result => this.result.Task;

        public override void Admit()
        {
            this.Limiter?.Release();
            this.result.TrySetResult(new MultiLockResult(this));
        }

        public override void Refuse()
        {
            this.Limiter?.Release();
            this.result.TrySetResult(new MultiLockResult(null));
        }
    }

    // Ends the wait of a request that does not block a thread, when its timeout elapses or cancellation is requested.
    private sealed class Limiter
    {
        private CancellationTokenRegistration registration;
        private Timer? timer;

        public Limiter(CancellationToken cancellationToken)
        {
            this.CancellationToken = cancellationToken;
        }

        public CancellationToken CancellationToken { get; }

        // Takes what was set up to end the wait, which requires the gate of the lock and that the request waits.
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

    // The requests that wait for one key, in the order they asked.
    private sealed class KeyQueue
    {
        public Link? First { get; private set; }

        public Link? Last { get; private set; }

        public Link Append(Waiter waiter)
        {
            var link = new Link(this, waiter, this.Last);
            if (this.Last == null)
            {
                this.First = link;
            }
            else
            {
                this.Last.Next = link;
            }

            this.Last = link;
            return link;
        }

        public void Remove(Link link)
        {
            var previous = link.Previous;
            var next = link.Next;
            if (previous == null)
            {
                this.First = next;
            }
            else
            {
                previous.Next = next;
            }

            if (next == null)
            {
                this.Last = previous;
            }
            else
            {
                next.Previous = previous;
            }

            link.Previous = null;
            link.Next = null;
        }
    }

    // The place of a request in the queue of one of its keys. The request is the first to get the key when no link is in front of this one.
    private sealed class Link
    {
        public Link(KeyQueue queue, Waiter waiter, Link? previous)
        {
            this.Queue = queue;
            this.Waiter = waiter;
            this.Previous = previous;
        }

        public KeyQueue Queue { get; }

        public Waiter Waiter { get; }

        public Link? Previous { get; set; }

        public Link? Next { get; set; }
    }
}
