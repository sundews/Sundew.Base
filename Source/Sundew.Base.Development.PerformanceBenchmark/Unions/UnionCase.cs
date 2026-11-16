// ----------------------------------------------------------------------------------------------------------------------
// <copyright file="UnionCase.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// ----------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.PerformanceBenchmark.Unions;

/// <summary>Identifies which case a benchmark should exercise.</summary>
public enum UnionCase
{
    /// <summary>The case carrying no payload.</summary>
    None,

    /// <summary>The case carrying a value-type payload.</summary>
    One,

    /// <summary>The case carrying a reference-type payload.</summary>
    Many,
}
