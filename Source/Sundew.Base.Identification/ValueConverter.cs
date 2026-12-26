// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ValueConverter.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Identification;

using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// Converts values to <see cref="ValueId"/>s, for both <see cref="ValueIdBuilder"/> and <see cref="ExpressionEvaluator"/>.
/// </summary>
internal static class ValueConverter
{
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
                return new ValueId(null, new ArrayValue(enumerable.Cast<object?>().Select(x => x as ValueId ?? ToValueId(x, itemType, options, getMetadata)).ToArray().ToValueArray()));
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
}
