// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ValueIdBuilder.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Identification;

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Sundew.Base.Collections.Immutable;
using Sundew.Base.Collections.Linq;

/// <summary>
/// Builder for constructing <see cref="ComplexValue"/> for dynamic construction of identifiers.
/// </summary>
public sealed class ValueIdBuilder
{
    private readonly List<Argument> values = new();
    private readonly Type type;

    /// <summary>
    /// Initializes a new instance of the <see cref="ValueIdBuilder"/> class with the default <see cref="ValueIdOptions"/>.
    /// </summary>
    /// <param name="type">The type whose value is built, written as metadata.</param>
    public ValueIdBuilder(Type type)
        : this(type, default)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ValueIdBuilder"/> class.
    /// </summary>
    /// <param name="type">The type whose value is built, written as metadata unless <see cref="ValueIdOptions.OmitTypeMetadata"/> is set.</param>
    /// <param name="options">The options.</param>
    public ValueIdBuilder(Type type, ValueIdOptions options)
    {
        this.type = type;
        this.Options = options;
    }

    /// <summary>
    /// Gets the options this builder was created with, so the values of nested builders can be built the same way.
    /// </summary>
    public ValueIdOptions Options { get; }

    /// <summary>
    /// Adds a value to the builder for dynamic construction of identifiers.
    /// An <see cref="IFormattable"/> value is formatted with <see cref="ValueIdOptions.FormatProvider"/>,
    /// and an <see cref="IValueIdentifiable{TValue}"/> value is built with <see cref="IValueIdentifiable.GetId(ValueIdOptions)"/> and these <see cref="Options"/>.
    /// A list or an array is added as its items (for example <c>Name=[1,2]</c>), each converted the same way. Read it with <see cref="ValueId.GetScalars{TValue}"/> or <see cref="ValueId.GetValues{TValue}"/>.
    /// </summary>
    /// <typeparam name="TValue">The type of the value.</typeparam>
    /// <param name="value">The value to be added to the builder. This can be any object representing an identifier component.</param>
    /// <param name="name">The name of the value being added.</param>
    /// <returns>The current instance of the builder, enabling method chaining.</returns>
    public ValueIdBuilder Add<TValue>(TValue? value, [CallerArgumentExpression(nameof(value))] string? name = null)
    {
        name = GetName(name);
        this.values.Add(new Argument(name, ValueConverter.ToValueId(value, typeof(TValue), this.Options, this.GetMetadata)));
        return this;
    }

    /// <summary>
    /// Adds a <see cref="ValueId"/> as a nested value, so its value becomes a named branch (for example <c>Name=(X=1&amp;Y=2)</c>) instead of a scalar string.
    /// The <see cref="ValueId"/> is added as given, including its metadata.
    /// </summary>
    /// <param name="valueId">The value id to nest, <c>null</c> adds a null literal.</param>
    /// <param name="name">The name of the value being added.</param>
    /// <returns>The current instance of the builder, enabling method chaining.</returns>
    public ValueIdBuilder Add(ValueId? valueId, [CallerArgumentExpression(nameof(valueId))] string? name = null)
    {
        name = GetName(name);
        this.values.Add(new Argument(name, valueId ?? new ValueId(null, new LiteralValue(LiteralValue.Null))));
        return this;
    }

    /// <summary>
    /// Builds the <see cref="ComplexValue"/> instance based on the values added to the builder. Each value is converted to an <see cref="ValueId"/> with its name and string representation of the value. The resulting <see cref="ComplexValue"/>.
    /// </summary>
    /// <returns>A new <see cref="ComplexValue"/>.</returns>
    public ValueId Build()
    {
        var cardinality = this.values.ByCardinality();
        var metadata = this.Options.OmitTypeMetadata ? null : Source.FromType(this.type).ToString();
        const string @null = "null";
        return cardinality switch
        {
            Empty<Argument> empty => new ValueId(metadata, new LiteralValue(@null)),
            Multiple<Argument> valueIds => new ValueId(metadata, new ComplexValue(valueIds.Items.ToValueArray())),
            Single<Argument> single => new ValueId(metadata, new ComplexValue(new[] { single.Item }.ToValueArray())),
        };
    }

    private static string GetName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            throw new NotSupportedException($"{nameof(name)} should be filled by compiler!");
        }

        if (char.IsLower(name[0]))
        {
            var dotIndex = name.IndexOf('.');
            if (dotIndex > -1)
            {
                name = name.Substring(dotIndex + 1);
            }
        }

        return name;
    }

    private static bool IsKnownType(Type type, Type knownType)
    {
        return type == knownType || type.IsValueType;
    }

    private string? GetMetadata(object? value, Type knownType)
    {
        if (value == null || this.Options.OmitTypeMetadata || IsKnownType(value.GetType(), knownType))
        {
            return null;
        }

        return Source.FromType(value.GetType()).ToString();
    }
}
