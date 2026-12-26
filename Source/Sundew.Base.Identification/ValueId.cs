// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ValueId.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Identification;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Sundew.Base.Identification.Parsing;

/// <summary>
/// Represents a value id for an <see cref="Id"/> argument.
/// </summary>
/// <param name="Metadata">The metadata.</param>
/// <param name="Value">The value.</param>
public sealed record ValueId(string? Metadata, IValue Value)
{
    /// <summary>
    /// Creates an <see cref="ComplexValue"/> from the specified builder func.
    /// </summary>
    /// <typeparam name="TValue">The type of the value.</typeparam>
    /// <param name="value">The value.</param>
    /// <param name="valueIdFunc">The value id func.</param>
    /// <returns>A new <see cref="ComplexValue"/>.</returns>
    public static ValueId From<TValue>(TValue value, Action<TValue, ValueIdBuilder> valueIdFunc)
    {
        return From(value, default, valueIdFunc);
    }

    /// <summary>
    /// Creates an <see cref="ComplexValue"/> from the specified builder func, formatting values and writing metadata as the options say.
    /// </summary>
    /// <typeparam name="TValue">The type of the value.</typeparam>
    /// <param name="value">The value.</param>
    /// <param name="options">The options, for example <see cref="ValueIdOptions.Invariant"/> for text that reads back the same under any culture.</param>
    /// <param name="valueIdFunc">The value id func.</param>
    /// <returns>A new <see cref="ComplexValue"/>.</returns>
    public static ValueId From<TValue>(TValue value, ValueIdOptions options, Action<TValue, ValueIdBuilder> valueIdFunc)
    {
        var valueIdBuilder = new ValueIdBuilder(value?.GetType() ?? typeof(TValue), options);
        valueIdFunc(value, valueIdBuilder);
        return valueIdBuilder.Build();
    }

    /// <summary>
    /// Parses the specified input string into an instance of the <see cref="ValueId"/> type.
    /// </summary>
    /// <param name="inputArg">The string representation of the argument to be parsed. This value must be a valid format for the <see cref="ValueId"/>> type.</param>
    /// <param name="provider">The format provider.</param>
    /// <returns>An instance of ValueId that represents the parsed value from the input string.</returns>
    /// <exception cref="FormatException">Thrown if the input string is not in a valid format for the <see cref="ValueId"/>> type.</exception>
    public static ValueId Parse(string inputArg, IFormatProvider? provider)
    {
        if (TryParse(inputArg, provider, out var result))
        {
            return result;
        }

        throw new FormatException($"The string: {inputArg} is not a valid {nameof(ValueId)}.");
    }

    /// <summary>
    /// Tries to parse the specified input string into an instance of the <see cref="ValueId"/>> type.
    /// </summary>
    /// <param name="inputArg">The string representation of the argument to be parsed. This value must be a valid format for the <see cref="ValueId"/>> type.</param>
    /// <param name="formatProvider">The format provider.</param>
    /// <param name="result">The result.</param>
    /// <returns><c>true</c> if parsing was successful, otherwise <c>false</c>.</returns>
    public static bool TryParse([NotNullWhen(true)] string? inputArg, IFormatProvider? formatProvider, [MaybeNullWhen(false)] out ValueId result)
    {
        var valueIdResult = IdRouteParser.ParseValueId(inputArg, formatProvider);
        result = valueIdResult.Value;
        return valueIdResult.IsSuccess;
    }

    /// <summary>
    /// Gets the type of the source.
    /// </summary>
    /// <returns>A result containing the type is successful.</returns>
    [RequiresUnreferencedCode(TrimmingMessages.ResolvesTypesByName)]
    public R<Type> TryGetType()
    {
        if (Source.TryParse(this.Metadata, CultureInfo.InvariantCulture, out var source))
        {
            return source.TryGetType();
        }

        return R.Error();
    }

    /// <summary>
    /// Creates a string representation of the <see cref="ComplexValue"/>.
    /// </summary>
    /// <returns>A string.</returns>
    public override string ToString()
    {
        var stringBuilder = new StringBuilder();
        this.AppendInto(stringBuilder, new AppendOptions(true), false);
        return stringBuilder.ToString();
    }

