// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Source.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Identification;

using System;
using System.Diagnostics.CodeAnalysis;
using System.Text;

/// <summary>
/// Represents a source for an <see cref="Id"/>.
/// </summary>
/// <param name="Origin">The Origin.</param>
/// <param name="Path">The Path.</param>
/// <param name="Name">The Name.</param>
public sealed record Source(string Origin, string Path, string Name) : IParsable<Source>
{
    /// <summary>The origin separator.</summary>
    public const char OriginSeparator = '$';

    /// <summary>The name separator.</summary>
    public const char NameSeparator = '~';

    /// <summary>
    /// Parses the specified input string into an instance of the <see cref="Source"/> type.
    /// </summary>
    /// <param name="s">The string representation of the argument to be parsed. This value must be a valid format for the <see cref="Source"/>> type.</param>
    /// <param name="provider">The format provider.</param>
    /// <returns>An instance of ValueId that represents the parsed value from the input string.</returns>
    /// <exception cref="FormatException">Thrown if the input string is not in a valid format for the <see cref="Source"/>> type.</exception>
    public static Source Parse(string s, IFormatProvider? provider)
    {
        if (TryParse(s, provider, out var result))
        {
            return result;
        }

        throw new FormatException($"The string: {s} is not a valid {nameof(Source)}");
    }

    /// <summary>
    /// Tries to parse the specified input string into an instance of the <see cref="Source"/> type.
    /// The format is <c>Name[~Path][$Origin]</c>, so a bare name is a valid <see cref="Source"/>.
    /// </summary>
    /// <param name="s">The string representation of the argument to be parsed. This value must be a valid format for the <see cref="Source"/>> type.</param>
    /// <param name="provider">The format provider.</param>
    /// <param name="result">The result.</param>
    /// <returns><c>true</c> if parsing was successful, otherwise <c>false</c>.</returns>
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, [MaybeNullWhen(false)] out Source result)
    {
        if (string.IsNullOrEmpty(s))
        {
            result = null;
            return false;
        }

        var nameEndIndex = s.IndexOfAny([NameSeparator, OriginSeparator]);
        if (nameEndIndex < 0)
        {
            result = new Source(string.Empty, string.Empty, s);
            return true;
        }

        var path = string.Empty;
        var originStartIndex = nameEndIndex;
        if (s[nameEndIndex] == NameSeparator)
        {
            originStartIndex = s.IndexOf(OriginSeparator, nameEndIndex + 1);
            path = originStartIndex < 0 ? s.Substring(nameEndIndex + 1) : s.Substring(nameEndIndex + 1, originStartIndex - nameEndIndex - 1);
        }

        var origin = originStartIndex < 0 ? string.Empty : s.Substring(originStartIndex + 1);
        result = new Source(origin, path, s.Substring(0, nameEndIndex));
        return true;
    }

    /// <summary>
    /// Creates an <see cref="Source"/> for the specified type.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>A new <see cref="Source"/>>.</returns>
    public static Source FromType(Type type)
    {
        var stringBuilder = new StringBuilder();
        if (TargetEvaluator.GetTypeName(type, stringBuilder))
        {
            return new Source(string.Empty, string.Empty, stringBuilder.ToString());
        }

        return new Source(type.Assembly.GetName().Name ?? string.Empty, type.Namespace ?? string.Empty, stringBuilder.ToString());
    }

    /// <summary>
    /// Appends this <see cref="Source"/> to the specified <see cref="StringBuilder"/>.
    /// </summary>
    /// <param name="stringBuilder">The string builder.</param>
    public void AppendInto(StringBuilder stringBuilder)
    {
        stringBuilder.Append(this.Name);
        if (!string.IsNullOrEmpty(this.Path))
        {
            stringBuilder.Append(NameSeparator);
            stringBuilder.Append(this.Path);
        }

        if (!string.IsNullOrEmpty(this.Origin))
        {
            stringBuilder.Append(OriginSeparator);
            stringBuilder.Append(this.Origin);
        }
    }

    /// <summary>
    /// Creates a string representation of the <see cref="Source"/>.
    /// </summary>
    /// <returns>A string.</returns>
    public override string ToString()
    {
        var stringBuilder = new StringBuilder();
        this.AppendInto(stringBuilder);
        return stringBuilder.ToString();
    }

    /// <summary>
    /// Tries to get the type for the <see cref="Source"/>.
    /// </summary>
    /// <returns>A result containing the type if successful.</returns>
    [RequiresUnreferencedCode(TrimmingMessages.ResolvesTypesByName)]
    public R<Type> TryGetType()
    {
        var knownType = TargetEvaluator.TryGetKnownType(this.Name);
        if (knownType.IsSuccess)
        {
            return knownType;
        }

        var typeName = string.IsNullOrEmpty(this.Path) ? this.Name : $"{this.Path}.{this.Name}";
        var type = Type.GetType(string.IsNullOrEmpty(this.Origin) ? typeName : $"{typeName}, {this.Origin}");
        return R.From(type);
    }
}