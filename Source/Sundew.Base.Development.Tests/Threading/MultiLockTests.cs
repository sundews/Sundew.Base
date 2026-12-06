// --------------------------------------------------------------------------------------------------------------------
// <copyright file="MultiLockTests.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.Tests.Threading;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using AwesomeAssertions.Execution;
using Sundew.Base.Threading;

// The methods of the lock that block the thread are called from async tests on purpose.
#pragma warning disable VSTHRD103
public class MultiLockTests
{
    // The number of ways to wait for a set without blocking a thread, see AcquireAsync.
    private const int WaysToWait = 6;

    // The time a test waits for something that has to happen. It is only reached when the lock is stuck, so that a test fails instead of hanging.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    // The time a wait for a key that is held lasts before the test ends it.
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(20);

    // The ways to wait that a cancellation token can end, see AcquireAsync.
    private static readonly int[] WaysWithALimit = [1, 2, 4, 5];

    [ThreadStatic]
    private static bool isInsideCall;

    private readonly object one = new();
    private readonly object two = new();
    private readonly object three = new();
    private readonly MultiLock testee = new();

    // The flow of execution that the fixture was created in, which holds no keys. What a test does as another flow runs in it, so that the test is not taken for the holder.
    private readonly ExecutionContext otherFlow = ExecutionContext.Capture()!;

    [Test]
    public async Task LockAsync_When_SetsShareNoKey_Then_BothShouldBeHeldAtOnce()
    {
        using var holder = await this.Ask(() => this.testee.LockAsync([this.one, this.two]).AsTask());
        using var lockResult = await this.Ask(() => this.testee.For([this.three]).TryLockAsync(TimeSpan.Zero).AsTask());

        lockResult.Check().Should().BeTrue();
    }

    [Test]
    public void TryLock_When_SetSharesAKeyWithAHeldSet_Then_ResultShouldBeFalseAndNoneOfItsKeysShouldBeTaken()
    {
        using var holder = this.Hold(this.one, this.two);

        using var lockResult = this.Ask(() => this.testee.For([this.three, this.two]).TryLock(TimeSpan.Zero));
        var isOtherKeyFree = this.IsFree(this.three);

        using (new AssertionScope())
        {
            lockResult.Check().Should().BeFalse();
            isOtherKeyFree.Should().BeTrue();
        }
    }

    [Test]
    public void Dispose_When_SetIsReleased_Then_ItsKeysShouldBeFree()
    {
        var holder = this.Hold(this.one, this.two);
        var wereFreeWhileHeld = this.IsFree(this.one) || this.IsFree(this.two);

        holder.Dispose();

        using (new AssertionScope())
        {
            wereFreeWhileHeld.Should().BeFalse();
            this.IsFree(this.one, this.two).Should().BeTrue();
        }
    }

    [Test]
    public void Dispose_When_CalledAgainAfterTheKeyWasAcquiredByAnother_Then_TheKeyShouldStayHeld()
    {
        var first = this.Hold(this.one);
        first.Dispose();
        using (this.Hold(this.one))
        {
            first.Dispose();

            this.IsFree(this.one).Should().BeFalse();
        }
    }

    [Test]
    public async Task LockAsync_When_AKeyIsHeld_Then_SetShouldBeAcquiredWhenTheKeyIsReleased()
    {
        var holder = this.Hold(this.two);
        var lockTask = this.Ask(() => this.testee.LockAsync([this.one, this.two]).AsTask());
        var wasWaiting = !lockTask.IsCompleted;

        holder.Dispose();
        using (await lockTask.WaitAsync(Patience))
        {
            using (new AssertionScope())
            {
                wasWaiting.Should().BeTrue();
                this.IsFree(this.one).Should().BeFalse();
                this.IsFree(this.two).Should().BeFalse();
            }
        }
    }

    [Test]
    public async Task TryLock_When_AnEarlierRequestWaitsForTheKey_Then_ResultShouldBeFalse()
    {
        var holder = this.Hold(this.two);
        var earlier = this.Ask(() => this.testee.LockAsync([this.one, this.two]).AsTask());

        // The first key is free, and the earlier request does not hold it while it waits, but a later request must not take it.
        var isWantedKeyFree = this.IsFree(this.one);
        var isOtherKeyFree = this.IsFree(this.three);
        holder.Dispose();
        (await earlier.WaitAsync(Patience)).Dispose();

        using (new AssertionScope())
        {
            isWantedKeyFree.Should().BeFalse();
            isOtherKeyFree.Should().BeTrue();
        }
    }

    [Test]
    public async Task LockAsync_When_ItSharesNoKeyWithTheRequestsThatWait_Then_ItShouldNotWait()
    {
        var holder = this.Hold(this.one);
        var waiting = this.Ask(() => this.testee.LockAsync([this.one]).AsTask());

        var passing = this.Ask(() => this.testee.LockAsync([this.two]).AsTask());
        var hasPassed = passing.IsCompleted;
        var wasWaiting = !waiting.IsCompleted;
        (await passing.WaitAsync(Patience)).Dispose();
        holder.Dispose();
        (await waiting.WaitAsync(Patience)).Dispose();

        using (new AssertionScope())
        {
            hasPassed.Should().BeTrue();
            wasWaiting.Should().BeTrue();
        }
    }

    [Test]
    public async Task LockAsync_When_RequestsShareAKey_Then_TheyShouldAcquireTheirSetsInTheOrderTheyAsked()
    {
        const int Waiters = 3 * WaysToWait;
        var order = new List<int>();
        using var cancellationTokenSource = new CancellationTokenSource();
        var holder = this.Hold(this.one);
        var waiters = Enumerable.Range(0, Waiters).Select(index => AddAsync(this.testee.For([new object(), this.one]), index)).ToArray();

        holder.Dispose();
        await Task.WhenAll(waiters).WaitAsync(Patience);

        order.Should().Equal(Enumerable.Range(0, Waiters));

        async Task<int> AddAsync(MultiLock.LockSet lockSet, int index)
        {
            using (await TryAcquireAsync(lockSet, index % WaysToWait, cancellationTokenSource.Token).ConfigureAwait(false))
            {
                order.Add(index);
                await Task.Yield();
                return index;
            }
        }
    }

