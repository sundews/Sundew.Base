// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IdRoute.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Identification;

using System;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Sundew.Base.Collections.Immutable;
using Sundew.Base.Identification.Parsing;
using Sundew.Base.Text;

/// <summary>
/// Represents a route consisting of a path of <see cref="Id"/>.
/// </summary>
/// <param name="Path">The path of ids.</param>
public sealed record IdRoute(ValueList<Id> Path) : IParsable<IdRoute>
{
    /// <summary>
    /// Parses the specified input string into an instance of the <see cref="IdRoute"/> type.
    /// </summary>
    /// <param name="s">The string representation of the argument to be parsed. This value must be a valid format for the <see cref="IdRoute"/>> type.</param>
    /// <param name="provider">The format provider.</param>
    /// <returns>An instance of ValueId that represents the parsed value from the input string.</returns>
    /// <exception cref="FormatException">Thrown if the input string is not in a valid format for the <see cref="Id"/>> type.</exception>
    public static IdRoute Parse(string s, IFormatProvider? provider)
    {
        if (TryParse(s, provider, out var result))
        {
            return result;
        }

        throw new FormatException($"The string: {s} is not a valid {nameof(IdRoute)}");
    }

    /// <summary>
    /// Tries to parse the specified input string into an instance of the <see cref="Id"/> type.
    /// </summary>
    /// <param name="s">The string representation of the argument to be parsed. This value must be a valid format for the <see cref="Id"/>> type.</param>
    /// <param name="provider">The format provider.</param>
    /// <param name="result">The result.</param>
    /// <returns><c>true</c> if parsing was successful, otherwise <c>false</c>.</returns>
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, [MaybeNullWhen(false)] out IdRoute result)
    {
        return IdRouteParser.ParseIdRoute(s, provider).TryGet(out result, out _);
    }

    /// <summary>
    /// Gets an <see cref="IdRoute"/> from an uri created with <see cref="ToUri(string?, string?, int)"/>, or from an uri with a single <see cref="Id"/>.
    /// The scheme and the host are ignored, and so is a slash at the end of the path.
    /// </summary>
    /// <param name="uri">The uri.</param>
    /// <param name="formatProvider">The format provider.</param>
    /// <returns>A new <see cref="IdRoute"/>.</returns>
    public static R<IdRoute, IIdRouteError> From(Uri uri, IFormatProvider? formatProvider = null)
    {
        return IdRouteParser.ParseIdRoute(UriText.GetIdRouteText(uri), formatProvider);
    }

    /// <summary>
    /// Creates an Uri from this <see cref="IdRoute"/>.
    /// </summary>
    /// <param name="scheme">The scheme.</param>
    /// <returns>A new <see cref="Uri"/>.</returns>
    public Uri ToUriWithScheme(string? scheme)
    {
        return this.ToUri(scheme, null);
    }

    /// <summary>
    /// Creates an Uri from this <see cref="IdRoute"/>.
    /// The ids are separated by <c>;</c>, and the fragments of all but the last id start with <c>@</c>, for example <c>https://host/shell;order?OrderId=42@Tab=2;details/Lines?LineId=7#Offset=3</c>.
    /// </summary>
    /// <param name="scheme">The scheme.</param>
    /// <param name="host">The host.</param>
    /// <param name="port">The port, 0 leaves it out.</param>
    /// <returns>A new <see cref="Uri"/>.</returns>
    public Uri ToUri(string? scheme, string? host, int port = 0)
    {
        return UriText.Create(scheme, null, host, port, this.Path);
    }

    /// <summary>
    /// Appends this <see cref="IdRoute"/> to the specified <see cref="StringBuilder"/>.
    /// </summary>
    /// <param name="stringBuilder">The string builder.</param>
    public void AppendInto(StringBuilder stringBuilder)
    {
        stringBuilder.AppendItems(this.Path, (builder, id) => id.AppendInto(builder), Grammar.IdSeparator);
    }

    /// <summary>
    /// Creates a string representation of the <see cref="IdRoute"/>.
    /// </summary>
    /// <returns>A string.</returns>
    public override string ToString()
    {
        var stringBuilder = new StringBuilder();
        this.AppendInto(stringBuilder);
        return stringBuilder.ToString();
    }
}
