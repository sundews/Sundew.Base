// --------------------------------------------------------------------------------------------------------------------
// <copyright file="NamedFormatString.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Text;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Sundew.Base.Memory;

/// <summary>
/// A formatter that supports names and indices.
/// </summary>
public readonly struct NamedFormatString
{
    private static readonly char[] Braces = ['{', '}'];

    private readonly string format;
    private readonly IFormatProvider formatProvider;

    private NamedFormatString(string format, IReadOnlyCollection<(string Name, int Index)> formatNames, IFormatProvider? formatProvider)
    {
        this.format = format;
        this.formatProvider = formatProvider ?? CultureInfo.CurrentCulture;
        this.FormatNames = formatNames;
    }

    /// <summary>
    /// Resolves a name or index from a format item.
    /// </summary>
    private interface IHoleResolver
    {
        /// <summary>
        /// Resolves the specified name or index.
        /// </summary>
        /// <param name="name">The name or index as written.</param>
        /// <returns>The index to write, or -1 to keep the name or index as written.</returns>
        int Resolve(string name);
    }

    /// <summary>
    /// Gets a value indicating whether the format string is valid.
    /// </summary>
    /// <value>
    ///   <c>true</c> if this instance is valid; otherwise, <c>false</c>.
    /// </value>
    public bool IsValid => this.format != null;

    /// <summary>
    /// Gets the indices.
    /// </summary>
    /// <value>
    /// The indices.
    /// </value>
    public IReadOnlyCollection<(string Name, int Index)> FormatNames { get; }

    /// <summary>
    /// Performs an implicit conversion from <see cref="Sundew.Base.Text.NamedFormatString"/> to <see cref="string"/>.
    /// </summary>
    /// <param name="namedFormatString">The named format string.</param>
    /// <returns>
    /// The result of the conversion.
    /// </returns>
    public static implicit operator string(in NamedFormatString namedFormatString)
    {
        return namedFormatString.format;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="NamedFormatString" /> struct.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <param name="names">The names.</param>
    /// <returns>The new <see cref="NamedFormatString"/>.</returns>
    /// <exception cref="FormatException">The format has unmatched braces or malformed format items, or contains names or indices that are not in <paramref name="names"/>.</exception>
    public static NamedFormatString Create(string format, IReadOnlyList<string> names)
    {
        return Create(format, names, CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="NamedFormatString" /> struct.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <param name="names">The names.</param>
    /// <returns>The new <see cref="NamedFormatString"/>.</returns>
    /// <exception cref="FormatException">The format has unmatched braces or malformed format items, or contains names or indices that are not in <paramref name="names"/>.</exception>
    public static NamedFormatString CreateInvariant(string format, IReadOnlyList<string> names)
    {
        return Create(format, names, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="NamedFormatString" /> struct.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <param name="names">The names.</param>
    /// <param name="formatProvider">The format provider.</param>
    /// <returns>The new <see cref="NamedFormatString"/>.</returns>
    /// <exception cref="FormatException">The format has unmatched braces or malformed format items, or contains names or indices that are not in <paramref name="names"/>.</exception>
    public static NamedFormatString Create(string format, IReadOnlyList<string> names, IFormatProvider? formatProvider)
    {
        if (!TryCreate(format, names, formatProvider, out var namedFormattedString, out _))
        {
            throw CreateInvalidFormatException(format);
        }

        return namedFormattedString;
    }

    /// <summary>
    /// Tries the create.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <param name="names">The names.</param>
    /// <param name="namedFormatString">The named format string.</param>
    /// <param name="unknownNames">The unknown names, empty when the result is <c>false</c> because the format itself is invalid.</param>
    /// <returns>
    /// <c>true</c> if the NamedFormatString could be created, otherwise <c>false</c>.
    /// </returns>
    public static bool TryCreateInvariant(string format, IReadOnlyList<string> names, out NamedFormatString namedFormatString, out IReadOnlyList<string> unknownNames)
    {
        return TryCreate(format, names, CultureInfo.InvariantCulture, out namedFormatString, out unknownNames);
    }

    /// <summary>
    /// Tries the create.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <param name="names">The names.</param>
    /// <param name="namedFormatString">The named format string.</param>
    /// <param name="unknownNames">The unknown names, empty when the result is <c>false</c> because the format itself is invalid.</param>
    /// <returns>
    /// <c>true</c> if the NamedFormatString could be created, otherwise <c>false</c>.
    /// </returns>
    public static bool TryCreate(string format, IReadOnlyList<string> names, out NamedFormatString namedFormatString, out IReadOnlyList<string> unknownNames)
    {
        return TryCreate(format, names, CultureInfo.CurrentCulture, out namedFormatString, out unknownNames);
    }

    /// <summary>
    /// Tries the create.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <param name="names">The names.</param>
    /// <param name="formatProvider">The culture info.</param>
    /// <param name="namedFormatString">The named format string.</param>
    /// <param name="unknownNames">The unknown names, empty when the result is <c>false</c> because the format itself is invalid.</param>
    /// <returns>
    /// <c>true</c> if the NamedFormatString could be created, otherwise <c>false</c>.
    /// </returns>
    public static bool TryCreate(string format, IReadOnlyList<string> names, IFormatProvider? formatProvider, out NamedFormatString namedFormatString, out IReadOnlyList<string> unknownNames)
    {
        var resolver = new KnownNamesResolver(names, CreateStringComparer(formatProvider, false));
        if (!TryConvertToIndexedFormat(format, ref resolver, out var indexedFormat))
        {
            namedFormatString = default;
            unknownNames = [];
            return false;
        }

        unknownNames = resolver.UnknownNames;
        if (unknownNames.Count > 0)
        {
            namedFormatString = default;
            return false;
        }

        namedFormatString = new NamedFormatString(indexedFormat, resolver.NamesAndIndices, formatProvider);
        return true;
    }

    /// <summary>
    /// Formats the specified string based on the named string and additional values.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <param name="namedValues">The named strings.</param>
    /// <param name="additionalValues">The additional values.</param>
    /// <returns>A <see cref="R{StringFormatted, FormatContainedUnknownNames}"/>.</returns>
    /// <exception cref="FormatException">The format has unmatched braces or malformed format items, even when it also contains unknown names.</exception>
    public static R<StringFormatted, FormatContainedUnknownNames> FormatInvariant(string format, NamedValues namedValues, params string?[] additionalValues)
    {
        return Format(CultureInfo.InvariantCulture, format, namedValues, additionalValues);
    }

    /// <summary>
    /// Formats the specified string based on the named string and additional values.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <param name="namedValues">The named strings.</param>
    /// <param name="additionalValues">The additional values.</param>
    /// <returns>A <see cref="R{StringFormatted, FormatContainedUnknownNames}"/>.</returns>
    /// <exception cref="FormatException">The format has unmatched braces or malformed format items, even when it also contains unknown names.</exception>
    public static R<StringFormatted, FormatContainedUnknownNames> Format(string format, NamedValues namedValues, params string?[] additionalValues)
    {
        return Format(CultureInfo.CurrentCulture, format, namedValues, additionalValues);
    }

    /// <summary>
    /// Formats the specified string based on the named string and additional values.
    /// </summary>
    /// <param name="formatProvider">The format provider.</param>
    /// <param name="format">The format.</param>
    /// <param name="namedValues">The named strings.</param>
    /// <param name="additionalValues">The additional values.</param>
    /// <returns>A <see cref="R{StringFormatted, FormatContainedUnknownNames}"/>.</returns>
    /// <exception cref="FormatException">The format has unmatched braces or malformed format items, even when it also contains unknown names.</exception>
    public static R<StringFormatted, FormatContainedUnknownNames> Format(IFormatProvider? formatProvider, string format, NamedValues namedValues, params string?[] additionalValues)
    {
        return Format(formatProvider, format, namedValues, new ReadOnlySpan<object?>(additionalValues));
    }

    /// <summary>
    /// Formats the specified string based on the named string and additional values.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <param name="namedValues">The named strings.</param>
    /// <param name="additionalValues">The additional values.</param>
    /// <returns>A <see cref="R{StringFormatted, FormatContainedUnknownNames}"/>.</returns>
    /// <exception cref="FormatException">The format has unmatched braces or malformed format items, even when it also contains unknown names.</exception>
    public static R<StringFormatted, FormatContainedUnknownNames> FormatInvariant(string format, NamedValues namedValues, params object?[] additionalValues)
    {
        return Format(CultureInfo.InvariantCulture, format, namedValues, additionalValues);
    }

    /// <summary>
    /// Formats the specified string based on the named string and additional values.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <param name="namedValues">The named strings.</param>
    /// <param name="additionalValues">The additional values.</param>
    /// <returns>A <see cref="R{StringFormatted, FormatContainedUnknownNames}"/>.</returns>
    /// <exception cref="FormatException">The format has unmatched braces or malformed format items, even when it also contains unknown names.</exception>
    public static R<StringFormatted, FormatContainedUnknownNames> Format(string format, NamedValues namedValues, params object?[] additionalValues)
    {
        return Format(CultureInfo.CurrentCulture, format, namedValues, additionalValues);
    }

    /// <summary>
    /// Formats the named format string.
    /// </summary>
    /// <param name="namedFormat">The named format.</param>
    /// <param name="getNamedValueFunc">The named value func.</param>
    /// <param name="indexedArguments">The index arguments.</param>
    /// <returns>A <see cref="R{StringFormatted, FormatContainedUnknownNames}"/>.</returns>
    /// <exception cref="FormatException">The format has unmatched braces or malformed format items, even when it also contains unknown names.</exception>
    public static R<StringFormatted, FormatContainedUnknownNames> Format(string namedFormat, Func<string, IFormatProvider, R<string?>> getNamedValueFunc, params object?[] indexedArguments)
    {
        return Format(CultureInfo.CurrentCulture, namedFormat, getNamedValueFunc, indexedArguments);
    }

    /// <summary>
    /// Formats the named format string.
    /// </summary>
    /// <param name="namedFormat">The named format.</param>
    /// <param name="nameComparer">The name comparer.</param>
    /// <param name="getNamedValueFunc">The named value func.</param>
    /// <param name="indexedArguments">The index arguments.</param>
    /// <returns>A <see cref="R{StringFormatted, FormatContainedUnknownNames}"/>.</returns>
    /// <exception cref="FormatException">The format has unmatched braces or malformed format items, even when it also contains unknown names.</exception>
    public static R<StringFormatted, FormatContainedUnknownNames> Format(string namedFormat, StringComparer nameComparer, Func<string, IFormatProvider, R<string?>> getNamedValueFunc, params object?[] indexedArguments)
    {
        return Format(CultureInfo.CurrentCulture, namedFormat, nameComparer, getNamedValueFunc, indexedArguments);
    }

    /// <summary>
    /// Formats the named format string.
    /// </summary>
    /// <param name="namedFormat">The named format.</param>
    /// <param name="getNamedValueFunc">The named value func.</param>
    /// <param name="indexedArguments">The index arguments.</param>
    /// <returns>A <see cref="R{StringFormatted, FormatContainedUnknownNames}"/>.</returns>
    /// <exception cref="FormatException">The format has unmatched braces or malformed format items, even when it also contains unknown names.</exception>
    public static R<StringFormatted, FormatContainedUnknownNames> FormatInvariant(string namedFormat, Func<string, IFormatProvider, R<string?>> getNamedValueFunc, params object?[] indexedArguments)
    {
        return Format(CultureInfo.InvariantCulture, namedFormat, getNamedValueFunc, indexedArguments);
    }

    /// <summary>
    /// Formats the named format string.
    /// </summary>
    /// <param name="namedFormat">The named format.</param>
    /// <param name="nameComparer">The name comparer.</param>
    /// <param name="getNamedValueFunc">The named value func.</param>
    /// <param name="indexedArguments">The index arguments.</param>
    /// <returns>A <see cref="R{StringFormatted, FormatContainedUnknownNames}"/>.</returns>
    /// <exception cref="FormatException">The format has unmatched braces or malformed format items, even when it also contains unknown names.</exception>
    public static R<StringFormatted, FormatContainedUnknownNames> FormatInvariant(string namedFormat, StringComparer nameComparer, Func<string, IFormatProvider, R<string?>> getNamedValueFunc, params object?[] indexedArguments)
    {
        return Format(CultureInfo.InvariantCulture, namedFormat, nameComparer, getNamedValueFunc, indexedArguments);
    }

    /// <summary>
    /// Formats the named format string.
    /// </summary>
    /// <param name="formatProvider">The format provider.</param>
    /// <param name="namedFormat">The named format.</param>
    /// <param name="getNamedValueFunc">The named value func.</param>
    /// <param name="arguments">The arguments.</param>
    /// <returns>A <see cref="R{StringFormatted, FormatContainedUnknownNames}"/>.</returns>
    /// <exception cref="FormatException">The format has unmatched braces or malformed format items, even when it also contains unknown names.</exception>
    public static R<StringFormatted, FormatContainedUnknownNames> Format(IFormatProvider? formatProvider, string namedFormat, Func<string, IFormatProvider, R<string?>> getNamedValueFunc, params object?[] arguments)
    {
        return Format(formatProvider, namedFormat, CreateStringComparer(formatProvider, false), getNamedValueFunc, arguments);
    }

    /// <summary>
    /// Formats the named format string.
    /// </summary>
    /// <param name="formatProvider">The format provider.</param>
    /// <param name="namedFormat">The named format.</param>
    /// <param name="namedFormatComparer">The string comparer.</param>
    /// <param name="getNamedValueFunc">The named value func.</param>
    /// <param name="arguments">The arguments.</param>
    /// <returns>A <see cref="R{StringFormatted, FormatContainedUnknownNames}"/>.</returns>
    /// <exception cref="FormatException">The format has unmatched braces or malformed format items, even when it also contains unknown names.</exception>
    public static R<StringFormatted, FormatContainedUnknownNames> Format(
        IFormatProvider? formatProvider,
        string namedFormat,
        StringComparer namedFormatComparer,
        Func<string, IFormatProvider, R<string?>> getNamedValueFunc,
        params object?[] arguments)
    {
        var resolver = new NamedValueResolver(arguments, formatProvider ?? CultureInfo.CurrentCulture, namedFormatComparer, getNamedValueFunc);
        if (!TryConvertToIndexedFormat(namedFormat, ref resolver, out var indexedFormat))
        {
            throw CreateInvalidFormatException(namedFormat);
        }

        var unknownNames = resolver.UnknownNames;
        var namesAndIndices = resolver.NamesAndIndices;
        var actualArguments = resolver.Arguments;
        var argumentArray = actualArguments.ToFinalArray();
        if (unknownNames.Count > 0)
        {
            return R.Error(new FormatContainedUnknownNames(unknownNames));
        }

        var nullArguments = GetNullArguments(argumentArray, namesAndIndices);
        return R.Success(new StringFormatted(string.Format(formatProvider, indexedFormat, argumentArray), nullArguments));
    }

    /// <summary>
    /// Formats the specified string based on the named string and additional values.
    /// </summary>
    /// <param name="formatProvider">The format provider.</param>
    /// <param name="format">The format.</param>
    /// <param name="namedValues">The named strings.</param>
    /// <param name="additionalValues">The additional values.</param>
    /// <returns>A <see cref="R{StringFormatted, FormatContainedUnknownNames}"/>.</returns>
    /// <exception cref="FormatException">The format has unmatched braces or malformed format items, even when it also contains unknown names.</exception>
    public static R<StringFormatted, FormatContainedUnknownNames> Format(IFormatProvider? formatProvider, string format, NamedValues namedValues, params object?[] additionalValues)
    {
        return Format(formatProvider, format, namedValues, new ReadOnlySpan<object?>(additionalValues));
    }

    /// <summary>
    /// Formats the string.
    /// </summary>
    /// <param name="arg0">The arg0.</param>
    /// <param name="arg1">The arg1.</param>
    /// <returns>
    /// the formatted string.
    /// </returns>
    public string Format(object? arg0, object? arg1)
    {
        return string.Format(this.formatProvider, this.format, arg0, arg1);
    }

    /// <summary>
    /// Formats the string.
    /// </summary>
    /// <param name="arg0">The arg0.</param>
    /// <param name="arg1">The arg1.</param>
    /// <param name="arg2">The arg2.</param>
    /// <returns>The formatted string.</returns>
    public string Format(object? arg0, object? arg1, object? arg2)
    {
        return string.Format(this.formatProvider, this.format, arg0, arg1, arg2);
    }

    /// <summary>
    /// Formats the string.
    /// </summary>
    /// <param name="arguments">The arguments.</param>
    /// <returns>
    /// the formatted string.
    /// </returns>
    public string Format(params object?[] arguments)
    {
        return string.Format(this.formatProvider, this.format, arguments);
    }

    /// <summary>
    /// Converts to indices format.
    /// </summary>
    /// <param name="arguments">The arguments.</param>
    /// <returns>
    /// A tuple with the indices based format and a list of null arguments.
    /// </returns>
    public NullArguments GetNullArguments(params object?[] arguments)
    {
        return GetNullArguments(arguments, this.FormatNames);
    }

    /// <summary>
    /// Formats the specified string based on the named string and additional values.
    /// </summary>
    /// <param name="formatProvider">The format provider.</param>
    /// <param name="format">The format.</param>
    /// <param name="namedValues">The named strings.</param>
    /// <param name="additionalValues">The additional values.</param>
    /// <returns>A <see cref="R{StringFormatted, FormatContainedUnknownNames}"/>.</returns>
    /// <exception cref="FormatException">The format has unmatched braces or malformed format items, even when it also contains unknown names.</exception>
    private static R<StringFormatted, FormatContainedUnknownNames> Format(IFormatProvider? formatProvider, string format, NamedValues namedValues, ReadOnlySpan<object?> additionalValues)
    {
        var pairs = namedValues.Pairs ?? [];
        var arguments = new object?[additionalValues.Length + pairs.Length];
        var names = new string[arguments.Length];
        additionalValues.CopyTo(arguments);
        for (var index = 0; index < additionalValues.Length; index++)
        {
            names[index] = string.Empty;
        }

        for (var index = 0; index < pairs.Length; index++)
        {
            arguments[additionalValues.Length + index] = pairs[index].Value;
            names[additionalValues.Length + index] = pairs[index].Name;
        }

        var result = TryCreate(format, names, formatProvider, out var namedFormatString, out var unknownNames);
        if (result)
        {
            var nullArguments = namedFormatString.GetNullArguments(arguments);
            return R.Success(new StringFormatted(namedFormatString.Format(arguments), nullArguments));
        }

        if (unknownNames.Count == 0)
        {
            throw CreateInvalidFormatException(format);
        }

        return R.Error(new FormatContainedUnknownNames(unknownNames));
    }

    /// <summary>
    /// Converts a format with names and indices to a format with indices only, the way <see cref="string.Format(string, object[])"/> reads it:
    /// <c>{{</c> and <c>}}</c> are escaped braces and a format item is <c>{name-or-index[,alignment][:format]}</c>.
    /// A name is any text without <c>,</c>, <c>:</c>, <c>{</c> or <c>}</c>, and the alignment and format are kept as written.
    /// </summary>
    /// <typeparam name="TResolver">The type of the resolver.</typeparam>
    /// <param name="namedFormat">The named format.</param>
    /// <param name="resolver">The resolver that maps each name or index to the index to write, or -1 to keep it as written.</param>
    /// <param name="indexedFormat">The indexed format.</param>
    /// <returns><c>true</c> if the braces and format items are well-formed, otherwise <c>false</c>. Alignments and formats are not checked.</returns>
    private static bool TryConvertToIndexedFormat<TResolver>(string namedFormat, ref TResolver resolver, [NotNullWhen(true)] out string? indexedFormat)
        where TResolver : struct, IHoleResolver
    {
        StringBuilder? builder = null;
        var length = namedFormat.Length;
        var copiedUntil = 0;
        var position = 0;
        while ((position = namedFormat.IndexOfAny(Braces, position)) >= 0)
        {
            var isOpening = namedFormat[position] == '{';
            if (position + 1 < length && namedFormat[position + 1] == namedFormat[position])
            {
                position += 2;
                continue;
            }

            if (!isOpening)
            {
                indexedFormat = null;
                return false;
            }

            var nameStart = ++position;
            while (position < length && namedFormat[position] is not (',' or ':' or '{' or '}'))
            {
                position++;
            }

            var nameEnd = position;
            while (position < length && namedFormat[position] is not ('{' or '}'))
            {
                position++;
            }

            if (nameEnd == nameStart || position == length || namedFormat[position] == '{')
            {
                indexedFormat = null;
                return false;
            }

            position++;
            var index = resolver.Resolve(namedFormat.Substring(nameStart, nameEnd - nameStart));
            if (index >= 0)
            {
                builder ??= new StringBuilder(length + 8);
                builder.Append(namedFormat, copiedUntil, nameStart - copiedUntil).Append(index);
                copiedUntil = nameEnd;
            }
        }

        if (builder == null)
        {
            indexedFormat = namedFormat;
            return true;
        }

        indexedFormat = builder.Append(namedFormat, copiedUntil, length - copiedUntil).ToString();
        return true;
    }

    private static FormatException CreateInvalidFormatException(string format)
    {
        return new FormatException($"The string was in an invalid format: {format}");
    }

    private static bool TryParseIndex(string name, out int index)
    {
        return int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out index) && index >= 0;
    }

    private static int IndexOf(IReadOnlyList<string> names, string name, StringComparer stringComparer)
    {
        for (var index = 0; index < names.Count; index++)
        {
            if (stringComparer.Equals(names[index], name))
            {
                return index;
            }
        }

        return -1;
    }

    private static StringComparer CreateStringComparer(IFormatProvider? formatProvider, bool ignoreCase)
    {
        if (formatProvider is CultureInfo cultureInfo)
        {
#if NETSTANDARD1_3
            return new NetStringComparer(cultureInfo.CompareInfo, ignoreCase);
#else
            if (!ignoreCase && ReferenceEquals(cultureInfo, CultureInfo.InvariantCulture))
            {
                return StringComparer.InvariantCulture;
            }

            return StringComparer.Create(cultureInfo, ignoreCase);
#endif
        }

        return ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    }

    private static NullArguments GetNullArguments(
        object?[] arguments,
        IReadOnlyCollection<(string Name, int Index)> namesAndIndices)
    {
        List<(string Name, int Index)>? nullArguments = null;
        foreach (var (name, index) in namesAndIndices)
        {
            if (arguments[index] != null)
            {
                continue;
            }

            nullArguments ??= [];

            // Insertion keeps the list ordered by index and stable, like OrderBy did.
            var position = nullArguments.Count;
            while (position > 0 && nullArguments[position - 1].Index > index)
            {
                position--;
            }

            nullArguments.Insert(position, (Name: name, Index: index));
        }

        return new NullArguments(nullArguments ?? [], arguments);
    }

    /// <summary>
    /// A result that indicates whether a string format passed null arguments.
    /// </summary>
    public readonly struct NullArguments : IReadOnlyList<(string Name, int Index)>
{
    private readonly IReadOnlyList<(string Name, int Index)> nullArguments;

    /// <summary>
    /// Initializes a new instance of the <see cref="NullArguments" /> struct.
    /// </summary>
    /// <param name="nullArguments">The null arguments.</param>
    /// <param name="arguments">The arguments.</param>
    internal NullArguments(IReadOnlyList<(string Name, int Index)> nullArguments, object?[] arguments)
    {
        this.nullArguments = nullArguments;
        this.Arguments = arguments;
    }

    /// <summary>
    /// Gets the count.
    /// </summary>
    /// <value>
    /// The count.
    /// </value>
    public int Count => this.nullArguments.Count;

    /// <summary>
    /// Gets a value indicating whether there are no null arguments.
    /// </summary>
    /// <value>
    ///   <c>true</c> if this instance is valid; otherwise, <c>false</c>.
    /// </value>
    public bool IsValid => this.Count == 0;

    /// <summary>
    /// Gets the arguments.
    /// </summary>
    /// <value>
    /// The arguments.
    /// </value>
    public object?[] Arguments { get; }

    /// <summary>
    /// Gets the name-index pair at the specified index.
    /// </summary>
    /// <value>
    /// The name-index pair.
    /// </value>
    /// <param name="index">The index.</param>
    /// <returns>A pair of name and index.</returns>
    public (string Name, int Index) this[int index] => this.nullArguments[index];

    /// <summary>
    /// Gets the enumerator.
    /// </summary>
    /// <returns>An enumerator for the null arguments there were null.</returns>
    public IEnumerator<(string Name, int Index)> GetEnumerator()
    {
        return this.nullArguments.GetEnumerator();
    }

    /// <summary>
    /// Gets the enumerator.
    /// </summary>
    /// <returns>An enumerator for the null arguments there were null.</returns>
    IEnumerator IEnumerable.GetEnumerator()
    {
        return this.GetEnumerator();
    }
}

    /// <summary>
    /// Resolves names and indices against a fixed list of names.
    /// </summary>
    private struct KnownNamesResolver : IHoleResolver
    {
        private readonly IReadOnlyList<string> names;
        private readonly StringComparer stringComparer;
        private List<string>? unknownNames;
        private HashSet<(string Name, int Index)>? namesAndIndices;

        public KnownNamesResolver(IReadOnlyList<string> names, StringComparer stringComparer)
        {
            this.names = names;
            this.stringComparer = stringComparer;
        }

        public readonly IReadOnlyList<string> UnknownNames => this.unknownNames ?? (IReadOnlyList<string>)[];

        public readonly IReadOnlyCollection<(string Name, int Index)> NamesAndIndices => this.namesAndIndices ?? (IReadOnlyCollection<(string Name, int Index)>)[];

        public int Resolve(string name)
        {
            var index = IndexOf(this.names, name, this.stringComparer);
            if (index >= 0)
            {
                (this.namesAndIndices ??= []).Add((name, index));
                return index;
            }

            if (TryParseIndex(name, out index) && index < this.names.Count)
            {
                (this.namesAndIndices ??= []).Add((this.names[index], index));
                return -1;
            }

            (this.unknownNames ??= []).Add(name);
            return -1;
        }
    }

    /// <summary>
    /// Resolves names through a function and appends their values to the arguments.
    /// </summary>
    private readonly struct NamedValueResolver : IHoleResolver
    {
        private readonly IFormatProvider formatProvider;
        private readonly StringComparer stringComparer;
        private readonly Func<string, IFormatProvider, R<string?>> getNamedValueFunc;
        private readonly List<string> names;
        private readonly HashSet<(string Name, int Index)> namesAndIndices;
        private readonly HashSet<string> unknownNames;

        public NamedValueResolver(object?[] arguments, IFormatProvider formatProvider, StringComparer stringComparer, Func<string, IFormatProvider, R<string?>> getNamedValueFunc)
        {
            this.formatProvider = formatProvider;
            this.stringComparer = stringComparer;
            this.getNamedValueFunc = getNamedValueFunc;
            this.Arguments = new Buffer<object?>(arguments.Length);
            this.Arguments.Write(arguments);
            this.names = new List<string>(arguments.Length + 4);
            for (var index = 0; index < arguments.Length; index++)
            {
                this.names.Add(string.Empty);
            }

            this.namesAndIndices = [];
            this.unknownNames = [];
        }

        public Buffer<object?> Arguments { get; }

        public IReadOnlyCollection<(string Name, int Index)> NamesAndIndices => this.namesAndIndices;

        public IReadOnlyCollection<string> UnknownNames => this.unknownNames;

        public int Resolve(string name)
        {
            var index = IndexOf(this.names, name, this.stringComparer);
            if (index >= 0)
            {
                this.namesAndIndices.Add((name, index));
                return index;
            }

            if (TryParseIndex(name, out index))
            {
                if (index < this.names.Count)
                {
                    this.namesAndIndices.Add((this.names[index], index));
                }

                return -1;
            }

            index = this.Arguments.Length;
            var result = this.getNamedValueFunc(name, this.formatProvider);
            if (result.TryGet(out var value))
            {
                this.Arguments.Write(value);
                this.namesAndIndices.Add((name, index));
                this.names.Add(name);
                return index;
            }

            this.unknownNames.Add(name);
            this.Arguments.Write(string.Empty);
            this.names.Add(string.Empty);
            return index;
        }
    }

#if NETSTANDARD1_3
    private class NetStringComparer : StringComparer
    {
        private readonly CompareInfo compareInfo;
        private readonly bool ignoreCase;

        public NetStringComparer(CompareInfo compareInfo, bool ignoreCase)
        {
            this.compareInfo = compareInfo;
            this.ignoreCase = ignoreCase;
        }

        public override int Compare(string x, string y)
        {
            return this.compareInfo.Compare(x, y, this.ignoreCase ? CompareOptions.IgnoreCase : CompareOptions.None);
        }

        public override bool Equals(string x, string y)
        {
            return this.Compare(x, y) == 0;
        }

        public override int GetHashCode(string obj)
        {
            return obj.GetHashCode();
        }
    }
#endif
}