// ----------------------------------------------------------------------------------------------------------------------
// <copyright file="UnionStorageBenchmark.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// ----------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.PerformanceBenchmark.Unions;

using BenchmarkDotNet.Attributes;

/// <summary>
/// Measures filling an array with union values and then summing it by matching each element. This is
/// the case that works against the struct union: it is wider than a pointer, so the array is larger,
/// while the other two store a reference and chase it on every match.
/// </summary>
[MemoryDiagnoser]
public class UnionStorageBenchmark
{
    private const int Count = 1024;

    private readonly int[][] payloads = [[1], [1, 2], [1, 2, 3], [1, 2, 3, 4]];

    private SduCardinality[] sdus = [];
    private KeywordCardinality[] keywords = [];
    private StructCardinality[] structs = [];

    /// <summary>Allocates the destination arrays once, so only the fill and the sum are timed.</summary>
    [GlobalSetup]
    public void Setup()
    {
        this.sdus = new SduCardinality[Count];
        this.keywords = new KeywordCardinality[Count];
        this.structs = new StructCardinality[Count];
    }

    /// <summary>Fills and sums an array of Sundew.DiscriminatedUnions values.</summary>
    /// <returns>The sum.</returns>
    [Benchmark(Baseline = true)]
    public int Sdu()
    {
        var array = this.sdus;
        for (var i = 0; i < array.Length; i++)
        {
            array[i] = (i % 3) switch
            {
                0 => SduCardinality.CachedNone,
                1 => new SduCardinality.One(i),
                _ => new SduCardinality.Many(this.Payload(i)),
            };
        }

        var sum = 0;
        foreach (var item in array)
        {
            sum += item switch
            {
                SduCardinality.None => 0,
                SduCardinality.One one => one.Item,
                SduCardinality.Many many => many.Items.Length,
            };
        }

        return sum;
    }

    /// <summary>Fills and sums an array of C# 15 keyword union values.</summary>
    /// <returns>The sum.</returns>
    [Benchmark]
    public int Keyword()
    {
        var array = this.keywords;
        for (var i = 0; i < array.Length; i++)
        {
            array[i] = (i % 3) switch
            {
                0 => default(NoneCase),
                1 => new OneCase(i),
                _ => (KeywordCardinality)new ManyCase(this.Payload(i)),
            };
        }

        var sum = 0;
        foreach (var item in array)
        {
            sum += item switch
            {
                NoneCase => 0,
                OneCase one => one.Item,
                ManyCase many => many.Items.Length,
            };
        }

        return sum;
    }

    /// <summary>Fills and sums an array of hand-written struct union values.</summary>
    /// <returns>The sum.</returns>
    [Benchmark]
    public int Struct()
    {
        var array = this.structs;
        for (var i = 0; i < array.Length; i++)
        {
            array[i] = (i % 3) switch
            {
                0 => new StructCardinality(default(NoneCase)),
                1 => new StructCardinality(new OneCase(i)),
                _ => new StructCardinality(new ManyCase(this.Payload(i))),
            };
        }

        var sum = 0;
        foreach (var item in array)
        {
            sum += item switch
            {
                NoneCase => 0,
                OneCase one => one.Item,
                ManyCase many => many.Items.Length,
            };
        }

        return sum;
    }

    private int[] Payload(int i)
    {
        return this.payloads[i % this.payloads.Length];
    }
}