    [Test]
    public async Task TryLock_When_ThreadsAndAsyncFlowsWait_Then_TheyShouldAcquireTheirSetsInTheOrderTheyAsked()
    {
        const int Waiters = 2 * WaysToWait;
        var order = new ConcurrentQueue<int>();
        var threads = new List<TestThread>();
        var flows = new List<Task<int>>();
        var haveThreadsWaited = true;
        var holder = this.Hold(this.one);

        // Every other waiter is a thread that blocks, which is in the queue once it has blocked. The waiters in between do not block, and each waits in another way.
        for (var index = 0; index < Waiters; index++)
        {
            var waiter = index;
            var lockSet = this.testee.For([this.one, new object()]);
            if (waiter % 2 == 0)
            {
                var thread = StartThread(() =>
                {
                    using var lockResult = lockSet.TryLock(Patience);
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
                flows.Add(AddAsync(lockSet, waiter));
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

        async Task<int> AddAsync(MultiLock.LockSet lockSet, int waiter)
        {
            using (await TryAcquireAsync(lockSet, waiter / 2, CancellationToken.None).ConfigureAwait(false))
            {
                order.Enqueue(waiter);
                await Task.Yield();
                return waiter;
            }
        }
    }

    [Test]
    public async Task LockAsync_When_RequestsThatWaitShareNoKey_Then_TheyShouldHoldTheirSetsAtOnce()
    {
        var holder = this.Hold(this.one, this.two);
        var first = this.Ask(() => this.testee.LockAsync([this.one]).AsTask());
        var second = this.Ask(() => this.testee.LockAsync([this.two]).AsTask());
        var wereWaiting = !first.IsCompleted && !second.IsCompleted;

        holder.Dispose();
        using var firstHold = await first.WaitAsync(Patience);
        using var secondHold = await second.WaitAsync(Patience);

        wereWaiting.Should().BeTrue();
    }

    [Test]
    public async Task Dispose_When_TheFirstRequestForTheKeyCannotBeAdmitted_Then_TheRequestBehindItShouldKeepWaiting()
    {
        var holderOfOne = this.Hold(this.one);
        var holderOfTwo = this.Hold(this.two);
        var first = this.Ask(() => this.testee.LockAsync([this.one, this.two]).AsTask());
        var second = this.Ask(() => this.testee.LockAsync([this.two]).AsTask());

        holderOfTwo.Dispose();
        var wasAnyAdmittedWhileFirstCouldNotBe = first.IsCompleted || second.IsCompleted || this.IsFree(this.two);
        holderOfOne.Dispose();
        var firstHold = await first.WaitAsync(Patience);
        var wasSecondAdmittedWhileFirstHeldTheKey = second.IsCompleted;
        firstHold.Dispose();
        (await second.WaitAsync(Patience)).Dispose();

        using (new AssertionScope())
        {
            wasAnyAdmittedWhileFirstCouldNotBe.Should().BeFalse();
            wasSecondAdmittedWhileFirstHeldTheKey.Should().BeFalse();
        }
    }

    [Test]
    public async Task Dispose_When_TheFirstRequestForTheKeyIsBehindAnotherRequestForAnotherKey_Then_ItShouldKeepWaiting()
    {
        var holderOfOne = this.Hold(this.one);
        var holderOfThree = this.Hold(this.three);
        var earlier = this.Ask(() => this.testee.LockAsync([this.two, this.three]).AsTask());
        var later = this.Ask(() => this.testee.LockAsync([this.one, this.two]).AsTask());

        // The keys of the later request are free once the first key is released, but the earlier request is in front of it for the second key.
        holderOfOne.Dispose();
        var wasLaterAdmittedBeforeEarlier = later.IsCompleted;
        holderOfThree.Dispose();
        var earlierHold = await earlier.WaitAsync(Patience);
        var wasLaterAdmittedWhileEarlierHeldTheKey = later.IsCompleted;
        earlierHold.Dispose();
        (await later.WaitAsync(Patience)).Dispose();

        using (new AssertionScope())
        {
            wasLaterAdmittedBeforeEarlier.Should().BeFalse();
            wasLaterAdmittedWhileEarlierHeldTheKey.Should().BeFalse();
        }
    }

    [Test]
    public async Task LockAsync_When_ARequestThatWaitsIsCancelled_Then_TheRequestsBehindItShouldNoLongerWaitForIt()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        var holder = this.Hold(this.one);
        var first = this.Ask(() => this.testee.LockAsync([this.one, this.two], cancellationTokenSource.Token).AsTask());
        var second = this.Ask(() => this.testee.LockAsync([this.two, this.three]).AsTask());
        var third = this.Ask(() => this.testee.LockAsync([this.three]).AsTask());
        var wereWaiting = !first.IsCompleted && !second.IsCompleted && !third.IsCompleted;

        // The second request only waits behind the first one, and the third one behind the second one.
        await cancellationTokenSource.CancelAsync();
        var secondHold = await second.WaitAsync(Patience);
        var wasThirdWaiting = !third.IsCompleted;
        secondHold.Dispose();
        (await third.WaitAsync(Patience)).Dispose();
        Func<Task> act = () => first.WaitAsync(Patience);

        using (new AssertionScope())
        {
            wereWaiting.Should().BeTrue();
            wasThirdWaiting.Should().BeTrue();
            await act.Should().ThrowAsync<OperationCanceledException>();
            this.IsFree(this.one).Should().BeFalse();
        }

        holder.Dispose();
    }

    [Test]
    public async Task TryLockAsync_When_ARequestThatWaitsTimedOut_Then_TheRequestBehindItShouldAcquireItsSet()
    {
        var holder = this.Hold(this.one);
        var timedOut = TryLockAsync(this.testee.For([this.one, this.two]), ShortTimeout);
        var next = TryLockAsync(this.testee.For([this.two]), Patience);
        var wasNextWaiting = !next.IsCompleted;

        var wasTimedOutAcquired = await timedOut.WaitAsync(Patience);
        var wasNextAcquired = await next.WaitAsync(Patience);
        holder.Dispose();

        using (new AssertionScope())
        {
            wasNextWaiting.Should().BeTrue();
            wasTimedOutAcquired.Should().BeFalse();
            wasNextAcquired.Should().BeTrue();
        }

        static async Task<bool> TryLockAsync(MultiLock.LockSet lockSet, TimeSpan timeout)
        {
            using var lockResult = await lockSet.TryLockAsync(timeout).ConfigureAwait(false);
            return lockResult;
        }
    }

    [Test]
    public async Task LockAsync_When_TheFlowHoldsTheKeys_Then_TheyShouldBeAcquiredAgainWithoutWaiting()
    {
        using (await this.testee.LockAsync([this.one, this.two]))
        using (await this.testee.For([this.two, this.one]).LockAsync(TimeSpan.Zero))
        using (this.testee.For([this.two]).Lock(TimeSpan.Zero))
        using (var lockResult = await this.testee.For([this.one]).TryLockAsync(TimeSpan.Zero))
        {
            using (new AssertionScope())
            {
                lockResult.Check().Should().BeTrue();
                this.IsFree(this.one).Should().BeFalse();
                this.IsFree(this.two).Should().BeFalse();
            }
        }

        this.IsFree(this.one, this.two).Should().BeTrue();
    }

    [Test]
    public async Task LockAsync_When_HeldByCallingMethods_Then_CalledMethodsShouldAcquireTheKeysAgain()
    {
        const int Depth = 50;

        var result = await this.LockRecursivelyAsync(Depth).WaitAsync(Patience);

        using (new AssertionScope())
        {
            result.Should().Be(Depth);
            this.IsFree(this.one, this.two).Should().BeTrue();
        }
    }

    [Test]
    public async Task Lock_When_HeldByAsyncFlow_Then_ItShouldBeAcquiredAgainWithoutWaiting()
    {
        using (await this.testee.LockAsync([this.one]))
        {
            await ContinueOnNewThread();
            using (this.testee.For([this.one]).Lock(TimeSpan.Zero))
            using (var lockResult = this.testee.For([this.one]).TryLock(TimeSpan.Zero))
            {
                lockResult.Check().Should().BeTrue();
            }
        }
    }

    [Test]
    public async Task LockAsync_When_HeldThroughABlockingCall_Then_ItShouldBeAcquiredAgainWithoutWaiting()
    {
        using (this.testee.Lock([this.one]))
        {
            await ContinueOnNewThread();
            using (await this.testee.For([this.one]).LockAsync(TimeSpan.Zero))
            using (var lockResult = await this.testee.For([this.one]).TryLockAsync(TimeSpan.Zero))
            {
                lockResult.Check().Should().BeTrue();
            }
        }
    }

    [Test]
    public void Lock_When_HeldByTheSameThread_Then_ItShouldBeAcquiredAgain()
    {
        using (this.testee.Lock([this.one, this.two]))
        using (this.testee.For([this.one]).Lock(TimeSpan.Zero))
        using (var lockResult = this.testee.For([this.two, this.one]).TryLock(TimeSpan.Zero))
        {
            lockResult.Check().Should().BeTrue();
        }
    }

    [Test]
    public async Task Dispose_When_AcquiredTwice_Then_KeyShouldBeHeldUntilBothAreDisposed()
    {
        var first = await this.testee.LockAsync([this.one, this.two]);
        var second = await this.testee.LockAsync([this.two]).AsTask().WaitAsync(Patience);

        first.Dispose();
        var wasOneFreeAfterFirst = this.IsFree(this.one);
        var wasTwoFreeAfterFirst = this.IsFree(this.two);
        bool wasTwoAcquiredAgainAfterFirst;
        using (var lockResult = this.testee.For([this.two]).TryLock(TimeSpan.Zero))
        {
            wasTwoAcquiredAgainAfterFirst = lockResult.Check();
        }

        second.Dispose();
        var wasTwoFreeAfterSecond = this.IsFree(this.two);

        using (new AssertionScope())
        {
            wasOneFreeAfterFirst.Should().BeTrue();
            wasTwoFreeAfterFirst.Should().BeFalse();
            wasTwoAcquiredAgainAfterFirst.Should().BeTrue();
            wasTwoFreeAfterSecond.Should().BeTrue();
        }
    }

    [Test]
    public void Dispose_When_AnotherKeyIsHeldTwiceAtThatMoment_Then_KeyThatWasHeldTwiceBeforeShouldBeFree()
    {
        var first = this.testee.Lock([this.one]);
        this.testee.For([this.one]).Lock(Patience).Dispose();
        bool wasFree;
        using (this.testee.Lock([this.two]))
        using (this.testee.For([this.two]).Lock(Patience))
        {
            // The lock counts the holds on top of the first one for each key and for all keys together, and the two differ here.
            first.Dispose();
            wasFree = this.IsFree(this.one);
        }

        using (new AssertionScope())
        {
            wasFree.Should().BeTrue();
            this.IsFree(this.one, this.two).Should().BeTrue();
        }
    }

    [Test]
    public async Task Dispose_When_FirstOfTwoAcquisitionsIsDisposedTwice_Then_KeyShouldBeHeldUntilTheSecondIsDisposed()
    {
        var first = await this.testee.LockAsync([this.one]);
        var second = this.testee.For([this.one]).Lock(Patience);

        first.Dispose();
        first.Dispose();
        var wasFreeAfterFirst = this.IsFree(this.one);
        second.Dispose();
        var wasFreeAfterSecond = this.IsFree(this.one);

        using (new AssertionScope())
        {
            wasFreeAfterFirst.Should().BeFalse();
            wasFreeAfterSecond.Should().BeTrue();
        }
    }

    [Test]
    public async Task Dispose_When_ResultIsDisposedTwice_Then_KeyShouldBeReleasedOnce()
    {
        var first = await this.testee.For([this.one]).TryLockAsync();
        var second = await this.testee.For([this.one]).TryLockAsync().AsTask().WaitAsync(Patience);
        var wereAcquired = first.Check() && second.Check();

        second.Dispose();
        second.Dispose();
        var wasFreeAfterSecond = this.IsFree(this.one);
        first.Dispose();
        var wasFreeAfterFirst = this.IsFree(this.one);

        using (new AssertionScope())
        {
            wereAcquired.Should().BeTrue();
            wasFreeAfterSecond.Should().BeFalse();
            wasFreeAfterFirst.Should().BeTrue();
        }
    }

    [Test]
    public async Task TryLockAsync_When_TaskIsStartedWhileTheKeyIsHeld_Then_TaskShouldAcquireTheKeyAsWell()
    {
        using (await this.testee.LockAsync([this.one]))
        {
            var result = await Task.Run(() => this.TryLockWithoutWaitingAsync(this.one));

            result.Should().BeTrue();
        }
    }

    [Test]
    public async Task TryLockAsync_When_TaskWasStartedWhileTheKeyWasHeldAndAnotherFlowHoldsIt_Then_ResultShouldBeFalse()
    {
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<bool> startedWhileHeld;
        using (await this.testee.LockAsync([this.one]))
        {
            startedWhileHeld = Task.Run(async () =>
            {
                await released.Task.WaitAsync(Patience).ConfigureAwait(false);
                return await this.TryLockWithoutWaitingAsync(this.one).ConfigureAwait(false);
            });
        }

        using var holder = this.Hold(this.one);
        released.SetResult();
        var result = await startedWhileHeld.WaitAsync(Patience);

        result.Should().BeFalse();
    }

    [Test]
    public async Task TryLockAsync_When_SetWasAcquiredByAnAwaitedAsyncMethod_Then_CallerShouldNotBeRecognizedAsHolder()
    {
        async Task<IDisposable> AcquireAsync()
        {
            return await this.testee.LockAsync([this.one]);
        }

        using var holder = await AcquireAsync();

        using var lockResult = await this.testee.For([this.one]).TryLockAsync(TimeSpan.Zero);

        lockResult.Check().Should().BeFalse();
    }

    [Test]
    public async Task TryLock_When_TheFlowHoldsSomeOfTheKeys_Then_TheOthersShouldBeAcquiredAsWell()
    {
        using (await this.testee.LockAsync([this.one]))
        {
            bool wasAcquired;
            bool wasOtherKeyFreeWhileHeld;
            using (var lockResult = this.testee.For([this.one, this.two]).TryLock(TimeSpan.Zero))
            {
                wasAcquired = lockResult.Check();
                wasOtherKeyFreeWhileHeld = this.IsFree(this.two);
            }

            using (new AssertionScope())
            {
                wasAcquired.Should().BeTrue();
                wasOtherKeyFreeWhileHeld.Should().BeFalse();
                this.IsFree(this.two).Should().BeTrue();
                this.IsFree(this.one).Should().BeFalse();
            }
        }
    }

    [Test]
    public async Task LockAsync_When_TheFlowHoldsSomeOfTheKeysAndAnotherFlowHoldsTheOthers_Then_ItShouldWaitForTheOthers()
    {
        var holderOfTwo = this.Hold(this.two);
        using (await this.testee.LockAsync([this.one]))
        {
            var lockTask = this.testee.LockAsync([this.one, this.two]).AsTask();
            var wasWaiting = !lockTask.IsCompleted;
            holderOfTwo.Dispose();
            bool wereHeldByTheRequest;
            using (await lockTask.WaitAsync(Patience))
            {
                wereHeldByTheRequest = !this.IsFree(this.one) && !this.IsFree(this.two);
            }

            using (new AssertionScope())
            {
                wasWaiting.Should().BeTrue();
                wereHeldByTheRequest.Should().BeTrue();
                this.IsFree(this.two).Should().BeTrue();
                this.IsFree(this.one).Should().BeFalse();
            }
        }

        this.IsFree(this.one).Should().BeTrue();
    }

    [Test]
    public async Task Dispose_When_TheFlowWaitsForOtherKeys_Then_TheKeysItHeldShouldStayHeldForTheRequest()
    {
        var holderOfTwo = this.Hold(this.two);
        var outer = await this.testee.LockAsync([this.one]);
        var lockTask = this.testee.LockAsync([this.one, this.two]).AsTask();

        // The request holds the first key while it waits for the second one, so the key is not free when the acquisition that took it is disposed.
        outer.Dispose();
        var wasFreeWhileWaiting = this.IsFree(this.one);
        holderOfTwo.Dispose();
        var inner = await lockTask.WaitAsync(Patience);
        var wasFreeWhileHeld = this.IsFree(this.one);
        inner.Dispose();

        using (new AssertionScope())
        {
            wasFreeWhileWaiting.Should().BeFalse();
            wasFreeWhileHeld.Should().BeFalse();
            this.IsFree(this.one, this.two).Should().BeTrue();
        }
    }

    [Test]
    public async Task TryLock_When_TheFlowHoldsSomeOfTheKeysAndDoesNotWaitForTheOthers_Then_ItsOwnKeysShouldBeReleasedWithItsAcquisition()
    {
        using var holderOfTwo = this.Hold(this.two);
        var outer = await this.testee.LockAsync([this.one]);
        bool wasAcquired;
        using (var lockResult = this.testee.For([this.two, this.one]).TryLock(TimeSpan.Zero))
        {
            wasAcquired = lockResult.Check();
        }

        var wasFreeWhileHeld = this.IsFree(this.one);
        outer.Dispose();

        using (new AssertionScope())
        {
            wasAcquired.Should().BeFalse();
            wasFreeWhileHeld.Should().BeFalse();
            this.IsFree(this.one).Should().BeTrue();
        }
    }

    [Test]
    public async Task TryLockAsync_When_TheFlowGivesUpWaitingForOtherKeys_Then_ItsOwnKeysShouldBeReleasedWithItsAcquisition()
    {
        using var holderOfTwo = this.Hold(this.two);
        var outer = await this.testee.LockAsync([this.one]);
        bool wasAcquired;
        using (var lockResult = await this.testee.For([this.one, this.two]).TryLockAsync(ShortTimeout).AsTask().WaitAsync(Patience))
        {
            wasAcquired = lockResult.Check();
        }

        var wasFreeWhileHeld = this.IsFree(this.one);
        outer.Dispose();

        using (new AssertionScope())
        {
            wasAcquired.Should().BeFalse();
            wasFreeWhileHeld.Should().BeFalse();
            this.IsFree(this.one).Should().BeTrue();
        }
    }

    [Test]
    public async Task TryLockAsync_When_TheFlowGivesUpWaitingAfterItsAcquisitionWasDisposed_Then_TheKeyShouldPassToTheRequestThatWaitsForIt()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        using var holderOfTwo = this.Hold(this.two);
        var outer = await this.testee.LockAsync([this.one]);
        var request = this.testee.For([this.one, this.two]).TryLockAsync(cancellationTokenSource.Token).AsTask();
        var next = this.Ask(() => this.testee.LockAsync([this.one]).AsTask());

        // The request holds the first key while it waits, so the key only passes on when the request gives up.
        outer.Dispose();
        var wasNextWaiting = !next.IsCompleted;
        await cancellationTokenSource.CancelAsync();
        bool wasAcquired;
        using (var lockResult = await request.WaitAsync(Patience))
        {
            wasAcquired = lockResult.Check();
        }

        using (await next.WaitAsync(Patience))
        {
            using (new AssertionScope())
            {
                wasNextWaiting.Should().BeTrue();
                wasAcquired.Should().BeFalse();
            }
        }
    }

    [Test]
    public async Task LockAsync_When_AnotherFlowWaitsForAKeyTheFlowHolds_Then_TheFlowShouldAcquireItAgainWithoutWaiting()
    {
        Task<IDisposable> other;
        bool wasOtherWaiting;
        bool wasAcquiredAgain;
        using (await this.testee.LockAsync([this.one]))
        {
            other = this.Ask(() => this.testee.LockAsync([this.one]).AsTask());
            wasOtherWaiting = !other.IsCompleted;
            using var lockResult = await this.testee.For([this.one]).TryLockAsync(TimeSpan.Zero);
            wasAcquiredAgain = lockResult.Check();
        }

        (await other.WaitAsync(Patience)).Dispose();

        using (new AssertionScope())
        {
            wasOtherWaiting.Should().BeTrue();
            wasAcquiredAgain.Should().BeTrue();
        }
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    [Arguments(4)]
    [Arguments(5)]
    public async Task LockAsync_When_TheFlowWaitedForTheKeys_Then_TheyShouldBeAcquiredAgainWithoutWaiting(int way)
    {
        var holder = this.Hold(this.one);
        var lockTask = AcquireAsync(this.testee.For([this.one, this.two]), way, CancellationToken.None);
        var wasWaiting = !lockTask.IsCompleted;

        holder.Dispose();
        using (await lockTask.WaitAsync(Patience))
        {
            using var lockResult = this.testee.For([this.two, this.one]).TryLock(TimeSpan.Zero);

            using (new AssertionScope())
            {
                wasWaiting.Should().BeTrue();
                lockResult.Check().Should().BeTrue();
                this.IsFree(this.one).Should().BeFalse();
            }
        }

        this.IsFree(this.one, this.two).Should().BeTrue();
    }

    [Test]
    public async Task Lock_When_TheThreadWaitedForTheKeys_Then_TheyShouldBeAcquiredAgainWithoutWaiting()
    {
        var wasAcquiredAgain = false;
        var holder = this.Hold(this.one);
        var thread = StartThread(() =>
        {
            using var lockResult = this.testee.For([this.one, this.two]).TryLock(Patience);
            if (lockResult.Check())
            {
                using var again = this.testee.For([this.two, this.one]).TryLock(TimeSpan.Zero);
                wasAcquiredAgain = again.Check();
            }
        });
        var hasWaited = WaitUntilBlocked(thread);

        holder.Dispose();
        var hasEnded = await RunBlocking(() => thread.Join(Patience));

        using (new AssertionScope())
        {
            hasWaited.Should().BeTrue();
            hasEnded.Should().BeTrue();
            wasAcquiredAgain.Should().BeTrue();
        }
    }

    [Test]
    public async Task LockAsync_When_KeysWereAcquiredOneAfterTheOther_Then_AllShouldBeAcquiredAgainWithoutWaiting()
    {
        using (await this.testee.LockAsync([this.one]))
        using (await this.testee.LockAsync([this.two]))
        {
            await Task.Yield();
            using var lockResult = this.testee.For([this.one, this.two]).TryLock(TimeSpan.Zero);

            lockResult.Check().Should().BeTrue();
        }
    }

    [Test]
    public async Task Dispose_When_KeysAreReleasedInTheOrderTheyWereAcquired_Then_FlowShouldOnlyHoldTheSecondKey()
    {
        var first = await this.testee.LockAsync([this.one]);
        using var second = await this.testee.LockAsync([this.two]);

        first.Dispose();
        var isFirstFree = this.IsFree(this.one);
        var isSecondFree = this.IsFree(this.two);
        using var lockResult = this.testee.For([this.two]).TryLock(TimeSpan.Zero);

        using (new AssertionScope())
        {
            isFirstFree.Should().BeTrue();
            isSecondFree.Should().BeFalse();
            lockResult.Check().Should().BeTrue();
        }
    }

    [Test]
    public async Task TryLock_When_AnotherKeyWasAcquiredRepeatedlyWhileHoldingOne_Then_TheFirstShouldStillBeAcquiredAgain()
    {
        const int Rounds = 100;
        using (await this.testee.LockAsync([this.one]))
        {
            for (var round = 0; round < Rounds; round++)
            {
                using (await this.testee.LockAsync([this.two]))
                {
                    await Task.Yield();
                }
            }

            using var lockResult = this.testee.For([this.one]).TryLock(TimeSpan.Zero);

            lockResult.Check().Should().BeTrue();
        }
    }

    [Test]
    public async Task LockAsync_When_AKeyOfAnotherLockIsAcquiredWhileHoldingOne_Then_BothShouldBeAcquiredAgainWithoutWaiting()
    {
        var otherLock = new MultiLock();
        using (await this.testee.LockAsync([this.one]))
        using (await otherLock.LockAsync([this.two]))
        {
            await Task.Yield();
            using var lockResult = this.testee.For([this.one]).TryLock(TimeSpan.Zero);
            using var otherLockResult = otherLock.For([this.two]).TryLock(TimeSpan.Zero);

            using (new AssertionScope())
            {
                lockResult.Check().Should().BeTrue();
                otherLockResult.Check().Should().BeTrue();
            }
        }
    }

    [Test]
    public async Task TryLock_When_TheFlowHoldsTheKeyInAnotherLock_Then_ResultShouldBeFalse()
    {
        var otherLock = new MultiLock();
        using var holderInOtherLock = this.Ask(() => otherLock.Lock([this.one]));
        using (await this.testee.LockAsync([this.one]))
        {
            using var lockResult = otherLock.For([this.one]).TryLock(TimeSpan.Zero);

            lockResult.Check().Should().BeFalse();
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
        var holder = this.Hold(this.one);
        var waiter = AcquireOutsideCallAsync();

        isInsideCall = true;
        holder.Dispose();
        isInsideCall = false;
        var acquiredOutsideDispose = await waiter.WaitAsync(Patience);

        acquiredOutsideDispose.Should().BeTrue();

        async Task<bool> AcquireOutsideCallAsync()
        {
            using var acquired = await AcquireAsync(this.testee.For([this.one]), way, CancellationToken.None);
            return acquired != null && !isInsideCall;
        }
    }

    [Test]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(4)]
    [Arguments(5)]
    public async Task Cancel_When_AFlowWaits_Then_WaitingFlowShouldNotContinueInsideCancel(int way)
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        using var holder = this.Hold(this.one);
        var waiter = AcquireOrContinueInsideCallAsync();

        CancelWhileInsideCall(cancellationTokenSource);
        var acquiredOrContinuedInsideCancel = await waiter.WaitAsync(Patience);

        acquiredOrContinuedInsideCancel.Should().BeFalse();

        async Task<bool> AcquireOrContinueInsideCallAsync()
        {
            using var acquired = await AcquireAsync(this.testee.For([this.one]), way, cancellationTokenSource.Token);
            return acquired != null || isInsideCall;
        }
    }

    [Test]
    public async Task LockAsync_When_CancelledWhileWaiting_Then_OperationCanceledExceptionShouldBeThrown()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        using var holder = this.Hold(this.one);
        var lockTask = this.Ask(() => this.testee.LockAsync([this.one, this.two], cancellationTokenSource.Token).AsTask());
        var wasWaiting = !lockTask.IsCompleted;

        await cancellationTokenSource.CancelAsync();
        Func<Task> act = () => lockTask.WaitAsync(Patience);

        (await act.Should().ThrowAsync<OperationCanceledException>()).Which.CancellationToken.Should().Be(cancellationTokenSource.Token);
        using (new AssertionScope())
        {
            wasWaiting.Should().BeTrue();
            lockTask.IsCanceled.Should().BeTrue();
            this.IsFree(this.two).Should().BeTrue();
        }
    }

    [Test]
    public async Task TryLockAsync_When_CancelledWhileWaiting_Then_ResultShouldBeFalse()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        using var holder = this.Hold(this.one);
        var lockTask = this.Ask(() => this.testee.For([this.one, this.two]).TryLockAsync(cancellationTokenSource.Token).AsTask());
        var wasWaiting = !lockTask.IsCompleted;

        await cancellationTokenSource.CancelAsync();
        using var lockResult = await lockTask.WaitAsync(Patience);

        using (new AssertionScope())
        {
            wasWaiting.Should().BeTrue();
            lockResult.Check().Should().BeFalse();
            this.IsFree(this.two).Should().BeTrue();
        }
    }

