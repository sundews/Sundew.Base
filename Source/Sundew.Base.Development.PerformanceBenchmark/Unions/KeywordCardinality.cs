// ----------------------------------------------------------------------------------------------------------------------
// <copyright file="KeywordCardinality.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// ----------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.PerformanceBenchmark.Unions;

/// <summary>
/// The same three cases expressed with the C# 15 <c>union</c> keyword. The compiler lowers this to
/// a <c>readonly struct</c> holding a single <c>object?</c>, so the struct itself is pointer sized
/// but every conversion from a value-type case boxes that case onto the heap.
/// </summary>
public union KeywordCardinality(NoneCase, OneCase, ManyCase);
