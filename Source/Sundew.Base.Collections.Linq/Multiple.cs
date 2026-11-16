// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Multiple.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Collections.Linq;

using System.Collections;
using System.Collections.Generic;

/// <summary>
/// Represents an <see cref="IEnumerable{T}"/> with multiple items.
/// </summary>
/// <typeparam name="TItem">The item type.</typeparam>
/// <param name="Items">The items.</param>
public readonly record struct Multiple<TItem>(IEnumerable<TItem> Items) : IEnumerable<TItem>
{
    /// <summary>
    /// Gets the enumerator.
    /// </summary>
    /// <returns>The enumerator.</returns>
    public IEnumerator<TItem> GetEnumerator()
    {
        return this.Items.GetEnumerator();
    }

    /// <summary>
    /// Gets the enumerator.
    /// </summary>
    /// <returns>The enumerator.</returns>
    IEnumerator IEnumerable.GetEnumerator()
    {
        return this.GetEnumerator();
    }
}