    [Test]
    public async Task LockAsync_When_AlreadyCancelled_Then_OperationCanceledExceptionShouldBeThrownAndKeysShouldBeFree()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        await cancellationTokenSource.CancelAsync();

        var lockTask = this.Ask(() => this.testee.LockAsync([this.one], cancellationTokenSource.Token).AsTask());
        Func<Task> act = () => lockTask.WaitAsync(Patience);

        await act.Should().ThrowAsync<OperationCanceledException>();
        using (new AssertionScope())
        {
            lockTask.IsCanceled.Should().BeTrue();
            this.IsFree(this.one).Should().BeTrue();
        }
    }

    [Test]
    public async Task TryLockAsync_When_AlreadyCancelled_Then_ResultShouldBeFalseAndKeysShouldBeFree()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        await cancellationTokenSource.CancelAsync();

        using var lockResult = await this.Ask(() => this.testee.For([this.one]).TryLockAsync(cancellationTokenSource.Token).AsTask());

        using (new AssertionScope())
        {
            lockResult.Check().Should().BeFalse();
            this.IsFree(this.one).Should().BeTrue();
        }
    }

    [Test]
    public async Task LockAsync_When_CancelledAfterTheSetWasAcquired_Then_KeysShouldStayHeld()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        bool wasFreeWhileHeld;
        using (await this.testee.LockAsync([this.one], cancellationTokenSource.Token))
        {
            await cancellationTokenSource.CancelAsync();
            wasFreeWhileHeld = this.IsFree(this.one);
        }

        using (new AssertionScope())
        {
            wasFreeWhileHeld.Should().BeFalse();
            this.IsFree(this.one).Should().BeTrue();
        }
    }

    [Test]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(4)]
    [Arguments(5)]
    public async Task LockAsync_When_CancelledAfterTheWaitEnded_Then_KeysShouldStayHeld(int way)
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        var holder = this.Hold(this.one);
        var lockTask = TryAcquireAsync(this.testee.For([this.one]), way, cancellationTokenSource.Token);

        holder.Dispose();
        var acquired = await lockTask.WaitAsync(Patience);
        await cancellationTokenSource.CancelAsync();
        var wasFreeWhileHeld = this.IsFree(this.one);
        acquired?.Dispose();

        using (new AssertionScope())
        {
            acquired.Should().NotBeNull();
            wasFreeWhileHeld.Should().BeFalse();
            this.IsFree(this.one).Should().BeTrue();
        }
    }

    [Test]
    public async Task TryLockAsync_When_TimeoutElapsesWhileWaiting_Then_ResultShouldBeFalse()
    {
        using var holder = this.Hold(this.one);

        using var lockResult = await this.Ask(() => this.testee.For([this.one, this.two]).TryLockAsync(ShortTimeout).AsTask()).WaitAsync(Patience);

        using (new AssertionScope())
        {
            lockResult.Check().Should().BeFalse();
            this.IsFree(this.two).Should().BeTrue();
        }
    }

    [Test]
    public async Task LockAsync_When_TimeoutElapsesWhileWaiting_Then_LockNotAcquiredExceptionShouldBeThrown()
    {
        using var holder = this.Hold(this.one);

        Func<Task> act = () => this.Ask(() => this.testee.For([this.one]).LockAsync(ShortTimeout).AsTask()).WaitAsync(Patience);

        await act.Should().ThrowAsync<LockNotAcquiredException>();
    }

    [Test]
    public async Task TryLockAsync_When_TimeoutIsZeroAndKeysAreFree_Then_ResultShouldBeTrue()
    {
        using var lockResult = await this.testee.For([this.one, this.two]).TryLockAsync(TimeSpan.Zero);

        lockResult.Check().Should().BeTrue();
    }

    [Test]
    public async Task LockAsync_When_TimeoutIsZeroAndAKeyIsHeld_Then_LockNotAcquiredExceptionShouldBeThrown()
    {
        using var holder = this.Hold(this.one);

        var lockTask = this.Ask(() => this.testee.For([this.one]).LockAsync(TimeSpan.Zero).AsTask());
        Func<Task> act = () => lockTask.WaitAsync(Patience);

        using (new AssertionScope())
        {
            lockTask.IsCompleted.Should().BeTrue();
            await act.Should().ThrowAsync<LockNotAcquiredException>();
        }
    }

    [Test]
    public async Task LockAsync_When_CancelledWhileWaitingWithATimeout_Then_OperationCanceledExceptionShouldBeThrown()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        using var holder = this.Hold(this.one);
        var lockTask = this.Ask(() => this.testee.For([this.one]).LockAsync(Patience, cancellationTokenSource.Token).AsTask());

        await cancellationTokenSource.CancelAsync();
        Func<Task> act = () => lockTask.WaitAsync(Patience);

        (await act.Should().ThrowAsync<OperationCanceledException>()).Which.CancellationToken.Should().Be(cancellationTokenSource.Token);
        lockTask.IsCanceled.Should().BeTrue();
    }

    [Test]
    public async Task LockAsync_When_TimeoutElapsesWhileWaitingWithAToken_Then_LockNotAcquiredExceptionShouldBeThrown()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        using var holder = this.Hold(this.one);

        Func<Task> act = () => this.Ask(() => this.testee.For([this.one]).LockAsync(ShortTimeout, cancellationTokenSource.Token).AsTask()).WaitAsync(Patience);

        await act.Should().ThrowAsync<LockNotAcquiredException>();
    }

    [Test]
    [Arguments(-2L)]
    [Arguments(int.MaxValue + 1L)]
    public void TryLockAsync_When_TimeoutIsOutOfRange_Then_ArgumentOutOfRangeExceptionShouldBeThrown(long milliseconds)
    {
        Action act = () => this.testee.For([this.one]).TryLockAsync(TimeSpan.FromMilliseconds(milliseconds));

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task TryLockAsync_When_CancellationTimesOutWhileWaiting_Then_ResultShouldBeFalse()
    {
        using var holder = this.Hold(this.one);

        using var lockResult = await this.Ask(() => this.testee.For([this.one, this.two]).TryLockAsync(new Cancellation(ShortTimeout)).AsTask()).WaitAsync(Patience);

        using (new AssertionScope())
        {
            lockResult.Check().Should().BeFalse();
            this.IsFree(this.two).Should().BeTrue();
        }
    }

    [Test]
    public async Task LockAsync_When_CancellationTimesOutWhileWaiting_Then_LockNotAcquiredExceptionShouldBeThrown()
    {
        using var holder = this.Hold(this.one);

        Func<Task> act = () => this.Ask(() => this.testee.For([this.one]).LockAsync(new Cancellation(ShortTimeout)).AsTask()).WaitAsync(Patience);

        await act.Should().ThrowAsync<LockNotAcquiredException>();
    }

    [Test]
    public async Task LockAsync_When_CancellationTokenIsCancelledWhileWaiting_Then_OperationCanceledExceptionShouldBeThrown()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        using var holder = this.Hold(this.one);
        var lockTask = this.Ask(() => this.testee.For([this.one]).LockAsync(new Cancellation(Patience, cancellationTokenSource.Token)).AsTask());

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
        using var holder = this.Hold(this.one);
        using var earlierEnabler = isEnabledBeforeTheRequest ? cancellation.EnableCancellation() : null;
        var lockTask = this.Ask(() => this.testee.For([this.one]).LockAsync(cancellation).AsTask());
        using var enabler = cancellation.EnableCancellation();

        await enabler.CancelAsync();
        Func<Task> act = () => lockTask.WaitAsync(Patience);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Test]
    public async Task LockAsync_When_CancellationDoesNotEndTheWait_Then_SetShouldBeAcquiredWhenTheKeyIsReleased()
    {
        var holder = this.Hold(this.one);
        var lockTask = this.Ask(() => this.testee.For([this.one, this.two]).LockAsync(new Cancellation(Patience)).AsTask());
        var wasWaiting = !lockTask.IsCompleted;

        holder.Dispose();
        using var acquired = await lockTask.WaitAsync(Patience);

        using (new AssertionScope())
        {
            wasWaiting.Should().BeTrue();
            this.IsFree(this.one).Should().BeFalse();
            this.IsFree(this.two).Should().BeFalse();
        }
    }

    [Test]
    public async Task LockAsync_When_ATimeoutIsPassedWithTheKeys_Then_LockNotAcquiredExceptionShouldBeThrownWhenItElapses()
    {
        using var holder = this.Hold(this.one);

        Func<Task> act = () => this.Ask(() => this.testee.LockAsync([this.one, this.two], ShortTimeout).AsTask()).WaitAsync(Patience);

        await act.Should().ThrowAsync<LockNotAcquiredException>();
        this.IsFree(this.two).Should().BeTrue();
    }

    [Test]
    public async Task TryLock_When_CancellationTimesOutWhileWaiting_Then_ResultShouldBeFalse()
    {
        using var holder = this.Hold(this.one);

        using var lockResult = await RunBlocking(() => this.testee.For([this.one, this.two]).TryLock(new Cancellation(ShortTimeout)));

        using (new AssertionScope())
        {
            lockResult.Check().Should().BeFalse();
            this.IsFree(this.two).Should().BeTrue();
        }
    }

    [Test]
    public async Task Lock_When_CancellationTimesOutWhileWaiting_Then_LockNotAcquiredExceptionShouldBeThrown()
    {
        using var holder = this.Hold(this.one);

        Func<Task> act = () => RunBlocking(() => this.testee.For([this.one]).Lock(new Cancellation(ShortTimeout)));

        await act.Should().ThrowAsync<LockNotAcquiredException>();
    }

    [Test]
    public async Task Lock_When_CancellationTokenIsCancelledWhileWaiting_Then_OperationCanceledExceptionShouldBeThrown()
    {
        using var cancellationTokenSource = new CancellationTokenSource(ShortTimeout);
        using var holder = this.Hold(this.one);

        Func<Task> act = () => RunBlocking(() => this.testee.For([this.one]).Lock(new Cancellation(Patience, cancellationTokenSource.Token)));

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void Lock_When_CancellationIsCancelledByAnotherEnabler_Then_OperationCanceledExceptionShouldBeThrown(bool isEnabledBeforeTheRequest)
    {
        var cancellation = new Cancellation(Patience);
        var wasCancelled = false;
        using var holder = this.Hold(this.one);
        using var earlierEnabler = isEnabledBeforeTheRequest ? cancellation.EnableCancellation() : null;
        var thread = StartThread(() =>
        {
            try
            {
                this.testee.For([this.one]).Lock(cancellation).Dispose();
            }
            catch (OperationCanceledException)
            {
                wasCancelled = true;
            }
            catch (LockNotAcquiredException)
            {
            }
        });
        var hasWaited = WaitUntilBlocked(thread);
        using var enabler = cancellation.EnableCancellation();

        enabler.Cancel();
        var hasEnded = thread.Join(Patience);

        using (new AssertionScope())
        {
            hasWaited.Should().BeTrue();
            hasEnded.Should().BeTrue();
            wasCancelled.Should().BeTrue();
        }
    }

    [Test]
    [Arguments("TryLockAsync(keys)")]
    [Arguments("TryLockAsync(keys, token)")]
    [Arguments("TryLockAsync(keys, timeout)")]
    [Arguments("TryLockAsync(keys, timeout, token)")]
    [Arguments("TryLockAsync(keys, cancellation)")]
    [Arguments("LockAsync(keys)")]
    [Arguments("LockAsync(keys, token)")]
    [Arguments("LockAsync(keys, timeout)")]
    [Arguments("LockAsync(keys, timeout, token)")]
    [Arguments("LockAsync(keys, cancellation)")]
    [Arguments("TryLock(keys)")]
    [Arguments("TryLock(keys, token)")]
    [Arguments("TryLock(keys, timeout)")]
    [Arguments("TryLock(keys, timeout, token)")]
    [Arguments("TryLock(keys, cancellation)")]
    [Arguments("Lock(keys)")]
    [Arguments("Lock(keys, token)")]
    [Arguments("Lock(keys, timeout)")]
    [Arguments("Lock(keys, timeout, token)")]
    [Arguments("Lock(keys, cancellation)")]
    public async Task AcquireByKeys_When_KeysAreFree_Then_TheyShouldBeHeldUntilDisposed(string method)
    {
        using var cancellationTokenSource = new CancellationTokenSource();

        var acquired = await this.AcquireByKeysAsync(method, Patience, cancellationTokenSource.Token, this.one, this.two).WaitAsync(Patience);
        var wasFreeWhileHeld = new[] { this.IsFree(this.one), this.IsFree(this.two) };
        var wasOtherKeyFree = this.IsFree(this.three);
        acquired?.Dispose();

        using (new AssertionScope())
        {
            acquired.Should().NotBeNull();
            wasFreeWhileHeld.Should().Equal(false, false);
            wasOtherKeyFree.Should().BeTrue();
            this.IsFree(this.one, this.two).Should().BeTrue();
        }
    }

    [Test]
    [Arguments("TryLockAsync(keys)")]
    [Arguments("TryLockAsync(keys, token)")]
    [Arguments("TryLockAsync(keys, timeout)")]
    [Arguments("TryLockAsync(keys, timeout, token)")]
    [Arguments("TryLockAsync(keys, cancellation)")]
    [Arguments("LockAsync(keys)")]
    [Arguments("LockAsync(keys, token)")]
    [Arguments("LockAsync(keys, timeout)")]
    [Arguments("LockAsync(keys, timeout, token)")]
    [Arguments("LockAsync(keys, cancellation)")]
    [Arguments("TryLock(keys)")]
    [Arguments("TryLock(keys, token)")]
    [Arguments("TryLock(keys, timeout)")]
    [Arguments("TryLock(keys, timeout, token)")]
    [Arguments("TryLock(keys, cancellation)")]
    [Arguments("Lock(keys)")]
    [Arguments("Lock(keys, token)")]
    [Arguments("Lock(keys, timeout)")]
    [Arguments("Lock(keys, timeout, token)")]
    [Arguments("Lock(keys, cancellation)")]
    public async Task AcquireByKeys_When_AKeyIsHeld_Then_SetShouldBeAcquiredWhenTheKeyIsReleased(string method)
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        var holder = this.Hold(this.one);
        var lockTask = this.AcquireByKeysAsync(method, Patience, cancellationTokenSource.Token, this.one, this.two);

        var wasWaiting = this.WaitUntilWaiting(lockTask);
        holder.Dispose();
        using var acquired = await lockTask.WaitAsync(Patience);

        using (new AssertionScope())
        {
            wasWaiting.Should().BeTrue();
            acquired.Should().NotBeNull();
            this.IsFree(this.one).Should().BeFalse();
            this.IsFree(this.two).Should().BeFalse();
        }
    }

    [Test]
    [Arguments("TryLockAsync(keys, timeout)")]
    [Arguments("TryLockAsync(keys, timeout, token)")]
    [Arguments("TryLockAsync(keys, cancellation)")]
    [Arguments("LockAsync(keys, timeout)")]
    [Arguments("LockAsync(keys, timeout, token)")]
    [Arguments("LockAsync(keys, cancellation)")]
    [Arguments("TryLock(keys, timeout)")]
    [Arguments("TryLock(keys, timeout, token)")]
    [Arguments("TryLock(keys, cancellation)")]
    [Arguments("Lock(keys, timeout)")]
    [Arguments("Lock(keys, timeout, token)")]
    [Arguments("Lock(keys, cancellation)")]
    public async Task AcquireByKeys_When_TheTimeoutElapsesWhileWaiting_Then_SetShouldNotBeAcquired(string method)
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        using var holder = this.Hold(this.one);

        Func<Task<IDisposable?>> act = () => this.AcquireByKeysAsync(method, ShortTimeout, cancellationTokenSource.Token, this.one, this.two).WaitAsync(Patience);

        if (IsTry(method))
        {
            (await act()).Should().BeNull();
        }
        else
        {
            await act.Should().ThrowAsync<LockNotAcquiredException>();
        }

        this.IsFree(this.two).Should().BeTrue();
    }

    [Test]
    [Arguments("TryLockAsync(keys, token)")]
    [Arguments("TryLockAsync(keys, timeout, token)")]
    [Arguments("TryLockAsync(keys, cancellation)")]
    [Arguments("LockAsync(keys, token)")]
    [Arguments("LockAsync(keys, timeout, token)")]
    [Arguments("LockAsync(keys, cancellation)")]
    [Arguments("TryLock(keys, token)")]
    [Arguments("TryLock(keys, timeout, token)")]
    [Arguments("TryLock(keys, cancellation)")]
    [Arguments("Lock(keys, token)")]
    [Arguments("Lock(keys, timeout, token)")]
    [Arguments("Lock(keys, cancellation)")]
    public async Task AcquireByKeys_When_CancelledWhileWaiting_Then_SetShouldNotBeAcquired(string method)
    {
        using var cancellationTokenSource = new CancellationTokenSource(ShortTimeout);
        using var holder = this.Hold(this.one);

        // Without a timeout, only the token can end the wait before the test gives up.
        Func<Task<IDisposable?>> act = () => this.AcquireByKeysAsync(method, Timeout.InfiniteTimeSpan, cancellationTokenSource.Token, this.one, this.two).WaitAsync(Patience);

        if (IsTry(method))
        {
            (await act()).Should().BeNull();
        }
        else
        {
            await act.Should().ThrowAsync<OperationCanceledException>();
        }

        this.IsFree(this.two).Should().BeTrue();
    }

    [Test]
    [Arguments("TryLockAsync(keys, cancellation)")]
    [Arguments("LockAsync(keys, cancellation)")]
    [Arguments("TryLock(keys, cancellation)")]
    [Arguments("Lock(keys, cancellation)")]
    public async Task AcquireByKeys_When_TheCancellationIsCancelledByAnotherEnablerWhileWaiting_Then_SetShouldNotBeAcquired(string method)
    {
        // The timeout is longer than the test waits, so only the enabler can end the wait in time.
        var cancellation = new Cancellation(Patience + Patience);
        using var holder = this.Hold(this.one);
        var lockTask = this.AcquireByKeysAsync(method, cancellation, this.one, this.two);
        var wasWaiting = this.WaitUntilWaiting(lockTask);
        using var enabler = cancellation.EnableCancellation();

        await enabler.CancelAsync();
        Func<Task<IDisposable?>> act = () => lockTask.WaitAsync(Patience);

        wasWaiting.Should().BeTrue();
        if (IsTry(method))
        {
            (await act()).Should().BeNull();
        }
        else
        {
            await act.Should().ThrowAsync<OperationCanceledException>();
        }

        this.IsFree(this.two).Should().BeTrue();
    }

    [Test]
    [Arguments("TryLockAsync(keys)")]
    [Arguments("TryLockAsync(keys, token)")]
    [Arguments("TryLockAsync(keys, timeout)")]
    [Arguments("TryLockAsync(keys, timeout, token)")]
    [Arguments("TryLockAsync(keys, cancellation)")]
    [Arguments("LockAsync(keys)")]
    [Arguments("LockAsync(keys, token)")]
    [Arguments("LockAsync(keys, timeout)")]
    [Arguments("LockAsync(keys, timeout, token)")]
    [Arguments("LockAsync(keys, cancellation)")]
    [Arguments("TryLock(keys)")]
    [Arguments("TryLock(keys, token)")]
    [Arguments("TryLock(keys, timeout)")]
    [Arguments("TryLock(keys, timeout, token)")]
    [Arguments("TryLock(keys, cancellation)")]
    [Arguments("Lock(keys)")]
    [Arguments("Lock(keys, token)")]
    [Arguments("Lock(keys, timeout)")]
    [Arguments("Lock(keys, timeout, token)")]
    [Arguments("Lock(keys, cancellation)")]
    public async Task AcquireByKeys_When_TheArrayOfKeysIsNull_Then_ArgumentExceptionShouldBeThrown(string method)
    {
        Func<Task> act = () => this.AcquireByKeysAsync(method, Patience, CancellationToken.None, null!);

        (await act.Should().ThrowExactlyAsync<ArgumentException>()).Which.ParamName.Should().Be("keys");
    }

    [Test]
    [Arguments("TryLockAsync(keys)")]
    [Arguments("TryLockAsync(keys, token)")]
    [Arguments("TryLockAsync(keys, timeout)")]
    [Arguments("TryLockAsync(keys, timeout, token)")]
    [Arguments("TryLockAsync(keys, cancellation)")]
    [Arguments("LockAsync(keys)")]
    [Arguments("LockAsync(keys, token)")]
    [Arguments("LockAsync(keys, timeout)")]
    [Arguments("LockAsync(keys, timeout, token)")]
    [Arguments("LockAsync(keys, cancellation)")]
    [Arguments("TryLock(keys)")]
    [Arguments("TryLock(keys, token)")]
    [Arguments("TryLock(keys, timeout)")]
    [Arguments("TryLock(keys, timeout, token)")]
    [Arguments("TryLock(keys, cancellation)")]
    [Arguments("Lock(keys)")]
    [Arguments("Lock(keys, token)")]
    [Arguments("Lock(keys, timeout)")]
    [Arguments("Lock(keys, timeout, token)")]
    [Arguments("Lock(keys, cancellation)")]
    public async Task AcquireByKeys_When_ThereAreNoKeys_Then_ArgumentExceptionShouldBeThrown(string method)
    {
        Func<Task> act = () => this.AcquireByKeysAsync(method, Patience, CancellationToken.None);

        (await act.Should().ThrowExactlyAsync<ArgumentException>()).Which.ParamName.Should().Be("keys");
    }

    [Test]
    public async Task TryLock_When_KeysAreOfTheTypeOfALimit_Then_TheyShouldBeLockedAsKeys()
    {
        var key = TimeSpan.FromSeconds(1);
        var otherKey = TimeSpan.FromSeconds(2);
        var byTimeSpan = new MultiLock<TimeSpan>();
        using var holder = this.Ask(() => byTimeSpan.Lock([key]));

        // The calls are bounded, so that a key taken for the limit makes the test fail instead of wait.
        using var withTheHeldKey = await RunBlocking(() => byTimeSpan.TryLock([key], TimeSpan.Zero));
        using var withTheOtherKey = await RunBlocking(() => byTimeSpan.TryLock([otherKey], key));

        using (new AssertionScope())
        {
            withTheHeldKey.Check().Should().BeFalse();
            withTheOtherKey.Check().Should().BeTrue();
        }
    }

    [Test]
    public void Lock_When_KeysAreOfDifferentTypes_Then_TheyShouldBeHeldAsOneSet()
    {
        var name = new Name("one");
        var holder = this.Ask(() => this.testee.Lock([this.one, name]));
        var wereFreeWhileHeld = new[] { this.IsFree(this.one), this.IsFree(name) };

        holder.Dispose();

        using (new AssertionScope())
        {
            wereFreeWhileHeld.Should().Equal(false, false);
            this.IsFree(this.one, name).Should().BeTrue();
        }
    }

    [Test]
    [Arguments("TryLockAsync(keys, timeout)")]
    [Arguments("TryLockAsync(keys, timeout, token)")]
    [Arguments("LockAsync(keys, timeout)")]
    [Arguments("LockAsync(keys, timeout, token)")]
    [Arguments("TryLock(keys, timeout)")]
    [Arguments("TryLock(keys, timeout, token)")]
    [Arguments("Lock(keys, timeout)")]
    [Arguments("Lock(keys, timeout, token)")]
    public async Task AcquireByKeys_When_TimeoutIsOutOfRange_Then_ArgumentOutOfRangeExceptionShouldBeThrown(string method)
    {
        Func<Task> act = () => this.AcquireByKeysAsync(method, TimeSpan.FromMilliseconds(-2), CancellationToken.None, this.one);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
        this.IsFree(this.one).Should().BeTrue();
    }

    [Test]
    public void Lock_When_KeysAreFree_Then_TheyShouldBeHeldUntilDisposed()
    {
        bool wereFreeWhileHeld;
        using (this.testee.Lock([this.one, this.two]))
        using (this.testee.For([this.three]).Lock(TimeSpan.Zero))
        {
            wereFreeWhileHeld = this.IsFree(this.one) || this.IsFree(this.two) || this.IsFree(this.three);
        }

        using (new AssertionScope())
        {
            wereFreeWhileHeld.Should().BeFalse();
            this.IsFree(this.one, this.two, this.three).Should().BeTrue();
        }
    }

    [Test]
    public async Task Lock_When_HeldByAnAsyncFlow_Then_ThreadShouldAcquireTheSetWhenItIsReleased()
    {
        var wasAcquired = false;
        var holder = await this.Ask(() => this.testee.LockAsync([this.one, this.two]).AsTask());
        var thread = StartThread(() =>
        {
            using var lockResult = this.testee.For([this.two, this.three]).TryLock(Patience);
            wasAcquired = lockResult.Check();
        });
        var hasWaited = WaitUntilBlocked(thread);

        holder.Dispose();
        var hasEnded = thread.Join(Patience);

        using (new AssertionScope())
        {
            hasWaited.Should().BeTrue();
            hasEnded.Should().BeTrue();
            wasAcquired.Should().BeTrue();
        }
    }

    [Test]
    public async Task LockAsync_When_HeldThroughABlockingCall_Then_FlowShouldAcquireTheSetWhenItIsReleased()
    {
        var holder = this.Hold(this.one, this.two);
        var lockTask = this.Ask(() => this.testee.LockAsync([this.two, this.three]).AsTask());
        var wasWaiting = !lockTask.IsCompleted;

        holder.Dispose();
        using (await lockTask.WaitAsync(Patience))
        {
            wasWaiting.Should().BeTrue();
        }
    }

    [Test]
    public async Task TryLock_When_TimeoutElapsesWhileWaiting_Then_ResultShouldBeFalse()
    {
        using var holder = this.Hold(this.one);

        using var lockResult = await RunBlocking(() => this.testee.For([this.one, this.two]).TryLock(ShortTimeout));

        using (new AssertionScope())
        {
            lockResult.Check().Should().BeFalse();
            this.IsFree(this.two).Should().BeTrue();
        }
    }

    [Test]
    public async Task TryLock_When_CancelledWhileWaiting_Then_ResultShouldBeFalse()
    {
        using var cancellationTokenSource = new CancellationTokenSource(ShortTimeout);
        using var holder = this.Hold(this.one);

        using var lockResult = await RunBlocking(() => this.testee.For([this.one]).TryLock(cancellationTokenSource.Token));

        lockResult.Check().Should().BeFalse();
    }

    [Test]
    public async Task Lock_When_TimeoutElapsesWhileWaiting_Then_LockNotAcquiredExceptionShouldBeThrown()
    {
        using var holder = this.Hold(this.one);

        Func<Task> act = () => RunBlocking(() => this.testee.For([this.one]).Lock(ShortTimeout));

        await act.Should().ThrowAsync<LockNotAcquiredException>();
    }

    [Test]
    public async Task Lock_When_CancelledWhileWaiting_Then_OperationCanceledExceptionShouldBeThrown()
    {
        using var cancellationTokenSource = new CancellationTokenSource(ShortTimeout);
        using var holder = this.Hold(this.one);

        Func<Task> act = () => RunBlocking(() => this.testee.For([this.one]).Lock(cancellationTokenSource.Token));

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Test]
    public async Task TryLockAsync_When_CheckIsNotCalled_Then_LockNotConfirmedExceptionShouldBeThrown()
    {
        Func<Task> act = async () =>
        {
            using (await this.testee.For([this.one]).TryLockAsync())
            {
            }
        };

        await act.Should().ThrowAsync<LockNotConfirmedException>();
        this.IsFree(this.one).Should().BeTrue();
    }

    [Test]
    public void MultiLock_Then_ItShouldNotBeDisposable()
    {
        typeof(MultiLock).GetInterfaces().Should().BeEmpty();
    }

    [Test]
    public void For_When_AKeyOccursAgain_Then_ItShouldCountOnce()
    {
        var lockSet = this.testee.For([this.one, this.two, this.one]);

        using var lockResult = lockSet.TryLock(TimeSpan.Zero);

        using (new AssertionScope())
        {
            lockSet.Count.Should().Be(2);
            lockResult.Check().Should().BeTrue();
        }
    }

    [Test]
    public void For_When_ManyKeysOccurAgain_Then_EachShouldCountOnce()
    {
        const int Keys = 40;
        var keys = Enumerable.Range(0, Keys).Select(_ => new object()).ToArray();

        var lockSet = this.testee.For(keys.Concat(keys).ToArray());

        using var lockResult = lockSet.TryLock(TimeSpan.Zero);
        using (new AssertionScope())
        {
            lockSet.Count.Should().Be(Keys);
            lockResult.Check().Should().BeTrue();
            this.IsFree(keys[Keys - 1]).Should().BeFalse();
        }
    }

    [Test]
    public void For_When_TheArrayChangesAfterwards_Then_SetShouldNotChange()
    {
        var keys = new[] { this.one, this.two };
        var lockSet = this.testee.For(keys);

        keys[1] = this.three;
        using (lockSet.Lock())
        {
            using (new AssertionScope())
            {
                this.IsFree(this.two).Should().BeFalse();
                this.IsFree(this.three).Should().BeTrue();
            }
        }
    }

    [Test]
    public async Task For_When_ThereAreNoKeys_Then_SetShouldBeAcquiredWhateverIsHeld()
    {
        using (this.Hold(this.one, this.two, this.three))
        using (await this.testee.For([]).LockAsync())
        using (var lockResult = this.testee.For([]).TryLock(TimeSpan.Zero))
        {
            lockResult.Check().Should().BeTrue();
        }
    }

    [Test]
    public void For_When_TheArrayOfKeysIsNull_Then_SetShouldHaveNoKeys()
    {
        var lockSet = this.testee.For((object[])null!);

        lockSet.Count.Should().Be(0);
    }

    [Test]
    public void For_When_AKeyIsNull_Then_ArgumentExceptionShouldBeThrown()
    {
        Action act = () => this.testee.For([this.one, null!]);

        act.Should().Throw<ArgumentException>();
    }

    [Test]
    public void For_When_AKeyIsAValueType_Then_ArgumentExceptionShouldBeThrown()
    {
        Action act = () => this.testee.For([this.one, 42]);

        act.Should().Throw<ArgumentException>();
    }

    [Test]
    public void For_When_AKeyIsAString_Then_ArgumentExceptionShouldBeThrown()
    {
        Action act = () => this.testee.For(["one"]);

        act.Should().Throw<ArgumentException>();
    }

    [Test]
    public void TryLock_When_ObjectsAreEqualWithoutBeingTheSame_Then_BothShouldBeHeldAtOnce()
    {
        var first = new Name("one");
        var second = new Name("one");

        using (this.Hold(first))
        using (var lockResult = this.Ask(() => this.testee.For([second]).TryLock(TimeSpan.Zero)))
        {
            using (new AssertionScope())
            {
                lockResult.Check().Should().BeTrue();
                this.IsFree(first).Should().BeFalse();
            }
        }
    }

    [Test]
    public void Dispose_When_TheObjectChangedWhileItWasHeld_Then_ItShouldBeReleasedAllTheSame()
    {
        var counter = new Counter();
        bool wasFreeWhileHeld;
        using (this.testee.Lock([counter]))
        {
            counter.Value++;
            wasFreeWhileHeld = this.IsFree(counter);
        }

        using (new AssertionScope())
        {
            wasFreeWhileHeld.Should().BeFalse();
            this.IsFree(counter).Should().BeTrue();
        }
    }

    [Test]
    public void TryLock_When_KeysAreEqualValues_Then_ResultShouldBeFalse()
    {
        var byValue = new MultiLock<int>();

        using (this.Ask(() => byValue.Lock([1, 2])))
        using (var sharing = this.Ask(() => byValue.For([2, 3]).TryLock(TimeSpan.Zero)))
        using (var other = this.Ask(() => byValue.For([3, 4]).TryLock(TimeSpan.Zero)))
        {
            using (new AssertionScope())
            {
                sharing.Check().Should().BeFalse();
                other.Check().Should().BeTrue();
            }
        }
    }

    [Test]
    public void TryLock_When_KeysAreEqualToTheComparer_Then_ResultShouldBeFalse()
    {
        var byName = new MultiLock<string>(StringComparer.OrdinalIgnoreCase);

        using (this.Ask(() => byName.Lock(["one"])))
        using (var sharing = this.Ask(() => byName.For(["two", "ONE"]).TryLock(TimeSpan.Zero)))
        using (var other = this.Ask(() => byName.For(["two"]).TryLock(TimeSpan.Zero)))
        {
            using (new AssertionScope())
            {
                sharing.Check().Should().BeFalse();
                other.Check().Should().BeTrue();
            }
        }
    }

    [Test]
    public void Lock_When_TheFlowHoldsAnEqualValue_Then_ItShouldBeAcquiredAgain()
    {
        var byName = new MultiLock<string>(StringComparer.OrdinalIgnoreCase);

        using (byName.Lock(["one", "two"]))
        using (var lockResult = byName.For(["ONE", "three"]).TryLock(TimeSpan.Zero))
        {
            lockResult.Check().Should().BeTrue();
        }
    }

    [Test]
    public async Task Dispose_When_KeyIsReleased_Then_NothingShouldKeepItOrItsAcquisitionAlive()
    {
        var keyAndAcquisition = await PassOnAndReleaseAsync(this.testee, CancellationToken.None);

        (await AreCollectedAsync(keyAndAcquisition)).Should().BeTrue();
    }

    [Test]
    public async Task Dispose_When_KeyWasPassedOnToARequestWithALimit_Then_NeitherTheTimeoutNorTheTokenShouldKeepItOrItsAcquisitionAlive()
    {
        using var cancellationTokenSource = new CancellationTokenSource();

        var keyAndAcquisition = await PassOnAndReleaseAsync(this.testee, cancellationTokenSource.Token);

        (await AreCollectedAsync(keyAndAcquisition)).Should().BeTrue();
    }

    [Test]
    public async Task TryLockAsync_When_TimeoutElapsedWhileWaiting_Then_NothingShouldKeepTheKeysOrTheWaitAlive()
    {
        var keysAndWait = await this.WaitInVainAsync(false);

        (await AreCollectedAsync(keysAndWait)).Should().BeTrue();
    }

    [Test]
    public async Task TryLockAsync_When_CancelledWhileWaitingWithATimeout_Then_TheTimeoutShouldNotKeepTheKeysOrTheWaitAlive()
    {
        var keysAndWait = await this.WaitInVainAsync(true);

        (await AreCollectedAsync(keysAndWait)).Should().BeTrue();
    }

    [Test]
    public async Task Dispose_When_TheFlowReleasedTheKey_Then_FlowShouldNoLongerReferToIt()
    {
        // The acquisition is made by the flow of the test, which carries what it acquired until it asks again.
        var key = AcquireAndRelease(this.testee);

        (await AreCollectedAsync(key)).Should().BeTrue();
    }

    [Test]
    public async Task Dispose_When_OneOfTheKeysIsStillHeldByALaterAcquisition_Then_FlowShouldNoLongerReferToTheOtherKeys()
    {
        // The flow of the test carries the first acquisition for as long as one of its keys is held.
        using var second = AcquireTwiceAndReleaseTheFirst(this.testee, this.one, out var key);

        (await AreCollectedAsync(key)).Should().BeTrue();
    }

    [Test]
    public async Task TryLockAsync_When_TheFlowGaveUpWaiting_Then_FlowShouldNoLongerReferToTheKeys()
    {
        using var holder = this.Hold(this.one);

        // The request is made by the flow of the test, which carries it until it asks again.
        Task<MultiLockResult>? request = this.AskInVain(out var keys);
        using (var lockResult = await request.WaitAsync(Patience))
        {
            lockResult.Check();
        }

        request = null;

        (await AreCollectedAsync(keys)).Should().BeTrue();
    }

    [Test]
    public async Task Lock_When_KeysAreAcquiredHandOverHand_Then_FlowShouldNotKeepTheAcquisitionsThatWereReleased()
    {
        const int Steps = 20;
        var released = new WeakReference[Steps];
        var current = this.testee.Lock([new object()]);
        for (var step = 0; step < Steps; step++)
        {
            // The flow always holds a key, so it never asks while it holds nothing.
            var next = this.testee.Lock([new object()]);
            released[step] = ReleaseAndForget(current);
            current = next;
        }

        using (current)
        {
            (await AreCollectedAsync(released.Take(Steps - 2).ToArray())).Should().BeTrue();
        }
    }

    [Test]
    public async Task LockAsync_When_CancelledJustAsTheWaitBegins_Then_KeysShouldBeFreeAfterwards()
    {
        const int Rounds = 200;
        var haveAllEndedWithoutTheSet = true;
        for (var round = 0; round < Rounds && haveAllEndedWithoutTheSet; round++)
        {
            haveAllEndedWithoutTheSet = await this.CancelWhileWaitBeginsAsync(round);
        }

        using (new AssertionScope())
        {
            haveAllEndedWithoutTheSet.Should().BeTrue();
            this.IsFree(this.one, this.two).Should().BeTrue();
        }
    }

    [Test]
    public async Task LockAsync_When_KeyIsReleasedJustAsTheWaitBegins_Then_SetShouldBeAcquired()
    {
        const int Rounds = 200;
        var haveAllAcquiredTheSet = true;
        for (var round = 0; round < Rounds && haveAllAcquiredTheSet; round++)
        {
            haveAllAcquiredTheSet = await this.ReleaseWhileWaitBeginsAsync(round);
        }

        using (new AssertionScope())
        {
            haveAllAcquiredTheSet.Should().BeTrue();
            this.IsFree(this.one, this.two).Should().BeTrue();
        }
    }

    [Test]
    public async Task LockAsync_When_KeyIsReleasedJustAsTheRequestIsCancelled_Then_TheRequestBehindItShouldAcquireTheKey()
    {
        const int Rounds = 1024;
        var haveAllEnded = true;
        for (var round = 0; round < Rounds && haveAllEnded; round++)
        {
            haveAllEnded = await this.ReleaseWhileCancellingAsync(round);
        }

        using (new AssertionScope())
        {
            haveAllEnded.Should().BeTrue();
            this.IsFree(this.one, this.two).Should().BeTrue();
        }
    }

    [Test]
    public void TryLock_When_KeyIsReleasedJustAsTheWaitOfTheThreadIsCancelled_Then_KeyShouldBeFreeAfterwards()
    {
        const int Rounds = 512;
        var isFreeAfterEachRound = true;
        for (var round = 0; round < Rounds && isFreeAfterEachRound; round++)
        {
            isFreeAfterEachRound = this.ReleaseWhileThreadIsCancelled(round);
        }

        isFreeAfterEachRound.Should().BeTrue();
    }

    [Test]
    public async Task LockAsync_When_OtherFlowsKeepAcquiringSingleKeys_Then_ARequestForAllKeysShouldBeAcquired()
    {
        const int Keys = 4;
        const int FlowsPerKey = 2;
        var keys = Enumerable.Range(0, Keys).Select(_ => new object()).ToArray();
        var isDone = 0;
        var flows = keys.SelectMany(key => Enumerable.Range(0, FlowsPerKey).Select(_ => Task.Run(async () =>
        {
            var lockSet = this.testee.For([key]);
            while (Volatile.Read(ref isDone) == 0)
            {
                using (await lockSet.LockAsync(Patience).ConfigureAwait(false))
                {
                    await Task.Yield();
                }
            }
        }))).ToArray();
        await Task.Delay(ShortTimeout);

        try
        {
            using (await this.Ask(() => this.testee.LockAsync(keys).AsTask()).WaitAsync(Patience))
            {
            }
        }
        finally
        {
            Volatile.Write(ref isDone, 1);
        }

        await Task.WhenAll(flows).WaitAsync(Patience);
        this.IsFree(keys).Should().BeTrue();
    }

    [Test]
    public async Task LockAsync_When_ManyFlowsAndThreadsCompeteForSetsThatShareKeys_Then_AKeyShouldBeHeldByOneFlowAtATime()
    {
        const int Flows = 12;
        const int Threads = 4;
        const int Rounds = 250;
        const int Keys = 6;
        var keys = Enumerable.Range(0, Keys).Select(_ => new object()).ToArray();
        var holders = new int[Keys];
        var counters = new int[Keys];
        var expected = new int[Keys];
        var violations = 0;
        var failures = 0;
        using var cancellationTokenSource = new CancellationTokenSource();

        var flows = Enumerable.Range(0, Flows).Select(flow => Task.Run(async () =>
        {
            var random = new Random(flow);
            for (var round = 0; round < Rounds && Volatile.Read(ref failures) == 0; round++)
            {
                var selected = SelectKeys(random);
                var lockSet = this.testee.For(selected.Select(key => keys[key]).ToArray());

                // Only the requests with the short timeouts give up, which the other requests have to cope with. Any other request that gives up ends the test.
                var isPatient = round % 6 is not (3 or 5);
                using var lockResult = (round % 6) switch
                {
                    0 => await lockSet.TryLockAsync().ConfigureAwait(false),
                    1 => await lockSet.TryLockAsync(Patience, cancellationTokenSource.Token).ConfigureAwait(false),
                    2 => await lockSet.TryLockAsync(cancellationTokenSource.Token).ConfigureAwait(false),
                    3 => await lockSet.TryLockAsync(TimeSpan.FromMilliseconds(1)).ConfigureAwait(false),
                    4 => await lockSet.TryLockAsync(new Cancellation(Patience, cancellationTokenSource.Token)).ConfigureAwait(false),
                    _ => await lockSet.TryLockAsync(new Cancellation(TimeSpan.FromMilliseconds(1))).ConfigureAwait(false),
                };
                if (!lockResult.Check())
                {
                    if (isPatient)
                    {
                        Interlocked.Increment(ref failures);
                    }

                    continue;
                }

                Enter(selected);
                if (round % 3 == 0)
                {
                    await Task.Yield();
                }

                // The flow holds the keys, so it acquires them again without waiting, alone or along with a key it does not hold yet.
                using (var again = await lockSet.TryLockAsync(TimeSpan.Zero).ConfigureAwait(false))
                {
                    if (!again.Check())
                    {
                        Interlocked.Increment(ref violations);
                    }
                }

                var other = (selected[0] + 1) % Keys;
                if (!selected.Contains(other))
                {
                    using var more = this.testee.For([keys[selected[0]], keys[other]]).TryLock(TimeSpan.Zero);
                    if (more.Check())
                    {
                        Enter([other]);
                        Exit([other]);
                    }
                }

                Exit(selected);
            }
        })).ToArray();
        var threads = Enumerable.Range(0, Threads).Select(thread => StartThread(() =>
        {
            var random = new Random(Flows + thread);
            for (var round = 0; round < Rounds && Volatile.Read(ref failures) == 0; round++)
            {
                var selected = SelectKeys(random);
                var lockSet = this.testee.For(selected.Select(key => keys[key]).ToArray());
                var isPatient = round % 4 != 3;
                using var lockResult = (round % 4) switch
                {
                    0 => lockSet.TryLock(Patience),
                    1 => lockSet.TryLock(Patience, cancellationTokenSource.Token),
                    2 => lockSet.TryLock(new Cancellation(Patience, cancellationTokenSource.Token)),
                    _ => lockSet.TryLock(TimeSpan.FromMilliseconds(1)),
                };
                if (!lockResult.Check())
                {
                    if (isPatient)
                    {
                        Interlocked.Increment(ref failures);
                    }

                    continue;
                }

                Enter(selected);
                if (round % 3 == 0)
                {
                    Thread.Yield();
                }

                using (var again = lockSet.TryLock(TimeSpan.Zero))
                {
                    if (!again.Check())
                    {
                        Interlocked.Increment(ref violations);
                    }
                }

                Exit(selected);
            }
        })).ToArray();

        await Task.WhenAll(flows).WaitAsync(Patience);
        var haveThreadsEnded = threads.All(x => x.Join(Patience));

        using (new AssertionScope())
        {
            haveThreadsEnded.Should().BeTrue();
            failures.Should().Be(0);
            violations.Should().Be(0);
            counters.Should().Equal(expected);
            this.IsFree(keys).Should().BeTrue();
        }

        // Selects the keys of a set, at least one.
        int[] SelectKeys(Random random)
        {
            var selection = random.Next(1, 1 << Keys);
            return Enumerable.Range(0, Keys).Where(key => (selection & (1 << key)) != 0).ToArray();
        }

        // Counts without synchronization, which loses counts when a key is held by more than one flow at a time.
        void Enter(int[] selected)
        {
            foreach (var key in selected)
            {
                if (Interlocked.Increment(ref holders[key]) != 1)
                {
                    Interlocked.Increment(ref violations);
                }

                counters[key]++;
                Interlocked.Increment(ref expected[key]);
            }
        }

        void Exit(int[] selected)
        {
            foreach (var key in selected)
            {
                Interlocked.Decrement(ref holders[key]);
            }
        }
    }

    [Test]
    public async Task TryLock_When_FlowsTryWhileTheKeyIsPassedOn_Then_NoOtherFlowShouldHoldItAtTheSameTime()
    {
        const int Rounds = 300;
        const int ThreadsOfTheHolder = 2;
        var lockSet = this.testee.For([this.one]);
        var holdersOfTheFlow = 0;
        var otherHolders = 0;
        var violations = 0;
        var isDone = 0;

        // Two flows wait for the key in turn, so that it is passed on all the time, and a thread keeps trying to acquire it without waiting.
        var waitingFlows = Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            var acquisitions = 0;
            while (Volatile.Read(ref isDone) == 0)
            {
                using var lockResult = await lockSet.TryLockAsync(Patience).ConfigureAwait(false);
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
                using var lockResult = lockSet.TryLock(TimeSpan.Zero);
                if (lockResult.Check())
                {
                    EnterAsOther();
                    Interlocked.Decrement(ref otherHolders);
                }
            }
        });

        // The threads belong to the flow that holds the key for as long as it is held: whether they acquire it again is decided while the last hold is released.
        for (var round = 0; round < Rounds && violations == 0; round++)
        {
            var isRoundDone = 0;
            var started = 0;
            TestThread[] threads;
            using (var lockResult = await lockSet.TryLockAsync(Patience))
            {
                if (!lockResult.Check())
                {
                    Interlocked.Increment(ref violations);
                    break;
                }

                threads = Enumerable.Range(0, ThreadsOfTheHolder).Select(_ => StartThread(() =>
                {
                    Interlocked.Increment(ref started);
                    while (Volatile.Read(ref isRoundDone) == 0)
                    {
                        using var lockResult = lockSet.TryLock(TimeSpan.Zero);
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
                YieldUntil(() => Volatile.Read(ref started) == ThreadsOfTheHolder);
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
            this.IsFree(this.one).Should().BeTrue();
        }

        void EnterAsOther()
        {
            if (Interlocked.Increment(ref otherHolders) != 1 || Volatile.Read(ref holdersOfTheFlow) != 0)
            {
                Interlocked.Increment(ref violations);
            }
        }
    }

    // Makes a call that blocks its thread on another thread, so that a call that never returns fails the test instead of hanging the test run.
    private static Task<TResult> RunBlocking<TResult>(Func<TResult> function)
    {
        return Task.Run(function).WaitAsync(Patience);
    }

    // Tells whether the method that AcquireByKeysAsync calls gives a result instead of throwing when the set is not acquired.
    private static bool IsTry(string method)
    {
        return method.StartsWith("Try", StringComparison.Ordinal);
    }

    // Waits until the thread blocks, which it does when it waits for a set.
    private static bool WaitUntilBlocked(TestThread thread)
    {
        return YieldUntil(() => thread.IsBlocked);
    }

    // Waits for something that another thread does. The thread yields instead of sleeping, so that a round of a test that starts a thread takes a fraction of a millisecond.
    private static bool YieldUntil(Func<bool> condition)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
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

    // Starts a thread, which belongs to the flow that starts it.
    private static TestThread StartThread(Action action)
    {
        return new TestThread(action);
    }

    // Continues the method that awaits it on a new thread, so that what follows never runs on the thread that ran what came before.
    private static NewThreadAwaitable ContinueOnNewThread()
    {
        return default;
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

    // Acquires a key and releases it after a request of another flow has asked for it, which gets the key. Returns a weak reference to the key.
    // The request waits with a timeout and the token when the token can be cancelled, and without a limit otherwise.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference HoldAndPassOn(MultiLock multiLock, CancellationToken cancellationToken, out Task<IDisposable> next)
    {
        Task<IDisposable>? waiting = null;
        var key = new object();
        var otherFlow = ExecutionContext.Capture()!;
        var hold = multiLock.Lock([key]);
        ExecutionContext.Run(
            otherFlow,
            _ => waiting = cancellationToken.CanBeCanceled ? multiLock.For([key]).LockAsync(Patience, cancellationToken).AsTask() : multiLock.LockAsync([key]).AsTask(),
            null);
        hold.Dispose();
        next = waiting!;
        return new WeakReference(key);
    }

    // Lets a key pass from one acquisition to a request that waited for it, which releases it. Returns weak references to the key, to what the request acquired and to its wait.
    private static async Task<WeakReference[]> PassOnAndReleaseAsync(MultiLock multiLock, CancellationToken cancellationToken)
    {
        var key = HoldAndPassOn(multiLock, cancellationToken, out var next);
        var acquired = await next.WaitAsync(Patience).ConfigureAwait(false);
        acquired.Dispose();
        return [key, new WeakReference(acquired), new WeakReference(next)];
    }

    // Acquires a key and releases it as the flow that calls. Returns a weak reference to the key.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AcquireAndRelease(MultiLock multiLock)
    {
        var key = new object();
        multiLock.Lock([key]).Dispose();
        return new WeakReference(key);
    }

    // Acquires a key of its own along with the given key, acquires the given key again and releases the first acquisition, as the flow that calls.
    // Returns the second acquisition, and gives a weak reference to its own key.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IDisposable AcquireTwiceAndReleaseTheFirst(MultiLock multiLock, object key, out WeakReference ownKey)
    {
        var own = new object();
        var first = multiLock.Lock([own, key]);
        var second = multiLock.For([key]).Lock(Patience);
        first.Dispose();
        ownKey = new WeakReference(own);
        return second;
    }

    // Releases what was acquired and returns a weak reference to it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ReleaseAndForget(IDisposable hold)
    {
        hold.Dispose();
        return new WeakReference(hold);
    }

    // Asks for the set in one of the ways that do not block a thread, which differ in how a wait is carried out. The task gives null when the set was not acquired.
    // The request is made by the flow that calls, which the lock then recognizes as the holder: the method is not async for that reason.
    private static Task<IDisposable?> AcquireAsync(MultiLock.LockSet lockSet, int way, CancellationToken cancellationToken)
    {
        return way switch
        {
            0 => HoldAsync(lockSet.LockAsync().AsTask()),
            1 => HoldAsync(lockSet.LockAsync(Patience, cancellationToken).AsTask()),
            2 => HoldAsync(lockSet.LockAsync(new Cancellation(Patience, cancellationToken)).AsTask()),
            3 => ResultAsync(lockSet.TryLockAsync().AsTask()),
            4 => ResultAsync(lockSet.TryLockAsync(Patience, cancellationToken).AsTask()),
            _ => ResultAsync(lockSet.TryLockAsync(new Cancellation(Patience, cancellationToken)).AsTask()),
        };

        // The request has to be made by the caller, so its task is awaited by a method that did not start it.
#pragma warning disable VSTHRD003
        static async Task<IDisposable?> HoldAsync(Task<IDisposable> lockTask)
        {
            try
            {
                return await lockTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }

        static async Task<IDisposable?> ResultAsync(Task<MultiLockResult> lockTask)
        {
            var lockResult = await lockTask.ConfigureAwait(false);
            if (lockResult.Check())
            {
                return lockResult;
            }

            lockResult.Dispose();
            return null;
        }
#pragma warning restore VSTHRD003
    }

    // Asks for the set as a flow of its own: what it acquires is not recognized as held by the caller, as long as the caller holds nothing itself.
    private static async Task<IDisposable?> TryAcquireAsync(MultiLock.LockSet lockSet, int way, CancellationToken cancellationToken)
    {
        return await AcquireAsync(lockSet, way, cancellationToken).ConfigureAwait(false);
    }

    // Acquires the keys as another flow than the test, so that the test is not taken for their holder.
    private IDisposable Hold(params object[] keys)
    {
        return this.Ask(() => this.testee.For(keys).Lock(Patience));
    }

    // Makes a request as another flow than the test, which holds nothing.
    private TResult Ask<TResult>(Func<TResult> request)
    {
        var result = default(TResult);
        ExecutionContext.Run(this.otherFlow, _ => result = request(), null);
        return result!;
    }

    // Tells whether the keys are free for another flow than the test, by acquiring them without waiting and releasing them again.
    private bool IsFree(params object[] keys)
    {
        return this.Ask(() =>
        {
            using var lockResult = this.testee.For(keys).TryLock(TimeSpan.Zero);
            return lockResult.Check();
        });
    }

    private async Task<bool> TryLockWithoutWaitingAsync(params object[] keys)
    {
        using var lockResult = await this.testee.For(keys).TryLockAsync(TimeSpan.Zero).ConfigureAwait(false);
        return lockResult;
    }

    // Asks for the keys through one of the methods of the lock that take them, as the flow that calls. A method that blocks is called on a thread of the thread pool.
    // The timeout and the token go to the method when it takes them, as a Cancellation when it takes one. The task gives null when the method tells that the set was not acquired.
    private Task<IDisposable?> AcquireByKeysAsync(string method, TimeSpan timeout, CancellationToken cancellationToken, params object[] keys)
    {
        return method switch
        {
            "TryLockAsync(keys)" => ResultAsync(this.testee.TryLockAsync(keys)),
            "TryLockAsync(keys, token)" => ResultAsync(this.testee.TryLockAsync(keys, cancellationToken)),
            "TryLockAsync(keys, timeout)" => ResultAsync(this.testee.TryLockAsync(keys, timeout)),
            "TryLockAsync(keys, timeout, token)" => ResultAsync(this.testee.TryLockAsync(keys, timeout, cancellationToken)),
            "TryLockAsync(keys, cancellation)" => this.AcquireByKeysAsync(method, new Cancellation(timeout, cancellationToken), keys),
            "LockAsync(keys)" => HoldAsync(this.testee.LockAsync(keys)),
            "LockAsync(keys, token)" => HoldAsync(this.testee.LockAsync(keys, cancellationToken)),
            "LockAsync(keys, timeout)" => HoldAsync(this.testee.LockAsync(keys, timeout)),
            "LockAsync(keys, timeout, token)" => HoldAsync(this.testee.LockAsync(keys, timeout, cancellationToken)),
            "LockAsync(keys, cancellation)" => this.AcquireByKeysAsync(method, new Cancellation(timeout, cancellationToken), keys),
            "TryLock(keys)" => Task.Run(() => Result(this.testee.TryLock(keys))),
            "TryLock(keys, token)" => Task.Run(() => Result(this.testee.TryLock(keys, cancellationToken))),
            "TryLock(keys, timeout)" => Task.Run(() => Result(this.testee.TryLock(keys, timeout))),
            "TryLock(keys, timeout, token)" => Task.Run(() => Result(this.testee.TryLock(keys, timeout, cancellationToken))),
            "TryLock(keys, cancellation)" => this.AcquireByKeysAsync(method, new Cancellation(timeout, cancellationToken), keys),
            "Lock(keys)" => Task.Run<IDisposable?>(() => this.testee.Lock(keys)),
            "Lock(keys, token)" => Task.Run<IDisposable?>(() => this.testee.Lock(keys, cancellationToken)),
            "Lock(keys, timeout)" => Task.Run<IDisposable?>(() => this.testee.Lock(keys, timeout)),
            "Lock(keys, timeout, token)" => Task.Run<IDisposable?>(() => this.testee.Lock(keys, timeout, cancellationToken)),
            "Lock(keys, cancellation)" => this.AcquireByKeysAsync(method, new Cancellation(timeout, cancellationToken), keys),
            _ => throw new ArgumentOutOfRangeException(nameof(method), method, "The lock has no such method."),
        };

        static async Task<IDisposable?> HoldAsync(ValueTask<IDisposable> lockTask)
        {
            return await lockTask.ConfigureAwait(false);
        }

        static async Task<IDisposable?> ResultAsync(ValueTask<MultiLockResult> lockTask)
        {
            return Result(await lockTask.ConfigureAwait(false));
        }

        static IDisposable? Result(MultiLockResult lockResult)
        {
            if (lockResult.Check())
            {
                return lockResult;
            }

            lockResult.Dispose();
            return null;
        }
    }

    // Asks for the keys through one of the methods of the lock that take a Cancellation, as AcquireByKeysAsync does with a timeout and a token.
    private Task<IDisposable?> AcquireByKeysAsync(string method, Cancellation cancellation, params object[] keys)
    {
        return method switch
        {
            "TryLockAsync(keys, cancellation)" => ResultAsync(this.testee.TryLockAsync(keys, cancellation)),
            "LockAsync(keys, cancellation)" => HoldAsync(this.testee.LockAsync(keys, cancellation)),
            "TryLock(keys, cancellation)" => Task.Run(() => Result(this.testee.TryLock(keys, cancellation))),
            "Lock(keys, cancellation)" => Task.Run<IDisposable?>(() => this.testee.Lock(keys, cancellation)),
            _ => throw new ArgumentOutOfRangeException(nameof(method), method, "The lock has no such method that takes a Cancellation."),
        };

        static async Task<IDisposable?> HoldAsync(ValueTask<IDisposable> lockTask)
        {
            return await lockTask.ConfigureAwait(false);
        }

        static async Task<IDisposable?> ResultAsync(ValueTask<MultiLockResult> lockTask)
        {
            return Result(await lockTask.ConfigureAwait(false));
        }

        static IDisposable? Result(MultiLockResult lockResult)
        {
            if (lockResult.Check())
            {
                return lockResult;
            }

            lockResult.Dispose();
            return null;
        }
    }

    // Waits until the request waits for its set, which shows in another flow not getting the second key of the test while the first is held.
    // Returns false when the request ended instead, or did not wait before the test gave up.
    private bool WaitUntilWaiting(Task<IDisposable?> lockTask)
    {
        return YieldUntil(() => lockTask.IsCompleted || !this.IsFree(this.two)) && !lockTask.IsCompleted;
    }

    private async Task<int> LockRecursivelyAsync(int remaining)
    {
        using (await this.testee.LockAsync([this.one, this.two]).ConfigureAwait(false))
        {
            await Task.Yield();
            return remaining == 0 ? 0 : 1 + await this.LockRecursivelyAsync(remaining - 1).ConfigureAwait(false);
        }
    }

    // Waits for keys of its own and a key that is held until the wait ends: when the timeout elapses, or when cancellation is requested while the timeout has not elapsed.
    // Returns weak references to its own keys and to the wait.
    private async Task<WeakReference[]> WaitInVainAsync(bool isCancelled)
    {
        var first = new object();
        var second = new object();
        using var cancellationTokenSource = new CancellationTokenSource();
        using var holder = this.Hold(this.one);
        var lockSet = this.testee.For([first, this.one, second]);
        var lockTask = isCancelled ? lockSet.TryLockAsync(Patience, cancellationTokenSource.Token).AsTask() : lockSet.TryLockAsync(ShortTimeout).AsTask();
        if (isCancelled)
        {
            await cancellationTokenSource.CancelAsync().ConfigureAwait(false);
        }

        using (var lockResult = await lockTask.WaitAsync(Patience).ConfigureAwait(false))
        {
            lockResult.Check();
        }

        return [new WeakReference(first), new WeakReference(second), new WeakReference(lockTask)];
    }

    // Asks for keys of its own and a key that is held as the flow that calls, with a timeout that elapses. Gives weak references to its own keys.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private Task<MultiLockResult> AskInVain(out WeakReference[] keys)
    {
        var first = new object();
        var second = new object();
        keys = [new WeakReference(first), new WeakReference(second)];
        return this.testee.For([first, this.one, second]).TryLockAsync(ShortTimeout).AsTask();
    }

    // Asks for a set with a key that is held just as another thread requests cancellation, with a timeout that does not elapse. Returns whether the wait ended without the set.
    // The thread is ready and waits a different number of moments in each round, so that cancellation is requested at every point at which the wait begins.
    private async Task<bool> CancelWhileWaitBeginsAsync(int round)
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        var holder = this.Hold(this.two);
        var lockSet = this.testee.For([this.one, this.two]);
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
        YieldUntil(() => Volatile.Read(ref isReady) == 1);
        Volatile.Write(ref isAsking, 1);
        var acquired = await TryAcquireAsync(lockSet, WaysWithALimit[round % WaysWithALimit.Length], cancellationTokenSource.Token).WaitAsync(Patience).ConfigureAwait(false);
        acquired?.Dispose();
        var hasEnded = cancelling.Join(Patience);
        holder.Dispose();
        return hasEnded && acquired == null;
    }

    // Asks for a set with a key that is held just as another thread releases the key, with a timeout that does not elapse and a token that is not cancelled. Returns whether the set was acquired.
    // The thread is ready and waits a different number of moments in each round, so that the key is released at every point at which the wait begins.
    private async Task<bool> ReleaseWhileWaitBeginsAsync(int round)
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        var holder = this.Hold(this.two);
        var lockSet = this.testee.For([this.one, this.two]);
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
        YieldUntil(() => Volatile.Read(ref isReady) == 1);
        Volatile.Write(ref isAsking, 1);
        var acquired = await TryAcquireAsync(lockSet, WaysWithALimit[round % WaysWithALimit.Length], cancellationTokenSource.Token).WaitAsync(Patience).ConfigureAwait(false);
        acquired?.Dispose();
        return releasing.Join(Patience) && acquired != null;
    }

    // A request waits for a key that is held, with a timeout that does not elapse, and another request waits behind it.
    // The key is released by another thread just as cancellation is requested for the first request, a different number of moments apart in each round,
    // so that the key is granted at every point at which the request is withdrawn. Whatever becomes of the first request, the one behind it has to get the key.
    private async Task<bool> ReleaseWhileCancellingAsync(int round)
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        var holder = this.Hold(this.two);
        var first = TryAcquireAsync(this.testee.For([this.one, this.two]), WaysWithALimit[round % WaysWithALimit.Length], cancellationTokenSource.Token);
        var behind = this.Ask(() => this.testee.LockAsync([this.two]).AsTask());
        var isReady = 0;
        var isCancelling = 0;
        var releasing = StartThread(() =>
        {
            Volatile.Write(ref isReady, 1);
            while (Volatile.Read(ref isCancelling) == 0)
            {
            }

            Thread.SpinWait(round % 64);
            holder.Dispose();
        });
        YieldUntil(() => Volatile.Read(ref isReady) == 1);
        Volatile.Write(ref isCancelling, 1);
        Thread.SpinWait(round / 64 * 8);
        CancelWhileInsideCall(cancellationTokenSource);
        (await first.WaitAsync(Patience).ConfigureAwait(false))?.Dispose();
        (await behind.WaitAsync(Patience).ConfigureAwait(false)).Dispose();
        return releasing.Join(Patience);
    }

    // A thread waits for a key that is held until cancellation is requested, and the key is released a different number of moments later in each round,
    // so that the key is granted at every point at which the thread gives up. The thread releases the key when it got it after all, so the key has to be free in the end.
    private bool ReleaseWhileThreadIsCancelled(int round)
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        var holder = this.Hold(this.one);
        var thread = StartThread(() =>
        {
            using var lockResult = round % 2 == 0
                ? this.testee.For([this.one]).TryLock(cancellationTokenSource.Token)
                : this.testee.For([this.one]).TryLock(new Cancellation(Patience, cancellationTokenSource.Token));
            lockResult.Check();
        });
        var hasWaited = WaitUntilBlocked(thread);
        cancellationTokenSource.Cancel();
        Thread.SpinWait((round % 128) * 32);
        holder.Dispose();
        return hasWaited && thread.Join(Patience) && this.IsFree(this.one);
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

    // A thread that a test starts. An exception in it would end the test process, so the thread keeps it and counts as one that did not end.
    private sealed class TestThread
    {
        private readonly Thread thread;
        private Exception? failure;

        public TestThread(Action action)
        {
            this.thread = new Thread(() =>
            {
                try
                {
                    action();
                }
                catch (Exception exception)
                {
                    Volatile.Write(ref this.failure, exception);
                }
            })
            {
                IsBackground = true,
            };
            this.thread.Start();
        }

        public bool IsBlocked => this.thread.ThreadState.HasFlag(ThreadState.WaitSleepJoin);

        // Waits for the thread to end, and returns whether it ended without an exception.
        public bool Join(TimeSpan timeout)
        {
            return this.thread.Join(timeout) && Volatile.Read(ref this.failure) == null;
        }
    }

    private sealed record Name(string Value);

    // An object whose equality changes with its value, as the equality of something that is protected by a lock can.
    private sealed class Counter
    {
        public int Value { get; set; }

        public override bool Equals(object? obj)
        {
            return obj is Counter counter && counter.Value == this.Value;
        }

        public override int GetHashCode()
        {
            return this.Value;
        }
    }
}
