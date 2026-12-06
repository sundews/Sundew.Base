// --------------------------------------------------------------------------------------------------------------------
// <copyright file="MultiLockBenchmark.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.PerformanceBenchmark.Threading;

using System;
using System.Threading;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using Sundew.Base.Threading;

/// <summary>
/// Compares acquiring and releasing a set of keys of a <see cref="MultiLock"/> with the <see cref="AsyncLock"/> and a <see cref="SemaphoreSlim"/> of one, while nothing else holds them.
/// </summary>
/// <remarks>
/// The semaphore and the lock guard one thing, so they are what a single lock around everything costs.
/// The multi-lock passes its gate twice per acquisition and adds and removes each key of the set, which is why the benchmark runs with sets of one, two and four keys.
/// A set that is kept is compared with a call that passes the keys, which copies them, and objects that are told apart by reference are compared with values.
/// Both locks recognize the flow that holds them, which takes an object for the holder and a change of the execution context for every acquisition: the numbers are for an execution context without other values.
/// Acquiring again what the flow holds takes neither, and has no counterpart for the semaphore, where it would wait for itself.
/// </remarks>
[Config(typeof(AsyncLockBenchmarkConfig))]
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class MultiLockBenchmark
{
    private const string Blocking = "Blocking";
    private const string Async = "Async";
    private const string WithoutWaiting = "Try, no wait";
    private const string AsyncWithTimeout = "Async, timeout and token";
    private const string HeldByTheFlow = "Held by the flow";

    private readonly object one = new();
    private readonly object two = new();
    private readonly AsyncLock asyncLock = new();
    private readonly SemaphoreSlim semaphore = new(1, 1);
    private readonly MultiLock multiLock = new();
    private readonly MultiLock.LockSet oneKey;
    private readonly MultiLock.LockSet twoKeys;
    private readonly MultiLock.LockSet fourKeys;
    private readonly MultiLock<int>.LockSet twoValues;
    private readonly CancellationTokenSource cancellationTokenSource = new();
    private readonly TimeSpan timeout = TimeSpan.FromSeconds(30);
    private IDisposable? heldLock;
    private IDisposable? heldKeys;

    /// <summary>
    /// Initializes a new instance of the <see cref="MultiLockBenchmark"/> class.
    /// </summary>
    public MultiLockBenchmark()
    {
        this.oneKey = this.multiLock.For([this.one]);
        this.twoKeys = this.multiLock.For([this.one, this.two]);
        this.fourKeys = this.multiLock.For([this.one, this.two, new object(), new object()]);
        this.twoValues = new MultiLock<int>().For([1, 2]);
    }

    /// <summary>
    /// Acquires the lock and the set of two keys for the flow that runs the benchmark.
    /// </summary>
    [GlobalSetup(Targets = [nameof(AsyncLockLockWhileHeld), nameof(AsyncLockLockAsyncWhileHeld), nameof(MultiLockLockWhileHeldTwoKeys), nameof(MultiLockLockAsyncWhileHeldTwoKeys), nameof(MultiLockLockAsyncWhileHeldOneOfTwoKeys)])]
    public void SetupHeld()
    {
        this.heldLock = this.asyncLock.Lock();
        this.heldKeys = this.twoKeys.Lock();
    }

    /// <summary>
    /// Releases the lock and the keys.
    /// </summary>
    [GlobalCleanup(Targets = [nameof(AsyncLockLockWhileHeld), nameof(AsyncLockLockAsyncWhileHeld), nameof(MultiLockLockWhileHeldTwoKeys), nameof(MultiLockLockAsyncWhileHeldTwoKeys), nameof(MultiLockLockAsyncWhileHeldOneOfTwoKeys)])]
    public void CleanupHeld()
    {
        this.heldKeys?.Dispose();
        this.heldLock?.Dispose();
    }

    /// <summary>
    /// Waits for the semaphore and releases it.
    /// </summary>
    [BenchmarkCategory(Blocking)]
    [Benchmark(Baseline = true)]
    public void SemaphoreSlimWait()
    {
        this.semaphore.Wait();
        this.semaphore.Release();
    }

    /// <summary>
    /// Acquires the lock and releases it.
    /// </summary>
    [BenchmarkCategory(Blocking)]
    [Benchmark]
    public void AsyncLockLock()
    {
        this.asyncLock.Lock().Dispose();
    }

    /// <summary>
    /// Acquires a set of one key and releases it.
    /// </summary>
    [BenchmarkCategory(Blocking)]
    [Benchmark]
    public void MultiLockLockOneKey()
    {
        this.oneKey.Lock().Dispose();
    }

    /// <summary>
    /// Acquires a set of two keys and releases it.
    /// </summary>
    [BenchmarkCategory(Blocking)]
    [Benchmark]
    public void MultiLockLockTwoKeys()
    {
        this.twoKeys.Lock().Dispose();
    }

    /// <summary>
    /// Acquires a set of four keys and releases it.
    /// </summary>
    [BenchmarkCategory(Blocking)]
    [Benchmark]
    public void MultiLockLockFourKeys()
    {
        this.fourKeys.Lock().Dispose();
    }

    /// <summary>
    /// Waits for the semaphore asynchronously and releases it.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(Async)]
    [Benchmark(Baseline = true)]
    public async Task SemaphoreSlimWaitAsync()
    {
        await this.semaphore.WaitAsync().ConfigureAwait(false);
        this.semaphore.Release();
    }

    /// <summary>
    /// Acquires the lock asynchronously and releases it.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(Async)]
    [Benchmark]
    public async Task AsyncLockLockAsync()
    {
        (await this.asyncLock.LockAsync().ConfigureAwait(false)).Dispose();
    }

    /// <summary>
    /// Acquires a set of one key asynchronously and releases it.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(Async)]
    [Benchmark]
    public async Task MultiLockLockAsyncOneKey()
    {
        (await this.oneKey.LockAsync().ConfigureAwait(false)).Dispose();
    }

    /// <summary>
    /// Acquires a set of two keys asynchronously and releases it.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(Async)]
    [Benchmark]
    public async Task MultiLockLockAsyncTwoKeys()
    {
        (await this.twoKeys.LockAsync().ConfigureAwait(false)).Dispose();
    }

    /// <summary>
    /// Acquires a set of four keys asynchronously and releases it.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(Async)]
    [Benchmark]
    public async Task MultiLockLockAsyncFourKeys()
    {
        (await this.fourKeys.LockAsync().ConfigureAwait(false)).Dispose();
    }

    /// <summary>
    /// Acquires two keys that are passed with the call asynchronously and releases them.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(Async)]
    [Benchmark]
    public async Task MultiLockLockAsyncTwoKeysPerCall()
    {
        (await this.multiLock.LockAsync([this.one, this.two]).ConfigureAwait(false)).Dispose();
    }

    /// <summary>
    /// Acquires a set of two values asynchronously and releases it.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(Async)]
    [Benchmark]
    public async Task MultiLockLockAsyncTwoValues()
    {
        (await this.twoValues.LockAsync().ConfigureAwait(false)).Dispose();
    }

    /// <summary>
    /// Takes the semaphore if it is free and releases it.
    /// </summary>
    [BenchmarkCategory(WithoutWaiting)]
    [Benchmark(Baseline = true)]
    public void SemaphoreSlimWaitWithoutWaiting()
    {
        if (this.semaphore.Wait(0))
        {
            this.semaphore.Release();
        }
    }

    /// <summary>
    /// Takes the lock if it is free and releases it.
    /// </summary>
    [BenchmarkCategory(WithoutWaiting)]
    [Benchmark]
    public void AsyncLockTryLockWithoutWaiting()
    {
        using var lockResult = this.asyncLock.TryLock(TimeSpan.Zero);
        lockResult.Check();
    }

    /// <summary>
    /// Takes a set of two keys if they are free and releases it.
    /// </summary>
    [BenchmarkCategory(WithoutWaiting)]
    [Benchmark]
    public void MultiLockTryLockWithoutWaitingTwoKeys()
    {
        using var lockResult = this.twoKeys.TryLock(TimeSpan.Zero);
        lockResult.Check();
    }

    /// <summary>
    /// Acquires the lock again while the flow holds it, and releases that acquisition.
    /// </summary>
    [BenchmarkCategory(HeldByTheFlow)]
    [Benchmark]
    public void AsyncLockLockWhileHeld()
    {
        this.asyncLock.Lock().Dispose();
    }

    /// <summary>
    /// Acquires the lock again asynchronously while the flow holds it, and releases that acquisition.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(HeldByTheFlow)]
    [Benchmark]
    public async Task AsyncLockLockAsyncWhileHeld()
    {
        (await this.asyncLock.LockAsync().ConfigureAwait(false)).Dispose();
    }

    /// <summary>
    /// Acquires the set of two keys again while the flow holds it, and releases that acquisition.
    /// </summary>
    [BenchmarkCategory(HeldByTheFlow)]
    [Benchmark]
    public void MultiLockLockWhileHeldTwoKeys()
    {
        this.twoKeys.Lock().Dispose();
    }

    /// <summary>
    /// Acquires the set of two keys again asynchronously while the flow holds it, and releases that acquisition.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(HeldByTheFlow)]
    [Benchmark]
    public async Task MultiLockLockAsyncWhileHeldTwoKeys()
    {
        (await this.twoKeys.LockAsync().ConfigureAwait(false)).Dispose();
    }

    /// <summary>
    /// Acquires one of the two keys again asynchronously while the flow holds both, and releases that acquisition.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(HeldByTheFlow)]
    [Benchmark]
    public async Task MultiLockLockAsyncWhileHeldOneOfTwoKeys()
    {
        (await this.oneKey.LockAsync().ConfigureAwait(false)).Dispose();
    }

    /// <summary>
    /// Waits for the semaphore asynchronously with a timeout and a cancellation token, and releases it.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(AsyncWithTimeout)]
    [Benchmark(Baseline = true)]
    public async Task SemaphoreSlimWaitAsyncWithTimeout()
    {
        if (await this.semaphore.WaitAsync(this.timeout, this.cancellationTokenSource.Token).ConfigureAwait(false))
        {
            this.semaphore.Release();
        }
    }

    /// <summary>
    /// Tries to acquire the lock asynchronously with a timeout and a cancellation token, and releases it.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(AsyncWithTimeout)]
    [Benchmark]
    public async Task AsyncLockTryLockAsyncWithTimeout()
    {
        using var lockResult = await this.asyncLock.TryLockAsync(this.timeout, this.cancellationTokenSource.Token).ConfigureAwait(false);
        lockResult.Check();
    }

    /// <summary>
    /// Tries to acquire a set of two keys asynchronously with a timeout and a cancellation token, and releases it.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(AsyncWithTimeout)]
    [Benchmark]
    public async Task MultiLockTryLockAsyncWithTimeoutTwoKeys()
    {
        using var lockResult = await this.twoKeys.TryLockAsync(this.timeout, this.cancellationTokenSource.Token).ConfigureAwait(false);
        lockResult.Check();
    }
}
