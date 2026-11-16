// ----------------------------------------------------------------------------------------------------------------------
// <copyright file="UnionCreateBenchmark.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// ----------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.PerformanceBenchmark.Unions;

using BenchmarkDotNet.Attributes;

/// <summary>
/// Measures the cost of producing a union value. This is where the three designs diverge most:
/// the record hierarchy always allocates, the keyword union boxes its value-type cases, and the
/// struct union writes to the stack.
/// </summary>
[MemoryDiagnoser]
public class UnionCreateBenchmark
{
    private int[] items = [];

    /// <summary>Gets or sets the case to construct.</summary>
    [Params(UnionCase.None, UnionCase.One, UnionCase.Many)]
    public UnionCase Case { get; set; }

    /// <summary>Allocates the payload shared by every Many case, so it is not timed.</summary>
    [GlobalSetup]
    public void Setup()
    {
        this.items = [1, 2, 3, 4];
    }

    /// <summary>Constructs a Sundew.DiscriminatedUnions value.</summary>
    /// <returns>The union.</returns>
    [Benchmark(Baseline = true)]
    public SduCardinality Sdu()
    {
        return this.Case switch
        {
            UnionCase.None => new SduCardinality.None(),
            UnionCase.One => new SduCardinality.One(1),
            _ => new SduCardinality.Many(this.items),
        };
    }

    /// <summary>Constructs a Sundew.DiscriminatedUnions value, reusing the stateless empty case.</summary>
    /// <returns>The union.</returns>
    [Benchmark]
    public SduCardinality SduCachedNone()
    {
        return this.Case switch
        {
            UnionCase.None => SduCardinality.CachedNone,
            UnionCase.One => new SduCardinality.One(1),
            _ => new SduCardinality.Many(this.items),
        };
    }

    /// <summary>Constructs a C# 15 keyword union value.</summary>
    /// <returns>The union.</returns>
    [Benchmark]
    public KeywordCardinality Keyword()
    {
        return this.Case switch
        {
            UnionCase.None => default(NoneCase),
            UnionCase.One => new OneCase(1),
            _ => (KeywordCardinality)new ManyCase(this.items),
        };
    }

    /// <summary>Constructs a hand-written struct union value.</summary>
    /// <returns>The union.</returns>
    [Benchmark]
    public StructCardinality Struct()
    {
        return this.Case switch
        {
            UnionCase.None => new StructCardinality(default(NoneCase)),
            UnionCase.One => new StructCardinality(new OneCase(1)),
            _ => new StructCardinality(new ManyCase(this.items)),
        };
    }
}
