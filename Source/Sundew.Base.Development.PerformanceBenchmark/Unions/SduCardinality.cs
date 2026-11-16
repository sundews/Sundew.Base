// ----------------------------------------------------------------------------------------------------------------------
// <copyright file="SduCardinality.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// ----------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.PerformanceBenchmark.Unions;

using Sundew.DiscriminatedUnions;

/// <summary>
/// The same three cases expressed as a Sundew.DiscriminatedUnions union: an abstract record base
/// with sealed record cases. Each case is a reference type, so every value is one heap allocation.
/// </summary>
[DiscriminatedUnion]
public abstract partial record SduCardinality
{
    /// <summary>A reusable empty case, since it carries no state.</summary>
    public static readonly SduCardinality CachedNone = new None();

    /// <summary>The case carrying no payload.</summary>
    public sealed partial record None : SduCardinality;

    /// <summary>The case carrying a value-type payload.</summary>
    /// <param name="Item">The item.</param>
    public sealed partial record One(int Item) : SduCardinality;

    /// <summary>The case carrying a reference-type payload.</summary>
    /// <param name="Items">The items.</param>
    public sealed partial record Many(int[] Items) : SduCardinality;
}
