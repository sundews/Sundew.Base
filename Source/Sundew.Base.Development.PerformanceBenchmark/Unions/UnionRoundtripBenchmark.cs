// ----------------------------------------------------------------------------------------------------------------------
// <copyright file="UnionRoundtripBenchmark.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// ----------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.PerformanceBenchmark.Unions;

using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;

/// <summary>
/// Measures the pattern a union is actually used in: a method returns one and the caller matches it
/// immediately. This is the number that decides which design to pick, because it pays the
/// construction cost and the match cost together. The producers are kept out of line so the JIT
/// cannot fold the construction into the match and erase the difference.
/// </summary>
[MemoryDiagnoser]
public class UnionRoundtripBenchmark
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

    /// <summary>Produces and matches a Sundew.DiscriminatedUnions value.</summary>
    /// <returns>A value derived from the matched case.</returns>
    [Benchmark(Baseline = true)]
    public int Sdu()
    {
        return this.ProduceSdu() switch
        {
            SduCardinality.None => 0,
            SduCardinality.One one => one.Item,
            SduCardinality.Many many => many.Items.Length,
        };
    }

    /// <summary>Produces and matches a C# 15 keyword union value.</summary>
    /// <returns>A value derived from the matched case.</returns>
    [Benchmark]
    public int Keyword()
    {
        return this.ProduceKeyword() switch
        {
            NoneCase => 0,
            OneCase one => one.Item,
            ManyCase many => many.Items.Length,
        };
    }

    /// <summary>Produces and matches a hand-written struct union value.</summary>
    /// <returns>A value derived from the matched case.</returns>
    [Benchmark]
    public int Struct()
    {
        return this.ProduceStruct() switch
        {
            NoneCase => 0,
            OneCase one => one.Item,
            ManyCase many => many.Items.Length,
        };
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private SduCardinality ProduceSdu()
    {
        return this.Case switch
        {
            UnionCase.None => new SduCardinality.None(),
            UnionCase.One => new SduCardinality.One(1),
            _ => new SduCardinality.Many(this.items),
        };
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private KeywordCardinality ProduceKeyword()
    {
        return this.Case switch
        {
            UnionCase.None => default(NoneCase),
            UnionCase.One => new OneCase(1),
            _ => (KeywordCardinality)new ManyCase(this.items),
        };
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private StructCardinality ProduceStruct()
    {
        return this.Case switch
        {
            UnionCase.None => new StructCardinality(default(NoneCase)),
            UnionCase.One => new StructCardinality(new OneCase(1)),
            _ => new StructCardinality(new ManyCase(this.items)),
        };
    }
}
