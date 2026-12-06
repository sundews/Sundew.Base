// --------------------------------------------------------------------------------------------------------------------
// <copyright file="MultiLockResult.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Threading;

using System;
using System.Threading;

/// <summary>
/// The result of trying to acquire a set of keys of a <see cref="MultiLock{TKey}"/>, which tells whether the set was acquired and releases the keys when it is disposed.
/// </summary>
/// <seealso cref="IDisposable" />
public sealed class MultiLockResult : IDisposable
{
    private readonly IDisposable? hold;
    private volatile bool isConfirmed;
    private int isDisposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="MultiLockResult"/> class.
    /// </summary>
    /// <param name="hold">What holds the keys, or <c>null</c> when the set was not acquired.</param>
    internal MultiLockResult(IDisposable? hold)
    {
        this.hold = hold;
    }

    /// <summary>
    /// Performs an implicit conversion from <see cref="MultiLockResult"/> to <see cref="bool"/>.
    /// </summary>
    /// <param name="multiLockResult">The result.</param>
    /// <returns>
    /// The result of the conversion.
    /// </returns>
    public static implicit operator bool(MultiLockResult multiLockResult)
    {
        return multiLockResult.Check();
    }

    /// <summary>
    /// Checks whether the set was acquired.
    /// </summary>
    /// <returns>
    ///   <c>true</c> if the set was acquired; otherwise, <c>false</c>.
    /// </returns>
    public bool Check()
    {
        this.isConfirmed = true;
        return this.hold != null;
    }

    /// <summary>
    /// Releases the keys if the set was acquired. Disposing more than once has no effect.
    /// </summary>
    /// <exception cref="LockNotConfirmedException">Thrown if the user forgot to call Check().</exception>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this.isDisposed, 1) != 0)
        {
            return;
        }

        this.hold?.Dispose();
        if (!this.isConfirmed)
        {
            throw new LockNotConfirmedException();
        }
    }
}
