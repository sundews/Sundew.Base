// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AsyncLockTests.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.Tests.Threading;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using AwesomeAssertions.Execution;
using Sundew.Base.Threading;
using Sundew.Base.Threading.Jobs;

// The methods of the lock that block the thread are called from async tests on purpose.
#pragma warning disable VSTHRD103
public class AsyncLockTests
{
    private const int ExpectedResult = 5;

    // The number of ways to wait for the lock without blocking a thread, see TryAcquireAsync.
    private const int WaysToWait = 6;

    // The time a test waits for something that has to happen. It is only reached when the lock is stuck, so that a test fails instead of hanging.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    // The time a wait for a lock that is held lasts before the test ends it.
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(20);

    [ThreadStatic]
    private static bool isInsideCall;

    private readonly AsyncLock testee = new();

    [Test]
    public async Task TryLockAsync_When_CheckIsNotCalled_Then_LockNotConfirmedExceptionShouldBeThrown()
    {
        async Task<int> LockTest()
        {
            using (await this.testee.TryLockAsync())
            {
                return ExpectedResult;
            }
        }

        Func<Task> test = async () =>
        {
            var ignored = await LockTest();
        };

        await test.Should().ThrowAsync<LockNotConfirmedException>();
    }

    [Test]
    public async Task TryLockAsync_When_Reentrant_Then_ResultShouldBeExpectedResult()
    {
        async Task<int> LockTest()
        {
            using var lockResult = await this.testee.TryLockAsync();
            if (lockResult)
            {
                using var lockResult2 = await this.testee.TryLockAsync();
                if (lockResult2)
                {
                    return ExpectedResult;
                }
            }

            return 0;
        }

        var result = await LockTest().WaitAsync(Patience);

        result.Should().Be(ExpectedResult);
    }

    [Test]
    public async Task TryLockAsync_When_CheckIsCalled_Then_ResultShouldBeExpectedResult()
    {
        async Task<int> LockTest()
        {
            using var lockResult = await this.testee.TryLockAsync();
            if (lockResult)
            {
            }

            return ExpectedResult;
        }

        var task = LockTest();
        var result = await task;

        result.Should().Be(ExpectedResult);
    }

    [Test]
    public async Task TryLockAsync_When_AddingAnItemTwiceForEachOfTwoThreads_Then_ResultShouldContainItemsWhereTwoConsecutiveItemsAreEqual()
    {
        var list = new List<int>();
        var count = int.MaxValue;
        using (var job = new ContinuousJob(
                   async c =>
                   {
                       using var lockResult = await this.testee.TryLockAsync(TimeSpan.FromMilliseconds(5), c).ConfigureAwait(false);
                       if (lockResult)
                       {
                           list.Add(count);
                           list.Add(count);
                           count--;
                       }
                   }))
        {
            var startResult = await job.StartAsync().ConfigureAwait(true);
            for (int i = 0; i < 100; i++)
            {
                var value = i;
                using (var lockResult = await this.testee.TryLockAsync(startResult.CancellationToken).AsTask().WaitAsync(Patience))
                {
                    if (lockResult)
                    {
                        list.Add(value);
                        list.Add(value);
                    }
                }

                await Task.Delay(10);
            }

            await job.StopAsync().ConfigureAwait(true);
        }

        using (new AssertionScope())
        {
            list.Should().Contain(int.MaxValue);
            AssertEachTwoItemShouldBeEqual(list);
        }
    }

    [Test]
    public async Task LockAsync_When_ManyFlowsCompete_Then_OnlyOneFlowShouldHoldTheLockAtATime()
    {
        const int Flows = 16;
        const int Rounds = 200;
        var holders = 0;
        var mostHolders = 0;
        var counter = 0;

        var flows = Enumerable.Range(0, Flows).Select(_ => RunAsOwnFlow(async () =>
        {
            for (var round = 0; round < Rounds; round++)
            {
                using (await this.testee.LockAsync().ConfigureAwait(false))
                {
                    mostHolders = Math.Max(mostHolders, Interlocked.Increment(ref holders));
                    var value = counter;
                    if (round % 4 == 0)
                    {
                        await Task.Yield();
                    }

                    counter = value + 1;
                    Interlocked.Decrement(ref holders);
                }
            }

            return true;
        })).ToArray();

        await Task.WhenAll(flows).WaitAsync(Patience);

        using (new AssertionScope())
        {
            mostHolders.Should().Be(1);
            counter.Should().Be(Flows * Rounds);
        }
    }

    [Test]
    public async Task LockAsync_When_SeveralFlowsWait_Then_TheyShouldAcquireTheLockInTheOrderTheyAsked()
    {
        const int Waiters = 3 * WaysToWait;
        var order = new List<int>();
        var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());
        var waiters = Enumerable.Range(0, Waiters).Select(index => CallAsOwnFlow(async () =>
        {
            using (await this.TryAcquireAsync(index % WaysToWait, CancellationToken.None).ConfigureAwait(false))
            {
                order.Add(index);
                await Task.Yield();
                return index;
            }
        })).ToArray();

        holder.Dispose();
        await Task.WhenAll(waiters).WaitAsync(Patience);

