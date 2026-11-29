// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ValueList.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Collections.Immutable;

using System;
using System.Collections.Immutable;

/// <summary>
/// Factory methods for <see cref="ValueList{TItem}"/>.
/// </summary>
public static class ValueList
{
    /// <summary>
    /// Creates a <see cref="ValueList{TItem}"/> containing the specified items.
    /// </summary>
    /// <remarks>Used by the compiler to build collection expressions, e.g. <c>ValueList&lt;int&gt; list = [1, 2, 3];</c>.</remarks>
    /// <typeparam name="TItem">The item type.</typeparam>
    /// <param name="items">The items.</param>
    /// <returns>A new <see cref="ValueList{TItem}"/>.</returns>
    public static ValueList<TItem> Create<TItem>(ReadOnlySpan<TItem> items)
    {
        return new ValueList<TItem>(ImmutableList.Create(items));
    }
}
