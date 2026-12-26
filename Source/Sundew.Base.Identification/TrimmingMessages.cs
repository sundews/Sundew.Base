// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TrimmingMessages.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Identification;

/// <summary>
/// The messages of the trimming and NativeAOT annotations in this library.
/// </summary>
internal static class TrimmingMessages
{
    /// <summary>
    /// The message for members that resolve types from their names.
    /// </summary>
    public const string ResolvesTypesByName = "Resolves types and their members from names with reflection, which trimming and NativeAOT cannot follow: the type or its members may have been removed.";
}
