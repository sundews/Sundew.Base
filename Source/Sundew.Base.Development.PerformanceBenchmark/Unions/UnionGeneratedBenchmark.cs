// --------------------------------------------------------------------------------------------------------------------
// <copyright file="UnionGeneratedBenchmark.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.PerformanceBenchmark.Unions;

using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;

/// <summary>
/// Compares a struct union that is written by hand with one that is generated, on the pattern a union is used in:
/// a method returns one and the caller matches it. The producers are kept out of line, so the JIT cannot fold
/// the construction into the match.
/// </summary>
[MemoryDiagnoser]
public class UnionGeneratedBenchmark
{
    private int[] items = [];

    /// <summary>Gets or sets the case produced by the callee.</summary>
    [Params(UnionCase.None, UnionCase.One, UnionCase.Many)]
    public UnionCase Case { get; set; }

    /// <summary>Allocates the payload shared by every Many case, so it is not timed.</summary>
    [GlobalSetup]
    public void Setup()
    {
        this.items = [1, 2, 3, 4];
    }

    /// <summary>Produces and matches a hand-written struct union value.</summary>
    /// <returns>A value derived from the matched case.</returns>
    [Benchmark(Baseline = true)]
    public int HandWritten()
    {
        return this.ProduceHandWritten() switch
        {
            NoneCase => 0,
            OneCase one => one.Item,
            ManyCase many => many.Items.Length,
        };
    }

    /// <summary>Produces and matches a generated struct union value.</summary>
    /// <returns>A value derived from the matched case.</returns>
    [Benchmark]
    public int Generated()
    {
        return this.ProduceGenerated() switch
        {
            NoneCase => 0,
            OneCase one => one.Item,
            ManyCase many => many.Items.Length,
        };
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private StructCardinality ProduceHandWritten()
    {
        return this.Case switch
        {
            UnionCase.None => new StructCardinality(default(NoneCase)),
            UnionCase.One => new StructCardinality(new OneCase(1)),
            _ => new StructCardinality(new ManyCase(this.items)),
        };
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private GeneratedCardinality ProduceGenerated()
    {
        return this.Case switch
        {
            UnionCase.None => new GeneratedCardinality(default(NoneCase)),
            UnionCase.One => new GeneratedCardinality(new OneCase(1)),
            _ => new GeneratedCardinality(new ManyCase(this.items)),
        };
    }
}
