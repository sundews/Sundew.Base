// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AsyncLockBenchmarkConfig.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.PerformanceBenchmark.Threading;

using BenchmarkDotNet.Configs;

/// <summary>
/// The configuration of the benchmarks of the <see cref="Sundew.Base.Threading.AsyncLock"/>.
/// </summary>
/// <remarks>
/// The project references Sundew.DiscriminatedUnions for the union benchmarks, and a pre-release package of it is not optimized, which stops every benchmark of the project from running.
/// The lock does not use that package, so its benchmarks run without that check.
/// </remarks>
public sealed class AsyncLockBenchmarkConfig : ManualConfig
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AsyncLockBenchmarkConfig"/> class.
    /// </summary>
    public AsyncLockBenchmarkConfig()
    {
        this.WithOptions(ConfigOptions.DisableOptimizationsValidator);
    }
}
