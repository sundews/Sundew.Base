// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ListCardinality.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Collections.Linq;

using Sundew.DiscriminatedUnions;

/// <summary>
/// Represents a discriminated union of either none, a single or multiple items.
/// </summary>
/// <typeparam name="TItem">The item type.</typeparam>
/// <remarks>
/// This is a struct union: the cases are listed as interfaces and Sundew.DiscriminatedUnions generates the storage,
/// the constructors and the members that let the compiler convert the cases to the union and match on them exhaustively,
/// as well as a factory per case: <c>Empty</c>, <c>Single</c> and <c>Multiple</c>, which return the union.
/// A <c>union</c> declaration stores its contents in a single <c>object?</c> and so boxes every case that is a struct.
/// Here each case is kept in a field, so creating and matching a <see cref="ListCardinality{TItem}"/> allocates nothing.
/// The default value is <see cref="Empty"/>, so the contents are never null.
/// </remarks>
public readonly partial struct ListCardinality<TItem>
    : IDefaultCase<Empty<TItem>>,
      ICase<Single<TItem>>,
      ICase<Multiple<TItem>>;
