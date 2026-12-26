// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ValueIdOptions.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Identification;

using System;
using System.Globalization;

/// <summary>
/// Options that control how a <see cref="ValueIdBuilder"/> turns values into a <see cref="ValueId"/>.
/// The default instance keeps the original behaviour: values are formatted with the current culture, and type metadata is written.
/// </summary>
/// <param name="FormatProvider">The format provider used for <see cref="IFormattable"/> values. <c>null</c> uses the current culture.</param>
/// <param name="OmitTypeMetadata">Indicates whether type metadata (type and assembly names) is left out of the built <see cref="ValueId"/>.</param>
public readonly record struct ValueIdOptions(IFormatProvider? FormatProvider = null, bool OmitTypeMetadata = false)
{
    /// <summary>
    /// Gets options that format values with the invariant culture and write type metadata, so the text reads back the same under any culture.
    /// </summary>
    public static ValueIdOptions Invariant => new(CultureInfo.InvariantCulture);

    /// <summary>
    /// Gets options that format values with the invariant culture and leave out type metadata, for state that is saved and read back by known types.
    /// </summary>
    public static ValueIdOptions InvariantWithoutTypeMetadata => new(CultureInfo.InvariantCulture, true);
}
