// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ValueArray.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Collections.Immutable;

using System;
using System.Collections.Immutable;

/// <summary>
/// Factory methods for <see cref="ValueArray{TItem}"/>.
/// </summary>
public static class ValueArray
{
    /// <summary>
    /// Creates a <see cref="ValueArray{TItem}"/> containing the specified items.
    /// </summary>
    /// <remarks>Used by the compiler to build collection expressions, e.g. <c>ValueArray&lt;int&gt; array = [1, 2, 3];</c>.</remarks>
    /// <typeparam name="TItem">The item type.</typeparam>
    /// <param name="items">The items.</param>
    /// <returns>A new <see cref="ValueArray{TItem}"/>.</returns>
    public static ValueArray<TItem> Create<TItem>(ReadOnlySpan<TItem> items)
    {
        return new ValueArray<TItem>(ImmutableArray.Create(items));
    }
}
