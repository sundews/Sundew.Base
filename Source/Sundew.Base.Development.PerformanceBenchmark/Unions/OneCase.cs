// ----------------------------------------------------------------------------------------------------------------------
// <copyright file="OneCase.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// ----------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.PerformanceBenchmark.Unions;

/// <summary>The single-item case, shared by the keyword union and the struct union.</summary>
/// <param name="Item">The item.</param>
public readonly record struct OneCase(int Item);
