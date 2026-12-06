// --------------------------------------------------------------------------------------------------------------------
// <copyright file="MultiLockWaitBenchmark.cs" company="Sundews">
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
/// Compares waiting for a key of a <see cref="MultiLock"/> with waiting for the <see cref="AsyncLock"/> and for a <see cref="SemaphoreSlim"/> of one.
/// </summary>
/// <remarks>
/// A flow holds the key, the lock or the semaphore while a number of flows ask for it, and then releases it: each flow waits, acquires and releases in turn.
/// The flows of the multi-lock ask for the key alone, or for the key and a key of their own, so that their sets differ and share one key.
/// The numbers are per flow. They include the task and the continuation of the flow itself, which are the same for all three.
/// </remarks>
[Config(typeof(AsyncLockBenchmarkConfig))]
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class MultiLockWaitBenchmark
{
    private const int Flows = 1000;
    private const string Wait = "Wait";
    private const string WaitWithTimeout = "Wait, timeout and token";

    private readonly AsyncLock asyncLock = new();
    private readonly SemaphoreSlim semaphore = new(1, 1);
    private readonly MultiLock multiLock = new();
    private readonly MultiLock.LockSet sharedKey;
    private readonly MultiLock.LockSet[] sharedKeyAndOwnKey = new MultiLock.LockSet[Flows];
    private readonly CancellationTokenSource cancellationTokenSource = new();
    private readonly TimeSpan timeout = TimeSpan.FromSeconds(30);
    private readonly Task[] flows = new Task[Flows];

    /// <summary>
    /// Initializes a new instance of the <see cref="MultiLockWaitBenchmark"/> class.
    /// </summary>
    public MultiLockWaitBenchmark()
    {
        var shared = new object();
        this.sharedKey = this.multiLock.For([shared]);
        for (var index = 0; index < Flows; index++)
        {
            this.sharedKeyAndOwnKey[index] = this.multiLock.For([shared, new object()]);
        }
    }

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
    /// Lets the flows wait for the same key.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(Wait)]
    [Benchmark(OperationsPerInvoke = Flows)]
    public Task MultiLockLockAsyncOneKey()
    {
        return this.WaitForKeyAsync(async _ => (await this.sharedKey.LockAsync().ConfigureAwait(false)).Dispose());
    }

    /// <summary>
    /// Lets the flows wait for the same key and a key of their own.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(Wait)]
    [Benchmark(OperationsPerInvoke = Flows)]
    public Task MultiLockLockAsyncTwoKeys()
    {
        return this.WaitForKeyAsync(async flow => (await this.sharedKeyAndOwnKey[flow].LockAsync().ConfigureAwait(false)).Dispose());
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

    /// <summary>
    /// Lets the flows try to acquire the same key and a key of their own with a timeout and a cancellation token.
    /// </summary>
    /// <returns>The completion.</returns>
    [BenchmarkCategory(WaitWithTimeout)]
    [Benchmark(OperationsPerInvoke = Flows)]
    public Task MultiLockTryLockAsyncWithTimeoutTwoKeys()
    {
        return this.WaitForKeyAsync(async flow =>
        {
            using var lockResult = await this.sharedKeyAndOwnKey[flow].TryLockAsync(this.timeout, this.cancellationTokenSource.Token).ConfigureAwait(false);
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

    private async Task WaitForKeyAsync(Func<int, Task> acquireAndRelease)
    {
        // The key is acquired in a method of its own, so that this flow and the flows it starts are not taken for its holder.
        var held = await this.HoldKeyAsync().ConfigureAwait(false);
        for (var index = 0; index < Flows; index++)
        {
            this.flows[index] = acquireAndRelease(index);
        }

        held.Dispose();
        await Task.WhenAll(this.flows).ConfigureAwait(false);
    }

    private async Task<IDisposable> HoldAsync()
    {
        return await this.asyncLock.LockAsync().ConfigureAwait(false);
    }

    private async Task<IDisposable> HoldKeyAsync()
    {
        return await this.sharedKey.LockAsync().ConfigureAwait(false);
    }
}