    /// <summary>
    /// Appends this <see cref="ComplexValue"/> to the specified <see cref="StringBuilder"/>.
    /// </summary>
    /// <param name="stringBuilder">The string builder.</param>
    /// <param name="appendOptions">The append options.</param>
    /// <param name="requiresKeySeparation">Indicates whether the value id has a name.</param>
    public void AppendInto(StringBuilder stringBuilder, AppendOptions appendOptions, bool requiresKeySeparation)
    {
        bool TryAppendMetadata()
        {
            if (!string.IsNullOrEmpty(this.Metadata))
            {
                stringBuilder.Append(Grammar.NameMetadataSeparator);
                stringBuilder.Append(this.Metadata);
                return true;
            }

            return false;
        }

        if (TryAppendMetadata() || requiresKeySeparation)
        {
            stringBuilder.Append(Grammar.KeyValueSeparator);
        }

        this.Value.AppendInto(stringBuilder, appendOptions with { IsRoot = false });
    }

    /// <summary>
    /// Converts the specified initial value to a value of the specified type, using the current instance as context.
    /// </summary>
    /// <typeparam name="TValue">The type of the value to convert. Must implement the <see cref="IIdentifiable{TValue}"/> interface.</typeparam>
    /// <param name="defaultValue">The default value to be converted. Must be of type TValue.</param>
    /// <param name="formatProvider">The format provider.</param>
    /// <returns>A value of type TValue that is derived from the initial value and the current instance.</returns>
    public TValue ToValue<TValue>(TValue defaultValue, IFormatProvider formatProvider)
        where TValue : IValueIdentifiable<TValue>
    {
        return TValue.From(defaultValue, this, formatProvider);
    }

