// ----------------------------------------------------------------------------------------------------------------------
// <copyright file="StructCardinality.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// ----------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.PerformanceBenchmark.Unions;

using System.Runtime.CompilerServices;

/// <summary>
/// The same three cases expressed as a hand-written union following the non-boxing access pattern
/// used by <c>Sundew.Base.Collections.Linq.ListCardinality&lt;TItem&gt;</c>: each case lives in its
/// own field with a discriminating tag, and the compiler drives pattern matching through
/// <see cref="HasValue"/> and the <c>TryGetValue</c> overloads instead of through
/// <see cref="Value"/>. Nothing is allocated, at the cost of a larger struct.
/// </summary>
[Union]
public readonly struct StructCardinality : IUnion
{
    private const byte NoneTag = 0;
    private const byte OneTag = 1;
    private const byte ManyTag = 2;

    private static readonly object BoxedNone = default(NoneCase);

    private readonly OneCase one;
    private readonly ManyCase many;
    private readonly byte tag;

    /// <summary>Initializes a new instance of the <see cref="StructCardinality"/> struct.</summary>
    /// <param name="value">The empty case.</param>
    public StructCardinality(NoneCase value)
    {
        this.tag = NoneTag;
    }

    /// <summary>Initializes a new instance of the <see cref="StructCardinality"/> struct.</summary>
    /// <param name="value">The single case.</param>
    public StructCardinality(OneCase value)
    {
        this.one = value;
        this.tag = OneTag;
    }

    /// <summary>Initializes a new instance of the <see cref="StructCardinality"/> struct.</summary>
    /// <param name="value">The multiple case.</param>
    public StructCardinality(ManyCase value)
    {
        this.many = value;
        this.tag = ManyTag;
    }

    /// <summary>Gets the contained case. Reading this boxes; pattern matching does not.</summary>
    public object? Value => this.tag switch
    {
        OneTag => this.one,
        ManyTag => this.many,
        _ => BoxedNone,
    };

    /// <summary>Gets a value indicating whether this instance holds a case. Always <c>true</c>.</summary>
    public bool HasValue => true;

    /// <summary>Tries to get the empty case.</summary>
    /// <param name="value">The empty case.</param>
    /// <returns><c>true</c> if this instance is empty.</returns>
    public bool TryGetValue(out NoneCase value)
    {
        value = default;
        return this.tag == NoneTag;
    }

    /// <summary>Tries to get the single case.</summary>
    /// <param name="value">The single case.</param>
    /// <returns><c>true</c> if this instance holds a single item.</returns>
    public bool TryGetValue(out OneCase value)
    {
        value = this.one;
        return this.tag == OneTag;
    }

    /// <summary>Tries to get the multiple case.</summary>
    /// <param name="value">The multiple case.</param>
    /// <returns><c>true</c> if this instance holds multiple items.</returns>
    public bool TryGetValue(out ManyCase value)
    {
        value = this.many;
        return this.tag == ManyTag;
    }
}
