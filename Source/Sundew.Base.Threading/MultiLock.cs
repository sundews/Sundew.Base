// --------------------------------------------------------------------------------------------------------------------
// <copyright file="MultiLock.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Threading;

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

/// <summary>
/// A <see cref="MultiLock{TKey}"/> for objects, which are told apart by reference: the things to protect are the keys.
/// </summary>
/// <remarks>
/// <para>
/// An object is the same key only as itself, whatever its <see cref="object.Equals(object)"/> says, so that an object can change while it is held.
/// Value types and strings are refused with an <see cref="ArgumentException"/>: a value type is boxed anew by every call and would protect nothing, and strings with the same text can be different objects.
/// Use a <see cref="MultiLock{TKey}"/> of their type to lock by value.
/// </para>
/// <para>
/// Only code that uses the same lock takes part: locking an object here has nothing to do with a <c>lock</c> statement on it or with another lock that it is a key of.
/// An array of reference types that is passed where the keys are expected is taken as the keys, and not as one key.
/// </para>
/// </remarks>
public sealed class MultiLock : MultiLock<object>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MultiLock"/> class.
    /// </summary>
    public MultiLock()
        : base(ReferenceComparer.Instance, true)
    {
    }

    private sealed class ReferenceComparer : IEqualityComparer<object>
    {
        public static ReferenceComparer Instance { get; } = new();

        bool IEqualityComparer<object>.Equals(object? x, object? y)
        {
            return ReferenceEquals(x, y);
        }

        int IEqualityComparer<object>.GetHashCode(object obj)
        {
            return RuntimeHelpers.GetHashCode(obj);
        }
    }
}
