// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AsyncLockBenchmark.cs" company="Sundews">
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
/// Compares acquiring and releasing the <see cref="AsyncLock"/> with a <see cref="SemaphoreSlim"/> of one, while nothing else holds them.
/// </summary>
/// <remarks>
/// The semaphore is the floor: it keeps a count and nothing else, so it cannot tell who holds it and its holder cannot acquire it again.
/// The lock recognizes the flow that holds it, which takes an object for the holder and a change of the execution context for every acquisition.
/// That change copies the values the execution context holds, which is why the benchmark runs with and without other <see cref="AsyncLocal{T}"/> values.
/// Acquiring the lock again while the flow holds it has no counterpart for the semaphore, where it would wait for itself.
/// </remarks>
[Config(typeof(AsyncLockBenchmarkConfig))]
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class AsyncLockBenchmark
{
    private const string Blocking = "Blocking";
    private const string Async = "Async";
    private const string AsyncWithToken = "Async, token";
    private const string AsyncWithTimeout = "Async, timeout and token";
    private const string HeldByTheFlow = "Held by the flow";

    private static readonly AsyncLocal<object?>[] OtherValues = [new(), new(), new()];

    private readonly AsyncLock asyncLock = new();
    private readonly SemaphoreSlim semaphore = new(1, 1);
    private readonly CancellationTokenSource cancellationTokenSource = new();
    private readonly TimeSpan timeout = TimeSpan.FromSeconds(30);
    private IDisposable? held;

    /// <summary>
    /// Gets or sets the number of other values in the execution context.
    /// </summary>
    [Params(0, 3)]
    public int OtherAsyncLocals { get; set; }

    /// <summary>
    /// Sets the other values in the execution context.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        for (var index = 0; index < this.OtherAsyncLocals; index++)
        {
            OtherValues[index].Value = this;
        }
    }

    /// <summary>
    /// Sets the other values in the execution context and acquires the lock for the flow that runs the benchmark.
    /// </summary>
    [GlobalSetup(Targets = [nameof(AsyncLockLockWhileHeld), nameof(AsyncLockLockAsyncWhileHeld)])]
    public void SetupHeld()
    {
        this.Setup();
        this.held = this.asyncLock.Lock();
    }

    /// <summary>
    /// Releases the lock.
    /// </summary>
    [GlobalCleanup(Targets = [nameof(AsyncLockLockWhileHeld), nameof(AsyncLockLockAsyncWhileHeld)])]
    public void CleanupHeld()
    {
        this.held?.Dispose();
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
    /// Waits for the semaphore asynchronously with a cancellation token and releases it.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(AsyncWithToken)]
    [Benchmark(Baseline = true)]
    public async Task SemaphoreSlimWaitAsyncWithToken()
    {
        await this.semaphore.WaitAsync(this.cancellationTokenSource.Token).ConfigureAwait(false);
        this.semaphore.Release();
    }

    /// <summary>
    /// Acquires the lock asynchronously with a cancellation token and releases it.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(AsyncWithToken)]
    [Benchmark]
    public async Task AsyncLockLockAsyncWithToken()
    {
        (await this.asyncLock.LockAsync(this.cancellationTokenSource.Token).ConfigureAwait(false)).Dispose();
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
}
