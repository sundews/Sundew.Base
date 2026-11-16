// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Single.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Collections.Linq;

/// <summary>
/// Represents a single item.
/// </summary>
/// <typeparam name="TItem">The item type.</typeparam>
/// <param name="Item">The item.</param>
public readonly record struct Single<TItem>(TItem Item);