        order.Should().Equal(Enumerable.Range(0, Waiters));
    }

    [Test]
    public async Task TryLock_When_ThreadsAndAsyncFlowsWait_Then_TheyShouldAcquireTheLockInTheOrderTheyAsked()
    {
        const int Waiters = 2 * WaysToWait;
        var order = new ConcurrentQueue<int>();
        var threads = new List<Thread>();
        var flows = new List<Task<int>>();
        var haveThreadsWaited = true;
        var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());

        // Every other waiter is a thread that blocks, which is in the queue once it has blocked. The waiters in between do not block, and each waits in another way.
        for (var index = 0; index < Waiters; index++)
        {
            var waiter = index;
            if (waiter % 2 == 0)
            {
                var thread = StartThread(() =>
                {
                    using var lockResult = this.testee.TryLock(Patience);
                    if (lockResult.Check())
                    {
                        order.Enqueue(waiter);
                    }
                });
                haveThreadsWaited &= WaitUntilBlocked(thread);
                threads.Add(thread);
            }
            else
            {
                flows.Add(CallAsOwnFlow(async () =>
                {
                    using (await this.TryAcquireAsync(waiter / 2, CancellationToken.None).ConfigureAwait(false))
                    {
                        order.Enqueue(waiter);
                        await Task.Yield();
                        return waiter;
                    }
                }));
            }
        }

        holder.Dispose();
        await Task.WhenAll(flows).WaitAsync(Patience);
        var haveThreadsEnded = threads.All(x => x.Join(Patience));

        using (new AssertionScope())
        {
            haveThreadsWaited.Should().BeTrue();
            haveThreadsEnded.Should().BeTrue();
            order.Should().Equal(Enumerable.Range(0, Waiters));
        }
    }

    [Test]
    public async Task LockAsync_When_HeldByCallingMethods_Then_CalledMethodsShouldAcquireItAgain()
    {
        const int Depth = 50;

        var result = await this.LockRecursivelyAsync(Depth).WaitAsync(Patience);

        result.Should().Be(Depth);
    }

    [Test]
    public async Task Lock_When_HeldByAsyncFlow_Then_ItShouldBeAcquiredAgainWithoutWaiting()
    {
        using (await this.testee.LockAsync())
        {
            await ContinueOnNewThread();
            using (this.testee.Lock(TimeSpan.Zero))
            using (var lockResult = this.testee.TryLock(TimeSpan.Zero))
            {
                lockResult.Check().Should().BeTrue();
            }
        }
    }

    [Test]
    public async Task LockAsync_When_HeldThroughABlockingCall_Then_ItShouldBeAcquiredAgainWithoutWaiting()
    {
        using (this.testee.Lock())
        {
            await ContinueOnNewThread();
            using (await this.testee.LockAsync(TimeSpan.Zero))
            using (var lockResult = await this.testee.TryLockAsync(TimeSpan.Zero))
            {
                lockResult.Check().Should().BeTrue();
            }
        }
    }

    [Test]
    public async Task TryLockAsync_When_HeldByAnotherFlow_Then_ResultShouldBeFalse()
    {
        using (await this.testee.LockAsync())
        {
            var result = await RunAsOwnFlow(() => this.TryLockWithoutWaitingAsync());

            result.Should().BeFalse();
        }
    }

    [Test]
    public async Task Dispose_When_AcquiredTwice_Then_LockShouldBeHeldUntilBothAreDisposed()
    {
        var first = await this.testee.LockAsync();
        var second = await this.testee.LockAsync().AsTask().WaitAsync(Patience);

        first.Dispose();
        var wasFreeAfterFirst = await RunAsOwnFlow(() => this.TryLockWithoutWaitingAsync());
        second.Dispose();
        var wasFreeAfterSecond = await RunAsOwnFlow(() => this.TryLockWithoutWaitingAsync());

        using (new AssertionScope())
        {
            wasFreeAfterFirst.Should().BeFalse();
            wasFreeAfterSecond.Should().BeTrue();
        }
    }

    [Test]
    public async Task TryLockAsync_When_TaskIsStartedWhileTheLockIsHeld_Then_TaskShouldAcquireTheLockAsWell()
    {
        using (await this.testee.LockAsync())
        {
            var result = await Task.Run(() => this.TryLockWithoutWaitingAsync());

            result.Should().BeTrue();
        }
    }

    [Test]
    public async Task TryLockAsync_When_TaskWasStartedWhileTheLockWasHeldAndAnotherFlowHoldsIt_Then_ResultShouldBeFalse()
    {
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<bool> startedWhileHeld;
        using (await this.testee.LockAsync())
        {
            startedWhileHeld = Task.Run(async () =>
            {
                await released.Task.WaitAsync(Patience).ConfigureAwait(false);
                return await this.TryLockWithoutWaitingAsync().ConfigureAwait(false);
            });
        }

        using var holder = await RunAsOwnFlow(() => this.testee.LockAsync().AsTask());
        released.SetResult();
        var result = await startedWhileHeld.WaitAsync(Patience);

        result.Should().BeFalse();
    }

    [Test]
    public async Task TryLockAsync_When_LockWasAcquiredByAnAwaitedAsyncMethod_Then_CallerShouldNotBeRecognizedAsHolder()
    {
        async Task<IDisposable> AcquireAsync()
        {
            return await this.testee.LockAsync();
        }

        using var holder = await AcquireAsync();

        using var lockResult = await this.testee.TryLockAsync(TimeSpan.Zero);

        lockResult.Check().Should().BeFalse();
    }

    [Test]
    public async Task TryLockAsync_When_CancelledWhileWaiting_Then_ResultShouldBeFalse()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());
        var lockTask = this.testee.TryLockAsync(cancellationTokenSource.Token).AsTask();
        var wasWaiting = !lockTask.IsCompleted;

        await cancellationTokenSource.CancelAsync();
        using var lockResult = await lockTask.WaitAsync(Patience);

        using (new AssertionScope())
        {
            wasWaiting.Should().BeTrue();
            lockResult.Check().Should().BeFalse();
        }
    }

    [Test]
    public async Task LockAsync_When_CancelledWhileWaiting_Then_OperationCanceledExceptionShouldBeThrown()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());
        var lockTask = this.testee.LockAsync(cancellationTokenSource.Token).AsTask();

        await cancellationTokenSource.CancelAsync();
        Func<Task> act = () => lockTask.WaitAsync(Patience);

        (await act.Should().ThrowAsync<OperationCanceledException>()).Which.CancellationToken.Should().Be(cancellationTokenSource.Token);
        lockTask.IsCanceled.Should().BeTrue();
    }

    [Test]
    public async Task TryLockAsync_When_AlreadyCancelled_Then_ResultShouldBeFalseAndLockShouldBeFree()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        await cancellationTokenSource.CancelAsync();

        using var lockResult = await this.testee.TryLockAsync(cancellationTokenSource.Token);
        var isFree = await RunAsOwnFlow(() => this.TryLockWithoutWaitingAsync());

        using (new AssertionScope())
        {
            lockResult.Check().Should().BeFalse();
            isFree.Should().BeTrue();
        }
    }

    [Test]
    public async Task LockAsync_When_AlreadyCancelled_Then_OperationCanceledExceptionShouldBeThrown()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        await cancellationTokenSource.CancelAsync();

        var lockTask = this.testee.LockAsync(cancellationTokenSource.Token).AsTask();
        Func<Task> act = () => lockTask.WaitAsync(Patience);

        await act.Should().ThrowAsync<OperationCanceledException>();
        lockTask.IsCanceled.Should().BeTrue();
    }

    [Test]
    public async Task LockAsync_When_CancelledAfterTheLockWasAcquired_Then_LockShouldStayHeld()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        bool wasFreeWhileHeld;
        using (await this.testee.LockAsync(cancellationTokenSource.Token))
        {
            await cancellationTokenSource.CancelAsync();
            wasFreeWhileHeld = await RunAsOwnFlow(() => this.TryLockWithoutWaitingAsync());
        }

        var isFree = await RunAsOwnFlow(() => this.TryLockWithoutWaitingAsync());

        using (new AssertionScope())
        {
            wasFreeWhileHeld.Should().BeFalse();
            isFree.Should().BeTrue();
        }
    }

    [Test]
    public async Task TryLockAsync_When_AWaitingFlowIsCancelled_Then_OtherWaitingFlowsShouldAcquireTheLockInOrder()
    {
        var order = new List<int>();
        using var cancellationTokenSource = new CancellationTokenSource();
        var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());
        var first = CallAsOwnFlow(() => AddAsync(1, CancellationToken.None));
        var second = CallAsOwnFlow(() => AddAsync(2, cancellationTokenSource.Token));
        var third = CallAsOwnFlow(() => AddAsync(3, CancellationToken.None));

        await cancellationTokenSource.CancelAsync();
        var wasSecondAcquired = await second.WaitAsync(Patience);
        holder.Dispose();
        await Task.WhenAll(first, third).WaitAsync(Patience);

        using (new AssertionScope())
        {
            wasSecondAcquired.Should().BeFalse();
            order.Should().Equal(1, 3);
        }

        async Task<bool> AddAsync(int value, CancellationToken cancellationToken)
        {
            using var lockResult = await this.testee.TryLockAsync(cancellationToken).ConfigureAwait(false);
            if (lockResult)
            {
                order.Add(value);
                return true;
            }

            return false;
        }
    }

    [Test]
    public async Task TryLockAsync_When_TimeoutElapsesWhileWaiting_Then_ResultShouldBeFalse()
    {
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());

        using var lockResult = await this.testee.TryLockAsync(ShortTimeout).AsTask().WaitAsync(Patience);

        lockResult.Check().Should().BeFalse();
    }

    [Test]
    public async Task LockAsync_When_TimeoutElapsesWhileWaiting_Then_LockNotAcquiredExceptionShouldBeThrown()
    {
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());

        Func<Task> act = () => this.testee.LockAsync(ShortTimeout).AsTask().WaitAsync(Patience);

        await act.Should().ThrowAsync<LockNotAcquiredException>();
    }

    [Test]
    public async Task TryLockAsync_When_TimeoutIsZeroAndLockIsFree_Then_ResultShouldBeTrue()
    {
        using var lockResult = await this.testee.TryLockAsync(TimeSpan.Zero);

        lockResult.Check().Should().BeTrue();
    }

    [Test]
    public async Task LockAsync_When_TimeoutIsZeroAndLockIsHeld_Then_LockNotAcquiredExceptionShouldBeThrown()
    {
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());

        var lockTask = this.testee.LockAsync(TimeSpan.Zero).AsTask();
        Func<Task> act = () => lockTask.WaitAsync(Patience);

        using (new AssertionScope())
        {
            lockTask.IsCompleted.Should().BeTrue();
            await act.Should().ThrowAsync<LockNotAcquiredException>();
        }
    }

    [Test]
    public async Task TryLockAsync_When_AWaitingFlowTimedOut_Then_NextWaitingFlowShouldAcquireTheLock()
    {
        var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());
        var timedOut = CallAsOwnFlow(() => this.TryLockAsync(ShortTimeout));
        var next = CallAsOwnFlow(() => this.TryLockAsync(Patience));

        var wasTimedOutAcquired = await timedOut.WaitAsync(Patience);
        holder.Dispose();
        var wasNextAcquired = await next.WaitAsync(Patience);

        using (new AssertionScope())
        {
            wasTimedOutAcquired.Should().BeFalse();
            wasNextAcquired.Should().BeTrue();
        }
    }

    [Test]
    [Arguments(-2L)]
    [Arguments(int.MaxValue + 1L)]
    public void TryLockAsync_When_TimeoutIsOutOfRange_Then_ArgumentOutOfRangeExceptionShouldBeThrown(long milliseconds)
    {
        Action act = () => this.testee.TryLockAsync(TimeSpan.FromMilliseconds(milliseconds));

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task TryLockAsync_When_CancellationTimesOutWhileWaiting_Then_ResultShouldBeFalse()
    {
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());

        using var lockResult = await this.testee.TryLockAsync(new Cancellation(ShortTimeout)).AsTask().WaitAsync(Patience);

        lockResult.Check().Should().BeFalse();
    }

    [Test]
    public async Task LockAsync_When_CancellationTimesOutWhileWaiting_Then_LockNotAcquiredExceptionShouldBeThrown()
    {
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());

        Func<Task> act = () => this.testee.LockAsync(new Cancellation(ShortTimeout)).AsTask().WaitAsync(Patience);

        await act.Should().ThrowAsync<LockNotAcquiredException>();
    }

    [Test]
    public async Task LockAsync_When_CancellationTokenIsCancelledWhileWaiting_Then_OperationCanceledExceptionShouldBeThrown()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());
        var lockTask = this.testee.LockAsync(new Cancellation(Patience, cancellationTokenSource.Token)).AsTask();

        await cancellationTokenSource.CancelAsync();
        Func<Task> act = () => lockTask.WaitAsync(Patience);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task LockAsync_When_CancellationIsCancelledByAnotherEnabler_Then_OperationCanceledExceptionShouldBeThrown(bool isEnabledBeforeTheRequest)
    {
        var cancellation = new Cancellation(Patience);
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());
        using var earlierEnabler = isEnabledBeforeTheRequest ? cancellation.EnableCancellation() : null;
        var lockTask = this.testee.LockAsync(cancellation).AsTask();
        using var enabler = cancellation.EnableCancellation();

        await enabler.CancelAsync();
        Func<Task> act = () => lockTask.WaitAsync(Patience);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Test]
    public async Task LockAsync_When_CancellationDoesNotEndTheWait_Then_LockShouldBeAcquiredWhenItIsReleased()
    {
        var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());
        var lockTask = this.testee.LockAsync(new Cancellation(Patience)).AsTask();
        var wasWaiting = !lockTask.IsCompleted;

        holder.Dispose();
        using var acquired = await lockTask.WaitAsync(Patience);
        var isHeld = !await RunAsOwnFlow(() => this.TryLockWithoutWaitingAsync());

        using (new AssertionScope())
        {
            wasWaiting.Should().BeTrue();
            isHeld.Should().BeTrue();
        }
    }

    [Test]
    public void Lock_When_HeldByTheSameThread_Then_ItShouldBeAcquiredAgain()
    {
        using (this.testee.Lock())
        using (this.testee.Lock(TimeSpan.Zero))
        using (var lockResult = this.testee.TryLock(TimeSpan.Zero))
        {
            lockResult.Check().Should().BeTrue();
        }
    }

    [Test]
    public async Task TryLock_When_TimeoutElapsesWhileWaiting_Then_ResultShouldBeFalse()
    {
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());

        using var lockResult = await RunBlocking(() => this.testee.TryLock(ShortTimeout));

        lockResult.Check().Should().BeFalse();
    }

    [Test]
    public async Task TryLock_When_CancelledWhileWaiting_Then_ResultShouldBeFalse()
    {
        using var cancellationTokenSource = new CancellationTokenSource(ShortTimeout);
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());

        using var lockResult = await RunBlocking(() => this.testee.TryLock(cancellationTokenSource.Token));

        lockResult.Check().Should().BeFalse();
    }

    [Test]
    public async Task Lock_When_TimeoutElapsesWhileWaiting_Then_LockNotAcquiredExceptionShouldBeThrown()
    {
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());

        Func<Task> act = () => RunBlocking(() => this.testee.Lock(ShortTimeout));

        await act.Should().ThrowAsync<LockNotAcquiredException>();
    }

    [Test]
    public async Task Lock_When_CancelledWhileWaiting_Then_OperationCanceledExceptionShouldBeThrown()
    {
        using var cancellationTokenSource = new CancellationTokenSource(ShortTimeout);
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());

        Func<Task> act = () => RunBlocking(() => this.testee.Lock(cancellationTokenSource.Token));

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Test]
    public async Task Lock_When_CancellationTimesOutWhileWaiting_Then_LockNotAcquiredExceptionShouldBeThrown()
    {
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());

        Func<Task> act = () => RunBlocking(() => this.testee.Lock(new Cancellation(ShortTimeout)));

        await act.Should().ThrowAsync<LockNotAcquiredException>();
    }

    [Test]
    public async Task Lock_When_HeldByAnotherFlow_Then_ItShouldBeAcquiredWhenTheLockIsReleased()
    {
        var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());
        var lockTask = RunAsOwnFlow(() =>
        {
            using (this.testee.Lock(Patience))
            {
                return Task.FromResult(true);
            }
        });

        await Task.Delay(ShortTimeout);
        var wasAcquiredWhileHeld = lockTask.IsCompleted;
        holder.Dispose();
        var wasAcquired = await lockTask.WaitAsync(Patience);

        using (new AssertionScope())
        {
            wasAcquiredWhileHeld.Should().BeFalse();
            wasAcquired.Should().BeTrue();
        }
    }

    [Test]
    public async Task LockAsync_When_HeldThroughABlockingCallOfAnotherFlow_Then_ItShouldBeAcquiredWhenTheLockIsReleased()
    {
        using var isHeld = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var holding = RunAsOwnFlow(() =>
        {
            using (this.testee.Lock())
            {
                isHeld.Set();
                return Task.FromResult(release.Wait(Patience));
            }
        });
        var wasHeld = isHeld.Wait(Patience);
        var lockTask = this.testee.LockAsync().AsTask();
        var wasAcquiredWhileHeld = lockTask.IsCompleted;

        release.Set();
        using var acquired = await lockTask.WaitAsync(Patience);
        var isHeldByWaitingFlow = !await IsFreeAsync(this.testee);
        var wasReleased = await holding.WaitAsync(Patience);

        using (new AssertionScope())
        {
            wasHeld.Should().BeTrue();
            wasAcquiredWhileHeld.Should().BeFalse();
            isHeldByWaitingFlow.Should().BeTrue();
            wasReleased.Should().BeTrue();
        }
    }

    [Test]
    public async Task Dispose_When_CheckIsNotCalled_Then_LockShouldBeReleasedAnyway()
    {
        var lockResult = await CallAsOwnFlow(() => this.testee.TryLockAsync().AsTask());

        Action act = () => lockResult.Dispose();

        act.Should().Throw<LockNotConfirmedException>();
        (await RunAsOwnFlow(() => this.TryLockWithoutWaitingAsync())).Should().BeTrue();
    }

    [Test]
    public async Task Dispose_When_LockResultIsDisposedTwice_Then_LockShouldBeReleasedOnce()
    {
        var first = await this.testee.TryLockAsync();
        var second = await this.testee.TryLockAsync().AsTask().WaitAsync(Patience);
        var wereAcquired = first.Check() && second.Check();

        second.Dispose();
        second.Dispose();
        var wasFreeAfterSecond = await RunAsOwnFlow(() => this.TryLockWithoutWaitingAsync());
        first.Dispose();
        var wasFreeAfterFirst = await RunAsOwnFlow(() => this.TryLockWithoutWaitingAsync());

        using (new AssertionScope())
        {
            wereAcquired.Should().BeTrue();
            wasFreeAfterSecond.Should().BeFalse();
            wasFreeAfterFirst.Should().BeTrue();
        }
    }

    [Test]
    public async Task Dispose_When_LockIsDisposedTwice_Then_LockShouldBeReleasedOnce()
    {
        var first = await this.testee.LockAsync();
        var second = this.testee.Lock(Patience);

        second.Dispose();
        second.Dispose();
        var wasFreeAfterSecond = await RunAsOwnFlow(() => this.TryLockWithoutWaitingAsync());
        first.Dispose();
        var wasFreeAfterFirst = await RunAsOwnFlow(() => this.TryLockWithoutWaitingAsync());

        using (new AssertionScope())
        {
            wasFreeAfterSecond.Should().BeFalse();
            wasFreeAfterFirst.Should().BeTrue();
        }
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    [Arguments(4)]
    [Arguments(5)]
    public async Task Dispose_When_AnotherFlowWaits_Then_WaitingFlowShouldNotContinueInsideDispose(int way)
    {
        var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());
        var waiter = CallAsOwnFlow(async () =>
        {
            using var acquired = await this.TryAcquireAsync(way, CancellationToken.None);
            return acquired != null && !isInsideCall;
        });

        isInsideCall = true;
        holder.Dispose();
        isInsideCall = false;
        var acquiredOutsideDispose = await waiter.WaitAsync(Patience);

        acquiredOutsideDispose.Should().BeTrue();
    }

    [Test]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(4)]
    [Arguments(5)]
    public async Task Cancel_When_AFlowWaits_Then_WaitingFlowShouldNotContinueInsideCancel(int way)
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());
        var waiter = CallAsOwnFlow(async () =>
        {
            using var acquired = await this.TryAcquireAsync(way, cancellationTokenSource.Token);
            return acquired != null || isInsideCall;
        });

        CancelWhileInsideCall(cancellationTokenSource);
        var acquiredOrContinuedInsideCancel = await waiter.WaitAsync(Patience);

        acquiredOrContinuedInsideCancel.Should().BeFalse();
    }

    [Test]
    public async Task TryLock_When_CancelledWhileTheLockIsReleased_Then_LockShouldNotBeLost()
    {
        const int Rounds = 300;
        var failedInRound = -1;
        for (var round = 0; round < Rounds && failedInRound < 0; round++)
        {
            var asyncLock = new AsyncLock();
            using var cancellationTokenSource = new CancellationTokenSource();
            var holder = await CallAsOwnFlow(() => asyncLock.LockAsync().AsTask());
            var thread = new Thread(() =>
            {
                using var lockResult = asyncLock.TryLock(cancellationTokenSource.Token);
                lockResult.Check();
            })
            {
                IsBackground = true,
            };
            thread.Start();
            var isWaiting = WaitUntilBlocked(thread);

            // The wait is cancelled just before, just after or while the lock is released, so that the thread stops waiting at the moment the lock is granted to it.
            switch (round % 3)
            {
                case 0:
                    cancellationTokenSource.Cancel();
                    holder.Dispose();
                    break;
                case 1:
                    holder.Dispose();
                    cancellationTokenSource.Cancel();
                    break;
                default:
                    var cancel = Task.Run(() => cancellationTokenSource.Cancel());
                    holder.Dispose();
                    await cancel;
                    break;
            }

            var hasEnded = thread.Join(Patience);

            // Whether the thread acquired the lock or was cancelled, the lock has to be free afterwards.
            using var lockResult = await CallAsOwnFlow(() => asyncLock.TryLockAsync(TimeSpan.Zero).AsTask());
            if (!isWaiting || !hasEnded || !lockResult)
            {
                failedInRound = round;
            }
        }

        failedInRound.Should().Be(-1);
    }

    [Test]
    public async Task Lock_When_WaitingThreadIsInterrupted_Then_LockShouldNotBeLost()
    {
        const int Rounds = 100;
        var failedInRound = -1;
        for (var round = 0; round < Rounds && failedInRound < 0; round++)
        {
            var asyncLock = new AsyncLock();
            var holder = await CallAsOwnFlow(() => asyncLock.LockAsync().AsTask());
            var thread = new Thread(() =>
            {
                try
                {
                    asyncLock.Lock().Dispose();
                }
                catch (Exception)
                {
                    // The interrupt ends the wait with a ThreadInterruptedException.
                    // When it arrives at the moment the lock is granted, .NET 11 reports a SynchronizationLockException from inside the wait instead.
                }
            })
            {
                IsBackground = true,
            };
            thread.Start();
            var isWaiting = WaitUntilBlocked(thread);

            // In every other round the thread is interrupted at the moment the lock is released, so that it is either interrupted or granted the lock.
            bool hasEnded;
            if (round % 2 == 0)
            {
                thread.Interrupt();
                hasEnded = thread.Join(Patience);
                holder.Dispose();
            }
            else
            {
                var interrupt = Task.Run(() => thread.Interrupt());
                holder.Dispose();
                await interrupt;
                hasEnded = thread.Join(Patience);
            }

            // Whether the thread acquired the lock or was interrupted, the lock has to be free afterwards.
            using var lockResult = await CallAsOwnFlow(() => asyncLock.TryLockAsync(TimeSpan.Zero).AsTask());
            if (!isWaiting || !hasEnded || !lockResult)
            {
                failedInRound = round;
            }
        }

        failedInRound.Should().Be(-1);
    }

    [Test]
    public void AsyncLock_Then_ItShouldNotBeDisposable()
    {
        typeof(AsyncLock).GetInterfaces().Should().BeEmpty();
    }

    [Test]
    public async Task TryLockAsync_When_CancelledWhileTheLockIsReleased_Then_LockShouldNotBeLost()
    {
        const int Rounds = 2000;
        var lostInRound = -1;
        for (var round = 0; round < Rounds && lostInRound < 0; round++)
        {
            var asyncLock = new AsyncLock();
            using var cancellationTokenSource = new CancellationTokenSource();
            var holder = await CallAsOwnFlow(() => asyncLock.LockAsync().AsTask());
            var waiter = CallAsOwnFlow(async () =>
            {
                using var lockResult = await asyncLock.TryLockAsync(cancellationTokenSource.Token).ConfigureAwait(false);
                return lockResult.Check();
            });

            var cancel = Task.Run(() => cancellationTokenSource.Cancel());
            holder.Dispose();
            await Task.WhenAll(cancel, waiter).WaitAsync(Patience);

            // Whether the waiting flow acquired the lock or was cancelled, the lock has to be free afterwards.
            using var lockResult = await CallAsOwnFlow(() => asyncLock.TryLockAsync(TimeSpan.Zero).AsTask());
            if (!lockResult)
            {
                lostInRound = round;
            }
        }

        lostInRound.Should().Be(-1);
    }

    [Test]
    public async Task TryLockAsync_When_FlowsCompeteWithTimeoutsAndCancellation_Then_OnlyOneFlowShouldHoldTheLockAtATime()
    {
        const int Flows = 12;
        const int Rounds = 250;
        var holders = 0;
        var violations = 0;
        var acquisitions = 0;

        var flows = Enumerable.Range(0, Flows).Select(flow => RunAsOwnFlow(async () =>
        {
            var random = new Random(flow);
            for (var round = 0; round < Rounds; round++)
            {
                switch (random.Next(7))
                {
                    case 0:
                        using (await this.testee.LockAsync().ConfigureAwait(false))
                        {
                            await HoldAsync(round).ConfigureAwait(false);
                        }

                        break;
                    case 1:
                        using (var lockResult = await this.testee.TryLockAsync(TimeSpan.FromMilliseconds(random.Next(3))).ConfigureAwait(false))
                        {
                            if (lockResult)
                            {
                                await HoldAsync(round).ConfigureAwait(false);
                            }
                        }

                        break;
                    case 2:
                        using (var cancellationTokenSource = new CancellationTokenSource())
                        {
                            var lockTask = this.testee.TryLockAsync(cancellationTokenSource.Token).AsTask();
                            cancellationTokenSource.CancelAfter(random.Next(3));
                            using var lockResult = await lockTask.ConfigureAwait(false);
                            if (lockResult)
                            {
                                await HoldAsync(round).ConfigureAwait(false);
                            }
                        }

                        break;
                    case 3:
                        using (var cancellationTokenSource = new CancellationTokenSource(random.Next(1, 3)))
                        {
                            try
                            {
                                using (await this.testee.LockAsync(cancellationTokenSource.Token).ConfigureAwait(false))
                                {
                                    await HoldAsync(round).ConfigureAwait(false);
                                }
                            }
                            catch (OperationCanceledException)
                            {
                            }
                        }

                        break;
                    case 4:
                        try
                        {
                            using (await this.testee.LockAsync(new Cancellation(TimeSpan.FromMilliseconds(random.Next(1, 3)))).ConfigureAwait(false))
                            {
                                await HoldAsync(round).ConfigureAwait(false);
                            }
                        }
                        catch (LockNotAcquiredException)
                        {
                        }

                        break;
                    case 5:
                        using (var lockResult = this.testee.TryLock(TimeSpan.FromMilliseconds(random.Next(3))))
                        {
                            if (lockResult)
                            {
                                await HoldAsync(round).ConfigureAwait(false);
                            }
                        }

                        break;
                    default:
                        using (await this.testee.LockAsync().ConfigureAwait(false))
                        {
                            using (await this.testee.LockAsync(TimeSpan.Zero).ConfigureAwait(false))
                            {
                                await HoldAsync(round).ConfigureAwait(false);
                            }

                            using var lockResult = this.testee.TryLock(TimeSpan.Zero);
                            if (!lockResult)
                            {
                                Interlocked.Increment(ref violations);
                            }
                        }

                        break;
                }
            }

            return true;
        })).ToArray();

        await Task.WhenAll(flows).WaitAsync(Patience);
        var isFree = await RunAsOwnFlow(() => this.TryLockWithoutWaitingAsync());

        using (new AssertionScope())
        {
            violations.Should().Be(0);
            acquisitions.Should().BeGreaterThan(0);
            isFree.Should().BeTrue();
        }

        async Task HoldAsync(int round)
        {
            if (Interlocked.Increment(ref holders) != 1)
            {
                Interlocked.Increment(ref violations);
            }

            Interlocked.Increment(ref acquisitions);
            if (round % 3 == 0)
            {
                await Task.Yield();
            }

            Interlocked.Decrement(ref holders);
        }
    }

    [Test]
    public async Task LockAsync_When_AnotherLockIsAcquiredWhileHoldingOne_Then_BothShouldBeAcquiredAgainWithoutWaiting()
    {
        var otherLock = new AsyncLock();
        using (await this.testee.LockAsync())
        using (await otherLock.LockAsync())
        {
            await Task.Yield();
            using var lockResult = this.testee.TryLock(TimeSpan.Zero);
            using var otherLockResult = otherLock.TryLock(TimeSpan.Zero);

            using (new AssertionScope())
            {
                lockResult.Check().Should().BeTrue();
                otherLockResult.Check().Should().BeTrue();
            }
        }
    }

    [Test]
    public async Task TryLock_When_AnotherLockWasAcquiredRepeatedlyWhileHoldingOne_Then_ItShouldStillBeAcquiredAgain()
    {
        const int Rounds = 100;
        var otherLock = new AsyncLock();
        using (await this.testee.LockAsync())
        {
            for (var round = 0; round < Rounds; round++)
            {
                using (await otherLock.LockAsync())
                {
                    await Task.Yield();
                }
            }

            using var lockResult = this.testee.TryLock(TimeSpan.Zero);

            lockResult.Check().Should().BeTrue();
        }
    }

    [Test]
    public async Task Dispose_When_LocksAreReleasedInTheOrderTheyWereAcquired_Then_FlowShouldOnlyHoldTheSecondLock()
    {
        var otherLock = new AsyncLock();
        var first = await this.testee.LockAsync();
        using var second = await otherLock.LockAsync();

        first.Dispose();
        var isFirstFree = await IsFreeAsync(this.testee);
        var isSecondFree = await IsFreeAsync(otherLock);
        using var otherLockResult = otherLock.TryLock(TimeSpan.Zero);

        using (new AssertionScope())
        {
            isFirstFree.Should().BeTrue();
            isSecondFree.Should().BeFalse();
            otherLockResult.Check().Should().BeTrue();
        }
    }

    [Test]
    public async Task LockAsync_When_FlowWaitedForAnotherLockWhileHoldingOne_Then_BothShouldBeAcquiredAgainWithoutWaiting()
    {
        var otherLock = new AsyncLock();
        var otherHolder = await CallAsOwnFlow(() => otherLock.LockAsync().AsTask());
        using (await this.testee.LockAsync())
        {
            var lockTask = otherLock.LockAsync().AsTask();
            var wasWaiting = !lockTask.IsCompleted;
            otherHolder.Dispose();
            using (await lockTask.WaitAsync(Patience))
            {
                using var lockResult = this.testee.TryLock(TimeSpan.Zero);
                using var otherLockResult = otherLock.TryLock(TimeSpan.Zero);

                using (new AssertionScope())
                {
                    wasWaiting.Should().BeTrue();
                    lockResult.Check().Should().BeTrue();
                    otherLockResult.Check().Should().BeTrue();
                }
            }
        }
    }

    [Test]
    public async Task Lock_When_HeldMoreTimesThanTheLockCounts_Then_LockRecursionExceptionShouldBeThrown()
    {
        const int MostHolds = 8_388_607;
        for (var holds = 0; holds < MostHolds; holds++)
        {
            this.testee.Lock(TimeSpan.Zero);
        }

        Action act = () => this.testee.Lock(TimeSpan.Zero);

        using (new AssertionScope())
        {
            act.Should().Throw<LockRecursionException>();
            (await IsFreeAsync(this.testee)).Should().BeFalse();
        }
    }

    [Test]
    public async Task Dispose_When_TheOnlyWaitingFlowHasGivenUp_Then_LockShouldBeFree()
    {
        var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());
        var wasAcquired = await CallAsOwnFlow(() => this.TryLockAsync(ShortTimeout)).WaitAsync(Patience);

        holder.Dispose();
        var isFree = await IsFreeAsync(this.testee);
        var isStillFree = await IsFreeAsync(this.testee);

        using (new AssertionScope())
        {
            wasAcquired.Should().BeFalse();
            isFree.Should().BeTrue();
            isStillFree.Should().BeTrue();
        }
    }

    [Test]
    public async Task LockAsync_When_CancelledWhileWaitingWithATimeout_Then_OperationCanceledExceptionShouldBeThrown()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());
        var lockTask = this.testee.LockAsync(Patience, cancellationTokenSource.Token).AsTask();

        await cancellationTokenSource.CancelAsync();
        Func<Task> act = () => lockTask.WaitAsync(Patience);

        (await act.Should().ThrowAsync<OperationCanceledException>()).Which.CancellationToken.Should().Be(cancellationTokenSource.Token);
        lockTask.IsCanceled.Should().BeTrue();
    }

    [Test]
    public async Task LockAsync_When_TimeoutElapsesWhileWaitingWithAToken_Then_LockNotAcquiredExceptionShouldBeThrown()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());

        Func<Task> act = () => this.testee.LockAsync(ShortTimeout, cancellationTokenSource.Token).AsTask().WaitAsync(Patience);

        await act.Should().ThrowAsync<LockNotAcquiredException>();
    }

    [Test]
    public async Task TryLock_When_FlowsTryWhileTheLockIsPassedOn_Then_NoOtherFlowShouldHoldItAtTheSameTime()
    {
        const int Rounds = 300;
        const int ThreadsOfTheHolder = 2;
        var holdersOfTheFlow = 0;
        var otherHolders = 0;
        var violations = 0;
        var isDone = 0;

        // Two flows wait for the lock in turn, so that it is passed on all the time, and a thread keeps trying to acquire it without waiting.
        var waitingFlows = Enumerable.Range(0, 2).Select(_ => RunAsOwnFlow(async () =>
        {
            var acquisitions = 0;
            while (Volatile.Read(ref isDone) == 0)
            {
                using var lockResult = await this.testee.TryLockAsync().ConfigureAwait(false);
                if (lockResult.Check())
                {
                    EnterAsOther();
                    acquisitions++;
                    await Task.Yield();
                    Interlocked.Decrement(ref otherHolders);
                }
            }

            return acquisitions;
        })).ToArray();
        var tryingThread = StartThread(() =>
        {
            while (Volatile.Read(ref isDone) == 0)
            {
                using var lockResult = this.testee.TryLock(TimeSpan.Zero);
                if (lockResult.Check())
                {
                    EnterAsOther();
                    Interlocked.Decrement(ref otherHolders);
                }
            }
        });

        // The threads belong to the flow that holds the lock for as long as it is held: whether they acquire it again is decided while the last hold is released.
        for (var round = 0; round < Rounds; round++)
        {
            var isRoundDone = 0;
            var started = 0;
            Thread[] threads;
            using (await this.testee.LockAsync())
            {
                threads = Enumerable.Range(0, ThreadsOfTheHolder).Select(_ => StartThread(() =>
                {
                    Interlocked.Increment(ref started);
                    while (Volatile.Read(ref isRoundDone) == 0)
                    {
                        using var lockResult = this.testee.TryLock(TimeSpan.Zero);
                        if (lockResult.Check())
                        {
                            Interlocked.Increment(ref holdersOfTheFlow);
                            if (Volatile.Read(ref otherHolders) != 0)
                            {
                                Interlocked.Increment(ref violations);
                            }

                            Interlocked.Decrement(ref holdersOfTheFlow);
                        }
                    }
                })).ToArray();
                SpinWait.SpinUntil(() => Volatile.Read(ref started) == ThreadsOfTheHolder, Patience);
            }

            Volatile.Write(ref isRoundDone, 1);
            if (!threads.All(x => x.Join(Patience)))
            {
                Interlocked.Increment(ref violations);
            }
        }

        Volatile.Write(ref isDone, 1);
        var acquisitions = await Task.WhenAll(waitingFlows).WaitAsync(Patience);
        var hasEnded = tryingThread.Join(Patience);

        using (new AssertionScope())
        {
            violations.Should().Be(0);
            hasEnded.Should().BeTrue();
            acquisitions.Sum().Should().BeGreaterThan(0);
            (await IsFreeAsync(this.testee)).Should().BeTrue();
        }

        void EnterAsOther()
        {
            if (Interlocked.Increment(ref otherHolders) != 1 || Volatile.Read(ref holdersOfTheFlow) != 0)
            {
                Interlocked.Increment(ref violations);
            }
        }
    }

    [Test]
    public async Task LockAsync_When_LockIsFree_Then_ItShouldAllocateNoMoreThanLock()
    {
        const int Rounds = 100;
        for (var round = 0; round < Rounds; round++)
        {
            using (this.testee.Lock())
            {
            }

            using (await this.testee.LockAsync())
            {
            }
        }

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var round = 0; round < Rounds; round++)
        {
            using (this.testee.Lock())
            {
            }
        }

        var allocatedByLock = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var round = 0; round < Rounds; round++)
        {
            using (await this.testee.LockAsync())
            {
            }
        }

        var allocatedByLockAsync = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        allocatedByLockAsync.Should().Be(allocatedByLock);
    }

    [Test]
    public async Task Dispose_When_FirstOfTwoAcquisitionsIsDisposedTwice_Then_LockShouldBeHeldUntilTheSecondIsDisposed()
    {
        var first = await this.testee.LockAsync();
        var second = this.testee.Lock(Patience);

        first.Dispose();
        first.Dispose();
        var wasFreeAfterFirst = await IsFreeAsync(this.testee);
        second.Dispose();
        var wasFreeAfterSecond = await IsFreeAsync(this.testee);

        using (new AssertionScope())
        {
            wasFreeAfterFirst.Should().BeFalse();
            wasFreeAfterSecond.Should().BeTrue();
        }
    }

    [Test]
    [Arguments(1)]
    [Arguments(4)]
    public async Task Dispose_When_WaitWithATimeoutAndATokenHasEnded_Then_NeitherShouldKeepTheWaitAlive(int way)
    {
        using var cancellationTokenSource = new CancellationTokenSource();

        var wait = await RunAsOwnFlow(() => this.WaitAndReleaseAsync(way, cancellationTokenSource.Token));

        (await AreCollectedAsync(wait)).Should().BeTrue();
    }

    [Test]
    public async Task Cancel_When_AWaitWithATimeoutBegins_Then_NothingShouldKeepTheWaitAlive()
    {
        const int Rounds = 300;
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());
        var waits = new List<WeakReference>();
        for (var round = 0; round < Rounds; round++)
        {
            var currentRound = round;
            waits.Add(await RunAsOwnFlow(() => this.CancelWhileWaitBeginsAsync(currentRound)));
        }

        (await AreCollectedAsync(waits.ToArray())).Should().BeTrue();
    }

    [Test]
    public async Task Dispose_When_AWaitWithATimeoutAndATokenBegins_Then_NeitherShouldKeepTheWaitAlive()
    {
        const int Rounds = 300;
        using var cancellationTokenSource = new CancellationTokenSource();
        var waits = new List<WeakReference>();
        for (var round = 0; round < Rounds; round++)
        {
            var currentRound = round;
            waits.Add(await RunAsOwnFlow(() => this.ReleaseWhileWaitBeginsAsync(currentRound, cancellationTokenSource.Token)));
        }

        (await AreCollectedAsync(waits.ToArray())).Should().BeTrue();
    }

    [Test]
    public void Dispose_When_LockIsAcquiredAgainAfterwards_Then_StateOfTheLockShouldDifferFromTheFirstTime()
    {
        // An owner that is left behind in a flow is told from a later owner by the period of the lock, which every acquisition of a free lock starts anew and which is part of its state.
        // The owner also ends when it releases the lock, and no test can make a flow ask for the lock in the instant between the two. The state is read instead.
        var state = typeof(AsyncLock).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic);
        state.Should().NotBeNull();

        this.testee.Lock(TimeSpan.Zero).Dispose();
        var first = state!.GetValue(this.testee);
        this.testee.Lock(TimeSpan.Zero).Dispose();
        var second = state.GetValue(this.testee);

        second.Should().NotBe(first);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Dispose_When_FlowAcquiresAnotherLockAfterwards_Then_FlowShouldNotKeepTheReleasedHoldAlive(bool isPassedOn)
    {
        var otherLock = new AsyncLock();
        var released = AcquireAndRelease(this.testee, isPassedOn, out var next);

        using (otherLock.Lock(TimeSpan.Zero))
        {
            (await AreCollectedAsync(released)).Should().BeTrue();
        }

        if (next != null)
        {
            (await next.WaitAsync(Patience)).Dispose();
        }
    }

    [Test]
    public async Task TryLockAsync_When_FlowAcquiresAnotherLockAfterItsRequestTimedOut_Then_FlowShouldNotKeepTheRequestAlive()
    {
        var otherLock = new AsyncLock();
        using var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());
        Task<LockResult>? request = this.testee.TryLockAsync(ShortTimeout).AsTask();
        var timedOut = new WeakReference(request);
        using (var lockResult = await request.WaitAsync(Patience))
        {
            lockResult.Check();
        }

        request = null;
        using (otherLock.Lock(TimeSpan.Zero))
        {
            (await AreCollectedAsync(timedOut)).Should().BeTrue();
        }
    }

    [Test]
    public async Task LockAsync_When_FlowAsksAgainWhileItsRequestWaits_Then_FlowShouldNotKeepTheEarlierRequestAlive()
    {
        var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask());
        var earlier = this.AskAndReleaseWhenAcquired();
        var later = this.testee.LockAsync().AsTask();

        holder.Dispose();
        using (await later.WaitAsync(Patience))
        {
            (await AreCollectedAsync(earlier)).Should().BeTrue();
        }
    }

    // Runs the function on the thread pool without the execution context of the caller, which makes it a flow of its own.
    private static Task<TResult> RunAsOwnFlow<TResult>(Func<Task<TResult>> function)
    {
        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(function);
        }
    }

    // Makes a call that blocks its thread on another thread, so that a call that never returns fails the test instead of hanging the test run.
    private static Task<TResult> RunBlocking<TResult>(Func<TResult> function)
    {
        return Task.Run(function).WaitAsync(Patience);
    }

    // Calls the function from an async method. What the function acquires is not recognized as held by the caller, as long as the caller holds nothing itself.
    private static async Task<TResult> CallAsOwnFlow<TResult>(Func<Task<TResult>> function)
    {
        return await function().ConfigureAwait(false);
    }

    // Waits until the thread blocks, which it does when it waits for the lock.
    private static bool WaitUntilBlocked(Thread thread)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        while (!thread.ThreadState.HasFlag(ThreadState.WaitSleepJoin))
        {
            if (stopwatch.Elapsed > Patience)
            {
                return false;
            }

            Thread.Yield();
        }

        return true;
    }

    private static void CancelWhileInsideCall(CancellationTokenSource cancellationTokenSource)
    {
        isInsideCall = true;
        cancellationTokenSource.Cancel();
        isInsideCall = false;
    }

    private static void AssertEachTwoItemShouldBeEqual(List<int> list)
    {
        (list.Count % 2).Should().Be(0);
        for (int i = 0; i < list.Count - 1; i += 2)
        {
            list[i].Should().Be(list[i + 1]);
        }
    }

    // Starts a thread, which belongs to the flow that starts it.
    private static Thread StartThread(Action action)
    {
        var thread = new Thread(() => action()) { IsBackground = true };
        thread.Start();
        return thread;
    }

    // Continues the method that awaits it on a new thread, so that what follows never runs on the thread that ran what came before.
    private static NewThreadAwaitable ContinueOnNewThread()
    {
        return default;
    }

    private static Task<bool> IsFreeAsync(AsyncLock asyncLock)
    {
        return RunAsOwnFlow(async () =>
        {
            using var lockResult = await asyncLock.TryLockAsync(TimeSpan.Zero).ConfigureAwait(false);
            return lockResult.Check();
        });
    }

    // Tells whether the objects are collected, which takes a moment when something that is about to let go of them still refers to them.
    private static async Task<bool> AreCollectedAsync(params WeakReference[] weakReferences)
    {
        for (var attempt = 0; attempt < 100 && weakReferences.Any(x => x.IsAlive); attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            if (weakReferences.Any(x => x.IsAlive))
            {
                await Task.Delay(10).ConfigureAwait(false);
            }
        }

        return !weakReferences.Any(x => x.IsAlive);
    }

    // Acquires the lock and releases it, after another flow has asked for it when the lock is to be passed on. Returns a weak reference to what was acquired.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AcquireAndRelease(AsyncLock asyncLock, bool isPassedOn, out Task<IDisposable>? next)
    {
        Task<IDisposable>? waiting = null;
        var otherFlow = ExecutionContext.Capture();
        var hold = asyncLock.Lock(TimeSpan.Zero);
        if (isPassedOn && otherFlow != null)
        {
            ExecutionContext.Run(otherFlow, _ => waiting = asyncLock.LockAsync().AsTask(), null);
        }

        hold.Dispose();
        next = waiting;
        return new WeakReference(hold);
    }

    private Task<bool> TryLockWithoutWaitingAsync()
    {
        return this.TryLockAsync(TimeSpan.Zero);
    }

    private async Task<bool> TryLockAsync(TimeSpan timeout)
    {
        using var lockResult = await this.testee.TryLockAsync(timeout).ConfigureAwait(false);
        return lockResult;
    }

    private async Task<int> LockRecursivelyAsync(int remaining)
    {
        using (await this.testee.LockAsync().ConfigureAwait(false))
        {
            await Task.Yield();
            return remaining == 0 ? 0 : 1 + await this.LockRecursivelyAsync(remaining - 1).ConfigureAwait(false);
        }
    }

    // Acquires the lock in one of the ways that do not block a thread, which differ in how a wait for the lock is carried out. Returns null when the lock was not acquired.
    private async Task<IDisposable?> TryAcquireAsync(int way, CancellationToken cancellationToken)
    {
        try
        {
            switch (way)
            {
                case 0:
                    return await this.testee.LockAsync().ConfigureAwait(false);
                case 1:
                    return await this.testee.LockAsync(Patience, cancellationToken).ConfigureAwait(false);
                case 2:
                    return await this.testee.LockAsync(new Cancellation(Patience, cancellationToken)).ConfigureAwait(false);
                default:
                    var lockResult = way switch
                    {
                        3 => await this.testee.TryLockAsync().ConfigureAwait(false),
                        4 => await this.testee.TryLockAsync(Patience, cancellationToken).ConfigureAwait(false),
                        _ => await this.testee.TryLockAsync(new Cancellation(Patience, cancellationToken)).ConfigureAwait(false),
                    };
                    if (lockResult.Check())
                    {
                        return lockResult;
                    }

                    lockResult.Dispose();
                    return null;
            }
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    // Waits for the lock while another flow holds it, releases it once it is acquired, and returns a weak reference to what the wait returned.
    private async Task<WeakReference> WaitAndReleaseAsync(int way, CancellationToken cancellationToken)
    {
        var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask()).ConfigureAwait(false);
        var waiting = this.TryAcquireAsync(way, cancellationToken);
        holder.Dispose();
        var acquired = await waiting.WaitAsync(Patience).ConfigureAwait(false);
        acquired?.Dispose();
        return new WeakReference(acquired);
    }

    // Asks for the lock just as another thread requests cancellation, with a timeout that does not elapse, and returns a weak reference to the wait.
    // The thread is ready and waits a different number of moments in each round, so that cancellation is requested at every point at which the wait begins.
    private async Task<WeakReference> CancelWhileWaitBeginsAsync(int round)
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        var isReady = 0;
        var isAsking = 0;
        var cancelling = StartThread(() =>
        {
            Volatile.Write(ref isReady, 1);
            while (Volatile.Read(ref isAsking) == 0)
            {
            }

            Thread.SpinWait(round % 50);
            cancellationTokenSource.Cancel();
        });
        SpinWait.SpinUntil(() => Volatile.Read(ref isReady) == 1, Patience);
        Task waiting;
        if (round % 2 == 0)
        {
            Volatile.Write(ref isAsking, 1);
            var lockTask = this.testee.LockAsync(Patience, cancellationTokenSource.Token).AsTask();
            waiting = lockTask;
            try
            {
                (await lockTask.WaitAsync(Patience).ConfigureAwait(false)).Dispose();
            }
            catch (OperationCanceledException)
            {
            }
        }
        else
        {
            Volatile.Write(ref isAsking, 1);
            var tryLockTask = this.testee.TryLockAsync(Patience, cancellationTokenSource.Token).AsTask();
            waiting = tryLockTask;
            using var lockResult = await tryLockTask.WaitAsync(Patience).ConfigureAwait(false);
            lockResult.Check();
        }

        cancelling.Join(Patience);
        return new WeakReference(waiting);
    }

    // Asks for the lock without waiting for the request, which releases the lock as soon as it is acquired, and returns a weak reference to the request.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference AskAndReleaseWhenAcquired()
    {
        var lockTask = this.testee.LockAsync().AsTask();
        _ = ReleaseWhenAcquiredAsync(lockTask);
        return new WeakReference(lockTask);

        static async Task ReleaseWhenAcquiredAsync(Task<IDisposable> lockTask)
        {
            (await lockTask.WaitAsync(Patience).ConfigureAwait(false)).Dispose();
        }
    }

    // Asks for the lock just as another thread releases it, with a timeout that does not elapse and a token that is not cancelled, and returns a weak reference to what was acquired.
    // The thread is ready and waits a different number of moments in each round, so that the lock is released at every point at which the wait begins.
    private async Task<WeakReference> ReleaseWhileWaitBeginsAsync(int round, CancellationToken cancellationToken)
    {
        var holder = await CallAsOwnFlow(() => this.testee.LockAsync().AsTask()).ConfigureAwait(false);
        var isReady = 0;
        var isAsking = 0;
        var releasing = StartThread(() =>
        {
            Volatile.Write(ref isReady, 1);
            while (Volatile.Read(ref isAsking) == 0)
            {
            }

            Thread.SpinWait(round % 50);
            holder.Dispose();
        });
        SpinWait.SpinUntil(() => Volatile.Read(ref isReady) == 1, Patience);
        Volatile.Write(ref isAsking, 1);
        var acquired = await this.TryAcquireAsync(round % 2 == 0 ? 1 : 4, cancellationToken).WaitAsync(Patience).ConfigureAwait(false);
        acquired?.Dispose();
        releasing.Join(Patience);
        return new WeakReference(acquired);
    }

    private readonly struct NewThreadAwaitable : INotifyCompletion
    {
        public bool IsCompleted => false;

        public NewThreadAwaitable GetAwaiter()
        {
            return this;
        }

        public void OnCompleted(Action continuation)
        {
            StartThread(continuation);
        }

        public void GetResult()
        {
        }
    }
}
