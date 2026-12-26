// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ValueConverter.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Identification;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// Converts values to <see cref="ValueId"/>s, for both <see cref="ValueIdBuilder"/> and <see cref="ExpressionEvaluator"/>.
/// </summary>
internal static class ValueConverter
{
    /// <summary>The name of the key of a dictionary entry.</summary>
    public const string EntryKey = nameof(KeyValuePair<,>.Key);

    /// <summary>The name of the value of a dictionary entry.</summary>
    public const string EntryValue = nameof(KeyValuePair<,>.Value);

    /// <summary>
    /// Gets the metadata for a value.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="knownType">The type the value is declared as.</param>
    /// <returns>The metadata, or <c>null</c> if none should be written.</returns>
    public delegate string? GetMetadata(object? value, Type knownType);

    /// <summary>
    /// Converts the value to a <see cref="ValueId"/>.
    /// A list is converted to its items and gets no metadata itself, as the type of a list is an implementation detail.
    /// A dictionary is a list of entries with a key and a value.
    /// An item that is a <see cref="ValueId"/> already is used as given.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="knownType">The type the value is declared as.</param>
    /// <param name="options">The options.</param>
    /// <param name="getMetadata">Gets the metadata.</param>
    /// <returns>The value id.</returns>
    public static ValueId ToValueId(object? value, Type knownType, ValueIdOptions options, GetMetadata getMetadata)
    {
        IValue result;
        switch (value)
        {
            case null:
                result = new LiteralValue(LiteralValue.Null);
                break;
            case IIdentifiable<ValueId> valueIdentifiable:
                result = GetId(valueIdentifiable, options)!.Value;
                break;
            case IIdentifiable<InstanceId> instanceIdentifiable:
                result = new LiteralValue(instanceIdentifiable.Id.Number.ToString(CultureInfo.InvariantCulture));
                break;
            case string text:
                result = new ScalarValue(text);
                break;
            case IFormattable formattable:
                result = new ScalarValue(formattable.ToString(null, options.FormatProvider));
                break;
            case IEnumerable enumerable:
                var itemType = GetItemType(knownType) ?? GetItemType(value.GetType()) ?? typeof(object);
                return new ValueId(null, new ArrayValue(enumerable.Cast<object?>().Select(x => ToItem(x, itemType, options, getMetadata)).ToArray().ToValueArray()));
            case DictionaryEntry entry:
                result = ToEntry(entry.Key, typeof(object), entry.Value, typeof(object), options, getMetadata);
                break;
            case not null when GetEntryTypes(value.GetType()) is var (keyType, valueType) && GetEntry(value) is var (key, entryValue):
                result = ToEntry(key, keyType, entryValue, valueType, options, getMetadata);
                break;
            default:
                result = new ScalarValue(value.ToString() ?? string.Empty);
                break;
        }

        return new ValueId(getMetadata(value, knownType), result);
    }

    /// <summary>
    /// Gets the id of the specified value, built with the options if the value supports it.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="options">The options.</param>
    /// <returns>The value id.</returns>
    public static ValueId? GetId(IIdentifiable<ValueId>? value, ValueIdOptions options)
    {
        return value is IValueIdentifiable valueIdentifiable ? valueIdentifiable.GetId(options) : value?.Id;
    }

    /// <summary>
    /// Determines whether the specified type is written as a list.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns><c>true</c> if the type is a list, otherwise <c>false</c>.</returns>
    public static bool IsList(Type type)
    {
        return type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type);
    }

    /// <summary>
    /// Gets the item type of an array or a generic list. Looking at the type arguments, instead of the implemented interfaces, also works in trimmed apps.
    /// </summary>
    /// <param name="listType">The list type.</param>
    /// <returns>The item type, or <c>null</c> if the type does not tell.</returns>
    public static Type? GetItemType(Type listType)
    {
        if (listType.IsArray)
        {
            return listType.GetElementType();
        }

        return IsList(listType) && listType.IsGenericType && listType.GetGenericArguments() is [var itemType] ? itemType : null;
    }

    /// <summary>
    /// Gets the types of the key and the value of a dictionary or a <see cref="KeyValuePair{TKey,TValue}"/>.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The types, or <c>null</c> if the type is neither.</returns>
    public static (Type KeyType, Type ValueType)? GetEntryTypes(Type type)
    {
        var hasEntries = type.IsGenericType && (IsList(type) || type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>));
        return hasEntries && type.GetGenericArguments() is [var keyType, var valueType] ? (keyType, valueType) : null;
    }

    private static ComplexValue ToEntry(object? key, Type keyType, object? value, Type valueType, ValueIdOptions options, GetMetadata getMetadata)
    {
        return new ComplexValue(new[]
        {
            new Argument(EntryKey, ToItem(key, keyType, options, getMetadata)),
            new Argument(EntryValue, ToItem(value, valueType, options, getMetadata)),
        }.ToValueArray());
    }

    private static ValueId ToItem(object? value, Type knownType, ValueIdOptions options, GetMetadata getMetadata)
    {
        return value as ValueId ?? ToValueId(value, knownType, options, getMetadata);
    }

    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicProperties, typeof(KeyValuePair<,>))]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "The type is always a KeyValuePair, whose properties are kept by the DynamicDependency.")]
    private static (object? Key, object? Value) GetEntry(object keyValuePair)
    {
        var type = keyValuePair.GetType();
        return (type.GetProperty(EntryKey)!.GetValue(keyValuePair), type.GetProperty(EntryValue)!.GetValue(keyValuePair));
    }
}
