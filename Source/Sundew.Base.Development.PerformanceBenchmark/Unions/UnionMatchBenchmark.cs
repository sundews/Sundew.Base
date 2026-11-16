// ----------------------------------------------------------------------------------------------------------------------
// <copyright file="UnionMatchBenchmark.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// ----------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.PerformanceBenchmark.Unions;

using BenchmarkDotNet.Attributes;

/// <summary>
/// Measures an exhaustive match over an already-constructed union value. Matching never allocates
/// in any of the three designs, so this isolates the dispatch cost: a type check against a class
/// hierarchy, an unbox of the keyword union's payload, or a tag read plus a field copy.
/// </summary>
[MemoryDiagnoser]
public class UnionMatchBenchmark
{
    private SduCardinality sdu = SduCardinality.CachedNone;
    private KeywordCardinality keyword = default(NoneCase);
    private StructCardinality structUnion;

    /// <summary>Gets or sets the case to match against.</summary>
    [Params(UnionCase.None, UnionCase.One, UnionCase.Many)]
    public UnionCase Case { get; set; }

    /// <summary>Builds one value of each representation, so construction is not timed.</summary>
    [GlobalSetup]
    public void Setup()
    {
        int[] items = [1, 2, 3, 4];
        this.sdu = this.Case switch
        {
            UnionCase.None => new SduCardinality.None(),
            UnionCase.One => new SduCardinality.One(1),
            _ => new SduCardinality.Many(items),
        };
        this.keyword = this.Case switch
        {
            UnionCase.None => default(NoneCase),
            UnionCase.One => new OneCase(1),
            _ => (KeywordCardinality)new ManyCase(items),
        };
        this.structUnion = this.Case switch
        {
            UnionCase.None => new StructCardinality(default(NoneCase)),
            UnionCase.One => new StructCardinality(new OneCase(1)),
            _ => new StructCardinality(new ManyCase(items)),
        };
    }

    /// <summary>Matches a Sundew.DiscriminatedUnions value.</summary>
    /// <returns>A value derived from the matched case.</returns>
    [Benchmark(Baseline = true)]
    public int Sdu()
    {
        return this.sdu switch
        {
            SduCardinality.None => 0,
            SduCardinality.One one => one.Item,
            SduCardinality.Many many => many.Items.Length,
        };
    }

    /// <summary>Matches a C# 15 keyword union value.</summary>
    /// <returns>A value derived from the matched case.</returns>
    [Benchmark]
    public int Keyword()
    {
        return this.keyword switch
        {
            NoneCase => 0,
            OneCase one => one.Item,
            ManyCase many => many.Items.Length,
        };
    }

    /// <summary>Matches a hand-written struct union value.</summary>
    /// <returns>A value derived from the matched case.</returns>
    [Benchmark]
    public int Struct()
    {
        return this.structUnion switch
        {
            NoneCase => 0,
            OneCase one => one.Item,
            ManyCase many => many.Items.Length,
        };
    }
}
