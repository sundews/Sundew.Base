// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IValueIdentifiable.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Identification;

/// <summary>
/// Interface for values that can build their <see cref="ValueId"/> with specified options.
/// Implement <see cref="IValueIdentifiable{TValue}"/> instead of this interface, so the value can be read back too.
/// </summary>
public interface IValueIdentifiable : IIdentifiable<ValueId>
{
    /// <summary>
    /// Gets the value id built with the specified options.
    /// <see cref="ValueIdBuilder"/> calls this with its own <see cref="ValueIdBuilder.Options"/> when the value is added to it, so a nested value is formatted the same way as its parent.
    /// The default implementation ignores the options and returns <see cref="IIdentifiable{TId}.Id"/>.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <returns>The value id.</returns>
    ValueId GetId(ValueIdOptions options) => this.Id;
}