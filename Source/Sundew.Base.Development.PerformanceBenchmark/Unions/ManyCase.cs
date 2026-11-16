// ----------------------------------------------------------------------------------------------------------------------
// <copyright file="ManyCase.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// ----------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.PerformanceBenchmark.Unions;

/// <summary>The multi-item case, shared by the keyword union and the struct union.</summary>
/// <param name="Items">The items.</param>
public readonly record struct ManyCase(int[] Items);