    /// <summary>
    /// Converts the specified initial value to a value of the specified type, using the current instance as context and the invariant culture.
    /// </summary>
    /// <typeparam name="TValue">The type of the value to convert. Must implement the <see cref="IIdentifiable{TValue}"/> interface.</typeparam>
    /// <param name="defaultValue">The default value to be converted. Must be of type TValue.</param>
    /// <returns>A value of type TValue that is derived from the initial value and the current instance.</returns>
    public TValue ToValue<TValue>(TValue defaultValue)
        where TValue : IValueIdentifiable<TValue>
    {
        return TValue.From(defaultValue, this, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Gets the value from the arguments.
    /// </summary>
    /// <typeparam name="TValue">The type of the value.</typeparam>
    /// <param name="defaultValue">The default value.</param>
    /// <param name="formatProvider">The format provider, <c>null</c> uses the invariant culture.</param>
    /// <param name="referenceName">The argument name.</param>
    /// <returns>The retrieved value or the default value.</returns>
    public TValue GetScalar<TValue>(TValue defaultValue, IFormatProvider? formatProvider, [CallerArgumentExpression(nameof(defaultValue))] string? referenceName = null)
        where TValue : IParsable<TValue>
    {
        if (!referenceName.HasValue)
        {
            throw new NotSupportedException("ReferenceName should be filled by compiler.");
        }

        if (this.Value is not ComplexValue complexValue)
        {
            return defaultValue;
        }

        var argument = FindArgument(complexValue, referenceName);
        if (argument.HasValue)
        {
            if (IsNull(argument.ValueId))
            {
                return defaultValue;
            }

            return ParseScalar<TValue>(argument.ValueId, formatProvider);
        }

        return defaultValue;
    }

    /// <summary>
    /// Gets the value from the arguments.
    /// </summary>
    /// <typeparam name="TValue">The type of the value.</typeparam>
    /// <param name="defaultValue">The default value.</param>
    /// <param name="formatProvider">The format provider, <c>null</c> uses the invariant culture.</param>
    /// <param name="referenceName">The argument name.</param>
    /// <returns>The retrieved value or the default value.</returns>
    public TValue GetValue<TValue>(TValue defaultValue, IFormatProvider? formatProvider, [CallerArgumentExpression(nameof(defaultValue))] string? referenceName = null)
        where TValue : IValueIdentifiable<TValue>
    {
        if (!referenceName.HasValue)
        {
            throw new NotSupportedException("ReferenceName should be filled by compiler.");
        }

        if (this.Value is not ComplexValue complexValue)
        {
            return defaultValue;
        }

        var argument = FindArgument(complexValue, referenceName);
        if (argument.HasValue)
        {
            if (IsNull(argument.ValueId))
            {
                return defaultValue;
            }

            return TValue.From(defaultValue, argument.ValueId, formatProvider ?? CultureInfo.InvariantCulture);
        }

        return defaultValue;
    }

    /// <summary>
    /// Gets a list of scalars from the arguments, such as an array of numbers or strings.
    /// </summary>
    /// <typeparam name="TValue">The type of the items.</typeparam>
    /// <param name="defaultValue">The default value.</param>
    /// <param name="formatProvider">The format provider, <c>null</c> uses the invariant culture.</param>
    /// <param name="referenceName">The argument name.</param>
    /// <returns>The retrieved items, or the default value if there is no list with the name. An item that was <c>null</c> is <c>default</c>.</returns>
    public IReadOnlyList<TValue> GetScalars<TValue>(IReadOnlyList<TValue> defaultValue, IFormatProvider? formatProvider, [CallerArgumentExpression(nameof(defaultValue))] string? referenceName = null)
        where TValue : IParsable<TValue>
    {
        return this.GetItems(defaultValue, referenceName, x => ParseScalar<TValue>(x, formatProvider));
    }

    /// <summary>
    /// Gets a list of values from the arguments, where each item has its own <see cref="ValueId"/>.
    /// </summary>
    /// <typeparam name="TValue">The type of the items.</typeparam>
    /// <param name="defaultValue">The default value.</param>
    /// <param name="initialItem">The initial value each item is created from.</param>
    /// <param name="formatProvider">The format provider, <c>null</c> uses the invariant culture.</param>
    /// <param name="referenceName">The argument name.</param>
    /// <returns>The retrieved items, or the default value if there is no list with the name. An item that was <c>null</c> is <c>default</c>.</returns>
    public IReadOnlyList<TValue> GetValues<TValue>(IReadOnlyList<TValue> defaultValue, TValue initialItem, IFormatProvider? formatProvider, [CallerArgumentExpression(nameof(defaultValue))] string? referenceName = null)
        where TValue : IValueIdentifiable<TValue>
    {
        return this.GetItems(defaultValue, referenceName, x => TValue.From(initialItem, x, formatProvider ?? CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Gets a dictionary of scalars from the arguments. If the default value is a <see cref="Dictionary{TKey,TValue}"/>, its comparer is used for the keys.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="defaultValue">The default value.</param>
    /// <param name="formatProvider">The format provider, <c>null</c> uses the invariant culture.</param>
    /// <param name="referenceName">The argument name.</param>
    /// <returns>The retrieved entries, or the default value if there is no dictionary with the name. A value that was <c>null</c> is <c>default</c>.</returns>
    public IReadOnlyDictionary<TKey, TValue> GetScalarDictionary<TKey, TValue>(IReadOnlyDictionary<TKey, TValue> defaultValue, IFormatProvider? formatProvider, [CallerArgumentExpression(nameof(defaultValue))] string? referenceName = null)
        where TKey : IParsable<TKey>
        where TValue : IParsable<TValue>
    {
        return this.GetEntries(defaultValue, referenceName, formatProvider, x => ParseScalar<TValue>(x, formatProvider));
    }

    /// <summary>
    /// Gets a dictionary from the arguments, where each value has its own <see cref="ValueId"/>. If the default value is a <see cref="Dictionary{TKey,TValue}"/>, its comparer is used for the keys.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="defaultValue">The default value.</param>
    /// <param name="initialValue">The initial value each value is created from.</param>
    /// <param name="formatProvider">The format provider, <c>null</c> uses the invariant culture.</param>
    /// <param name="referenceName">The argument name.</param>
    /// <returns>The retrieved entries, or the default value if there is no dictionary with the name. A value that was <c>null</c> is <c>default</c>.</returns>
    public IReadOnlyDictionary<TKey, TValue> GetValueDictionary<TKey, TValue>(IReadOnlyDictionary<TKey, TValue> defaultValue, TValue initialValue, IFormatProvider? formatProvider, [CallerArgumentExpression(nameof(defaultValue))] string? referenceName = null)
        where TKey : IParsable<TKey>
        where TValue : IValueIdentifiable<TValue>
    {
        return this.GetEntries(defaultValue, referenceName, formatProvider, x => TValue.From(initialValue, x, formatProvider ?? CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Tries to get a nested <see cref="ValueId"/> by name, such as one added with <see cref="ValueIdBuilder.Add(ValueId?, string?)"/>.
    /// A reference name like <c>this.Child</c> also finds <c>Child</c>, as <see cref="GetScalar{TValue}"/> does.
    /// </summary>
    /// <param name="referenceName">The argument name.</param>
    /// <param name="valueId">The nested value id, which may be a null literal.</param>
    /// <returns><c>true</c> if an argument with the name exists, otherwise <c>false</c>.</returns>
    public bool TryGetValueId(string referenceName, [MaybeNullWhen(false)] out ValueId valueId)
    {
        if (this.Value is ComplexValue complexValue)
        {
            var argument = FindArgument(complexValue, referenceName);
            if (argument.HasValue)
            {
                valueId = argument.ValueId;
                return true;
            }
        }

        valueId = null;
        return false;
    }

    private static TValue ParseScalar<TValue>(ValueId valueId, IFormatProvider? formatProvider)
        where TValue : IParsable<TValue>
    {
        return TValue.Parse(GetRawString(valueId.Value), formatProvider ?? CultureInfo.InvariantCulture);
    }

    private static string GetRawString(IValue value)
    {
        return value switch
        {
            ScalarValue scalarValue => scalarValue.Value,
            LiteralValue literalValue => literalValue.Value,
            ComplexValue complexValue => complexValue.ToString(),
            ArrayValue arrayValue => arrayValue.ToString(),
        };
    }

    private static bool IsNull(ValueId valueId)
    {
        return valueId.Value is LiteralValue { Value: LiteralValue.Null };
    }

    private static Argument? FindArgument(ComplexValue complexValue, string referenceName)
    {
        var argument = complexValue.Items.FirstOrDefault(x => x.Name == referenceName);
        if (argument.HasValue)
        {
            return argument;
        }

        var firstDotIndex = referenceName.IndexOf('.');
        var fallback = firstDotIndex > -1
            ? referenceName.Substring(firstDotIndex + 1, referenceName.Length - firstDotIndex - 1)
            : null;
        return complexValue.Items.FirstOrDefault(x => x.Name == fallback);
    }

    private IReadOnlyList<TValue> GetItems<TValue>(IReadOnlyList<TValue> defaultValue, string? referenceName, Func<ValueId, TValue> getItem)
    {
        return this.TryGetArray(referenceName, out var arrayValue)
            ? arrayValue.Items.Select(x => IsNull(x) ? default! : getItem(x)).ToArray()
            : defaultValue;
    }

    private IReadOnlyDictionary<TKey, TValue> GetEntries<TKey, TValue>(IReadOnlyDictionary<TKey, TValue> defaultValue, string? referenceName, IFormatProvider? formatProvider, Func<ValueId, TValue> getValue)
        where TKey : IParsable<TKey>
    {
        if (!this.TryGetArray(referenceName, out var arrayValue))
        {
            return defaultValue;
        }

        var result = new Dictionary<TKey, TValue>(arrayValue.Items.Count, (defaultValue as Dictionary<TKey, TValue>)?.Comparer);
        foreach (var entry in arrayValue.Items)
        {
            if (!entry.TryGetValueId(ValueConverter.EntryKey, out var key) || !entry.TryGetValueId(ValueConverter.EntryValue, out var value))
            {
                throw new FormatException($"The entry: {entry} has no {ValueConverter.EntryKey} or no {ValueConverter.EntryValue}.");
            }

            result[ParseScalar<TKey>(key, formatProvider)] = IsNull(value) ? default! : getValue(value);
        }

        return result;
    }

    private bool TryGetArray(string? referenceName, [NotNullWhen(true)] out ArrayValue? arrayValue)
    {
        if (!referenceName.HasValue)
        {
            throw new NotSupportedException("ReferenceName should be filled by compiler.");
        }

        arrayValue = this.TryGetValueId(referenceName, out var valueId) ? valueId.Value as ArrayValue : null;
        return arrayValue.HasValue;
    }
}