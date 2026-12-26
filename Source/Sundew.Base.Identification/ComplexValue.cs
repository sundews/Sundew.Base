// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ComplexValue.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Identification;

using System.Text;
using Sundew.Base.Collections.Immutable;
using Sundew.Base.Identification.Parsing;
using Sundew.Base.Text;

/// <summary>
/// Represents arguments for an <see cref="Id"/>.
/// </summary>
/// <param name="Items">The value ids.</param>
public sealed partial record ComplexValue(ValueArray<Argument> Items) : IValue
{
    /// <summary>
    /// Appends this <see cref="ComplexValue"/> to the specified <see cref="StringBuilder"/>.
    /// </summary>
    /// <param name="stringBuilder">The string builder.</param>
    /// <param name="appendOptions">The append options.</param>
    public void AppendInto(StringBuilder stringBuilder, AppendOptions appendOptions)
    {
        // The group is also written for an object without values, as nothing at all would be read as an empty string.
        stringBuilder.If(!appendOptions.IsRoot, builder => builder.Append(Grammar.GroupStart));
        stringBuilder.AppendItems(this.Items, (stringBuilder, arg) => arg.AppendInto(stringBuilder, appendOptions with { IsRoot = false }), Grammar.ArgumentSeparator);
        stringBuilder.If(!appendOptions.IsRoot, builder => builder.Append(Grammar.GroupEnd));
    }

    /// <summary>
    /// Creates a string representation of the <see cref="ComplexValue"/>.
    /// </summary>
    /// <returns>A string.</returns>
    public override string ToString()
    {
        var stringBuilder = new StringBuilder();
        this.AppendInto(stringBuilder, new AppendOptions(true));
        return stringBuilder.ToString();
    }
}