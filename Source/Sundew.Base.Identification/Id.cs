// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Id.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Identification;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq.Expressions;
using System.Text;
using Sundew.Base.Identification.Parsing;

/// <summary>
/// Represents any Id.
/// </summary>
/// <param name="Source">The source.</param>
/// <param name="Path">The path.</param>
/// <param name="Arguments">The arguments.</param>
/// <param name="Fragment">The fragment.</param>
public sealed record Id(Source Source, Path? Path, Arguments? Arguments = null, Arguments? Fragment = null) : IParsable<Id>
{
    /// <summary>
    /// Parses the specified input string into an instance of the <see cref="Id"/> type.
    /// </summary>
    /// <param name="s">The string representation of the argument to be parsed. This value must be a valid format for the <see cref="Id"/>> type.</param>
    /// <param name="provider">The format provider.</param>
    /// <returns>An instance of ValueId that represents the parsed value from the input string.</returns>
    /// <exception cref="FormatException">Thrown if the input string is not in a valid format for the <see cref="Id"/>> type.</exception>
    public static Id Parse(string s, IFormatProvider? provider)
    {
        if (TryParse(s, provider, out var result))
        {
            return result;
        }

        throw new FormatException($"The string: {s} is not a valid {nameof(Id)}");
    }

    /// <summary>
    /// Tries to parse the specified input string into an instance of the <see cref="Id"/> type.
    /// </summary>
    /// <param name="s">The string representation of the argument to be parsed. This value must be a valid format for the <see cref="Id"/>> type.</param>
    /// <param name="provider">The format provider.</param>
    /// <param name="result">The result.</param>
    /// <returns><c>true</c> if parsing was successful, otherwise <c>false</c>.</returns>
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, [MaybeNullWhen(false)] out Id result)
    {
        return IdRouteParser.ParseId(s, provider).TryGet(out result, out _);
    }

    /// <summary>
    /// Gets an <see cref="Id"/> from the path, query and fragment of the specified uri, like <c>https://host/order?OrderId=42#Tab=2</c>.
    /// The scheme and the host are ignored, and so is a slash at the end of the path.
    /// </summary>
    /// <param name="uri">The uri.</param>
    /// <param name="formatProvider">The format provider.</param>
    /// <returns>A new <see cref="Id"/>.</returns>
    public static R<Id, IIdError> From(Uri uri, IFormatProvider? formatProvider = null)
    {
        return IdRouteParser.ParseId(UriText.GetIdText(uri), formatProvider);
    }

    /// <summary>
    /// Gets an <see cref="Id"/> from the specified source and expression.
    /// </summary>
    /// <typeparam name="TSource">The source type.</typeparam>
    /// <param name="targetExpression">The target expression.</param>
    /// <param name="formatProvider">The format provider used for the <see cref="IFormattable"/> arguments in the expression. <c>null</c> uses the invariant culture.</param>
    /// <returns>A new <see cref="Id"/>.</returns>
    public static Id From<TSource>(Expression<Action<TSource>> targetExpression, IFormatProvider? formatProvider = null)
    {
        var (source, path, arguments) = ExpressionEvaluator.From(targetExpression, formatProvider);
        return new Id(source, path, arguments);
    }

    /// <summary>
    /// Gets an <see cref="Id"/> from the specified source and expression.
    /// </summary>
    /// <typeparam name="TSource">The source type.</typeparam>
    /// <param name="targetExpression">The target expression.</param>
    /// <param name="formatProvider">The format provider used for the <see cref="IFormattable"/> arguments in the expression. <c>null</c> uses the invariant culture.</param>
    /// <returns>A new <see cref="Id"/>.</returns>
    public static Id From<TSource>(Expression<Func<TSource, object>> targetExpression, IFormatProvider? formatProvider = null)
    {
        var target = ExpressionEvaluator.From(targetExpression, formatProvider);
        return new Id(target.Source, target.Path);
    }

    /// <summary>
    /// Gets an <see cref="Id"/> from the specified source and expression.
    /// </summary>
    /// <typeparam name="TSource">The source type.</typeparam>
    /// <param name="targetExpression">The target expression.</param>
    /// <param name="value">The value.</param>
    /// <param name="formatProvider">The format provider used for the <see cref="IFormattable"/> arguments in the expression. <c>null</c> uses the invariant culture.</param>
    /// <returns>A new <see cref="Id"/>.</returns>
    public static Id From<TSource>(Expression<Action<TSource>> targetExpression, IIdentifiable<InstanceId> value, IFormatProvider? formatProvider = null)
    {
        var (source, path, valueId) = ExpressionEvaluator.From(targetExpression, formatProvider, new ValueId(null, new LiteralValue(value.Id.Number.ToString())));
        return new Id(source, path, valueId, null);
    }

    /// <summary>
    /// Gets an <see cref="Id"/> from the specified source and expression.
    /// </summary>
    /// <typeparam name="TSource">The source type.</typeparam>
    /// <param name="targetExpression">The target expression.</param>
    /// <param name="value">The value.</param>
    /// <param name="formatProvider">The format provider used for the <see cref="IFormattable"/> arguments in the expression. <c>null</c> uses the invariant culture.</param>
    /// <returns>A new <see cref="Id"/>.</returns>
    public static Id From<TSource>(Expression<Func<TSource, object>> targetExpression, IIdentifiable<InstanceId> value, IFormatProvider? formatProvider = null)
    {
        var target = ExpressionEvaluator.From(targetExpression, formatProvider, new ValueId(null, new LiteralValue(value.Id.Number.ToString())));
        return new Id(target.Source, target.Path, target.Arguments);
    }

    /// <summary>
    /// Gets an <see cref="Id"/> from the specified source and expression.
    /// </summary>
    /// <typeparam name="TSource">The source type.</typeparam>
    /// <param name="targetExpression">The target expression.</param>
    /// <param name="value">The value.</param>
    /// <param name="formatProvider">The format provider used for the <see cref="IFormattable"/> arguments in the expression and for a <paramref name="value"/> that implements <see cref="IValueIdentifiable.GetId(ValueIdOptions)"/>. <c>null</c> uses the invariant culture.</param>
    /// <returns>A new <see cref="Id"/>.</returns>
    public static Id From<TSource>(Expression<Action<TSource>> targetExpression, IIdentifiable<ValueId> value, IFormatProvider? formatProvider = null)
    {
        var (source, path, valueId) = ExpressionEvaluator.From(targetExpression, formatProvider, ValueConverter.GetId(value, new ValueIdOptions(formatProvider ?? CultureInfo.InvariantCulture)));
        return new Id(source, path, valueId);
    }

    /// <summary>
    /// Gets an <see cref="Id"/> from the specified source and expression.
    /// </summary>
    /// <typeparam name="TSource">The source type.</typeparam>
    /// <param name="targetExpression">The target expression.</param>
    /// <param name="value">The value.</param>
    /// <param name="formatProvider">The format provider used for the <see cref="IFormattable"/> arguments in the expression and for a <paramref name="value"/> that implements <see cref="IValueIdentifiable.GetId(ValueIdOptions)"/>. <c>null</c> uses the invariant culture.</param>
    /// <returns>A new <see cref="Id"/>.</returns>
    public static Id From<TSource>(Expression<Func<TSource, object>> targetExpression, IIdentifiable<ValueId> value, IFormatProvider? formatProvider = null)
    {
        var target = ExpressionEvaluator.From(targetExpression, formatProvider, ValueConverter.GetId(value, new ValueIdOptions(formatProvider ?? CultureInfo.InvariantCulture)));
        return new Id(target.Source, target.Path, target.Arguments);
    }

    /// <summary>
    /// Indicates an argument placeholder.
    /// </summary>
    /// <typeparam name="TArgument">The argument type.</typeparam>
    /// <returns>The default value.</returns>
    public static TArgument Argument<TArgument>()
    {
        return default!;
    }

    /// <summary>
    /// Creates an Uri from this <see cref="Id"/>.
    /// The uri is relative, like <c>/order?OrderId=42</c>.
    /// </summary>
    /// <returns>A new <see cref="Uri"/>.</returns>
    public Uri ToUri()
    {
        return this.ToUriWithScheme(null);
    }

    /// <summary>
    /// Creates an Uri from this <see cref="Id"/>.
    /// </summary>
    /// <param name="scheme">The scheme.</param>
    /// <returns>A new <see cref="Uri"/>.</returns>
    public Uri ToUriWithScheme(string? scheme)
    {
        return this.ToUri(scheme, null, null, 0);
    }

    /// <summary>
    /// Creates an Uri from this <see cref="Id"/>.
    /// The scheme is <c>https</c>.
    /// </summary>
    /// <param name="host">The host.</param>
    /// <returns>A new <see cref="Uri"/>.</returns>
    public Uri ToUriWithHost(string? host)
    {
        return this.ToUri(null, null, host, 0);
    }

    /// <summary>
    /// Create an Uri from this <see cref="Id"/>.
    /// The scheme is <c>https</c>.
    /// </summary>
    /// <param name="host">The host.</param>
    /// <param name="port">The port.</param>
    /// <returns>A new <see cref="Uri"/>.</returns>
    public Uri ToUri(string? host, int port)
    {
        return this.ToUri(null, null, host, port);
    }

    /// <summary>
    /// Create an Uri from this <see cref="Id"/>.
    /// </summary>
    /// <param name="scheme">The scheme.</param>
    /// <param name="host">The host.</param>
    /// <returns>A new <see cref="Uri"/>.</returns>
    public Uri ToUri(string? scheme, string? host)
    {
        return this.ToUri(scheme, null, host, 0);
    }

    /// <summary>
    /// Create an Uri from this <see cref="Id"/>.
    /// </summary>
    /// <param name="scheme">The scheme.</param>
    /// <param name="host">The host.</param>
    /// <param name="port">The port.</param>
    /// <returns>A new <see cref="Uri"/>.</returns>
    public Uri ToUri(string? scheme, string? host, int port)
    {
        return this.ToUri(scheme, null, host, port);
    }

    /// <summary>
    /// Create an Uri from this <see cref="Id"/>.
    /// Without a scheme and a host the uri is relative, without only a scheme it is <c>https</c>.
    /// </summary>
    /// <param name="scheme">The scheme.</param>
    /// <param name="userInfo">The user info.</param>
    /// <param name="host">The host.</param>
    /// <param name="port">The port, 0 leaves it out.</param>
    /// <returns>A new <see cref="Uri"/>.</returns>
    public Uri ToUri(string? scheme, string? userInfo, string? host, int port)
    {
        return UriText.Create(scheme, userInfo, host, port, [this]);
    }

    /// <summary>
    /// Appends this <see cref="Id"/> to the specified <see cref="StringBuilder"/>.
    /// </summary>
    /// <param name="stringBuilder">The string builder.</param>
    public void AppendInto(StringBuilder stringBuilder)
    {
        this.AppendInto(stringBuilder, Grammar.FragmentSeparator);
    }

    /// <summary>
    /// Creates a string representation of the <see cref="Id"/>.
    /// </summary>
    /// <returns>A string.</returns>
    public override string ToString()
    {
        var stringBuilder = new StringBuilder();
        this.AppendInto(stringBuilder);
        return stringBuilder.ToString();
    }

    /// <summary>
    /// Tries to get the source type.
    /// </summary>
    /// <returns>A result containing the source type if successful.</returns>
    [RequiresUnreferencedCode(TrimmingMessages.ResolvesTypesByName)]
    public R<Type> TryGetSourceType()
    {
        return this.Source.TryGetType();
    }

    /// <summary>
    /// Tries to get the result type.
    /// </summary>
    /// <param name="formatProvider">The format provider the values were written with, used to find the matching overload. <c>null</c> uses the invariant culture.</param>
    /// <returns>A result containing the result type if successful.</returns>
    [RequiresUnreferencedCode(TrimmingMessages.ResolvesTypesByName)]
    public R<Type> TryGetResultType(IFormatProvider? formatProvider = null)
    {
        return TargetEvaluator.GetResultType(this.Source, this.Path, formatProvider);
    }

    /// <summary>
    /// Tries to get the input types.
    /// </summary>
    /// <param name="formatProvider">The format provider the values were written with, used to find the matching overload. <c>null</c> uses the invariant culture.</param>
    /// <returns>A result containing the input types if successful.</returns>
    [RequiresUnreferencedCode(TrimmingMessages.ResolvesTypesByName)]
    public R<IReadOnlyList<Type>> TryGetInputTypes(IFormatProvider? formatProvider = null)
    {
        return TargetEvaluator.GetInputTypes(this.Source, this.Path, this.Arguments, formatProvider);
    }

    /// <summary>
    /// Tries to get the target containing type.
    /// </summary>
    /// <param name="formatProvider">The format provider the values were written with, used to find the matching overload. <c>null</c> uses the invariant culture.</param>
    /// <returns>A result containing the containing type if successful.</returns>
    [RequiresUnreferencedCode(TrimmingMessages.ResolvesTypesByName)]
    public R<Type> TryGetTargetContainingType(IFormatProvider? formatProvider = null)
    {
        return TargetEvaluator.GetDeclaringType(this.Source, this.Path, formatProvider);
    }

    internal void AppendInto(StringBuilder stringBuilder, char fragmentSeparator)
    {
        this.Source.AppendInto(stringBuilder);
        if (this.Path.HasValue)
        {
            stringBuilder.Append(Path.Separator);
            this.Path.AppendInto(stringBuilder);
        }

        if (this.Arguments.HasValue)
        {
            stringBuilder.Append(Grammar.ArgumentsSeparator);
            this.Arguments.AppendInto(stringBuilder, new AppendOptions(true));
        }

        if (this.Fragment.HasValue)
        {
            stringBuilder.Append(fragmentSeparator);
            this.Fragment.AppendInto(stringBuilder, new AppendOptions(true));
        }
    }
}