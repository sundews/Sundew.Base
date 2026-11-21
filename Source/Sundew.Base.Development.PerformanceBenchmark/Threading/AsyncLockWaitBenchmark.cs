// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AsyncLockWaitBenchmark.cs" company="Sundews">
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
/// Compares waiting for the <see cref="AsyncLock"/> with waiting for a <see cref="SemaphoreSlim"/> of one.
/// </summary>
/// <remarks>
/// A flow holds the lock or the semaphore while a number of flows ask for it, and then releases it: each flow waits, acquires and releases in turn.
/// The numbers are per flow. They include the task and the continuation of the flow itself, which are the same for both.
/// </remarks>
[Config(typeof(AsyncLockBenchmarkConfig))]
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class AsyncLockWaitBenchmark
{
    private const int Flows = 1000;
    private const string Wait = "Wait";
    private const string WaitWithToken = "Wait, token";
    private const string WaitWithTimeout = "Wait, timeout and token";

    private readonly AsyncLock asyncLock = new();
    private readonly SemaphoreSlim semaphore = new(1, 1);
    private readonly CancellationTokenSource cancellationTokenSource = new();
    private readonly TimeSpan timeout = TimeSpan.FromSeconds(30);
    private readonly Task[] flows = new Task[Flows];

    /// <summary>
    /// Lets the flows wait for the semaphore.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(Wait)]
    [Benchmark(Baseline = true, OperationsPerInvoke = Flows)]
    public Task SemaphoreSlimWaitAsync()
    {
        return this.WaitForSemaphoreAsync(async () =>
        {
            await this.semaphore.WaitAsync().ConfigureAwait(false);
            this.semaphore.Release();
        });
    }

    /// <summary>
    /// Lets the flows wait for the lock.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(Wait)]
    [Benchmark(OperationsPerInvoke = Flows)]
    public Task AsyncLockLockAsync()
    {
        return this.WaitForLockAsync(async () => (await this.asyncLock.LockAsync().ConfigureAwait(false)).Dispose());
    }

    /// <summary>
    /// Lets the flows wait for the semaphore with a cancellation token.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(WaitWithToken)]
    [Benchmark(Baseline = true, OperationsPerInvoke = Flows)]
    public Task SemaphoreSlimWaitAsyncWithToken()
    {
        return this.WaitForSemaphoreAsync(async () =>
        {
            await this.semaphore.WaitAsync(this.cancellationTokenSource.Token).ConfigureAwait(false);
            this.semaphore.Release();
        });
    }

    /// <summary>
    /// Lets the flows wait for the lock with a cancellation token.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(WaitWithToken)]
    [Benchmark(OperationsPerInvoke = Flows)]
    public Task AsyncLockLockAsyncWithToken()
    {
        return this.WaitForLockAsync(async () => (await this.asyncLock.LockAsync(this.cancellationTokenSource.Token).ConfigureAwait(false)).Dispose());
    }

    /// <summary>
    /// Lets the flows wait for the semaphore with a timeout and a cancellation token.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(WaitWithTimeout)]
    [Benchmark(Baseline = true, OperationsPerInvoke = Flows)]
    public Task SemaphoreSlimWaitAsyncWithTimeout()
    {
        return this.WaitForSemaphoreAsync(async () =>
        {
            if (await this.semaphore.WaitAsync(this.timeout, this.cancellationTokenSource.Token).ConfigureAwait(false))
            {
                this.semaphore.Release();
            }
        });
    }

    /// <summary>
    /// Lets the flows try to acquire the lock with a timeout and a cancellation token.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(WaitWithTimeout)]
    [Benchmark(OperationsPerInvoke = Flows)]
    public Task AsyncLockTryLockAsyncWithTimeout()
    {
        return this.WaitForLockAsync(async () =>
        {
            using var lockResult = await this.asyncLock.TryLockAsync(this.timeout, this.cancellationTokenSource.Token).ConfigureAwait(false);
            lockResult.Check();
        });
    }

    private Task WaitForSemaphoreAsync(Func<Task> acquireAndRelease)
    {
        this.semaphore.Wait();
        for (var index = 0; index < Flows; index++)
        {
            this.flows[index] = acquireAndRelease();
        }

        this.semaphore.Release();
        return Task.WhenAll(this.flows);
    }

    private async Task WaitForLockAsync(Func<Task> acquireAndRelease)
    {
        // The lock is acquired in a method of its own, so that this flow and the flows it starts are not taken for its holder.
        var held = await this.HoldAsync().ConfigureAwait(false);
        for (var index = 0; index < Flows; index++)
        {
            this.flows[index] = acquireAndRelease();
        }

        held.Dispose();
        await Task.WhenAll(this.flows).ConfigureAwait(false);
    }

    private async Task<IDisposable> HoldAsync()
    {
        return await this.asyncLock.LockAsync().ConfigureAwait(false);
    }
}
