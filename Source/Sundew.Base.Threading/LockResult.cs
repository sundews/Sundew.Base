// --------------------------------------------------------------------------------------------------------------------
// <copyright file="LockResult.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Threading;

using System;
using System.Threading;

/// <summary>
/// The result of trying to acquire an <see cref="AsyncLock"/>, which tells whether the lock was acquired and releases the lock when it is disposed.
/// </summary>
/// <seealso cref="IDisposable" />
public sealed class LockResult : IDisposable
{
    private readonly AsyncLock.Owner? owner;
    private volatile bool isConfirmed;
    private int isDisposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="LockResult"/> class.
    /// </summary>
    /// <param name="owner">The owner that acquired the lock, or <c>null</c> when the lock was not acquired.</param>
    internal LockResult(AsyncLock.Owner? owner)
    {
        this.owner = owner;
    }

    /// <summary>
    /// Performs an implicit conversion from <see cref="LockResult"/> to <see cref="bool"/>.
    /// </summary>
    /// <param name="lockResult">The lock result.</param>
    /// <returns>
    /// The result of the conversion.
    /// </returns>
    public static implicit operator bool(LockResult lockResult)
    {
        return lockResult.Check();
    }

    /// <summary>
    /// Checks whether this instance has the lock.
    /// </summary>
    /// <returns>
    ///   <c>true</c> if this instance has lock; otherwise, <c>false</c>.
    /// </returns>
    public bool Check()
    {
        this.isConfirmed = true;
        return this.owner != null;
    }

    /// <summary>
    /// Releases the lock if this instance has it. Disposing more than once has no effect.
    /// </summary>
    /// <exception cref="LockNotConfirmedException">Thrown if the user forgot to call Check().</exception>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this.isDisposed, 1) != 0)
        {
            return;
        }

        this.owner?.Exit();
        if (!this.isConfirmed)
        {
            throw new LockNotConfirmedException();
        }
    }
}
