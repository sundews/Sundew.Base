// --------------------------------------------------------------------------------------------------------------------
// <copyright file="EnumerableExtensionsByCardinalityTests.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.Tests.Collections;

using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using Sundew.Base.Collections.Linq;

public class EnumerableExtensionsByCardinalityTests
{
    [Test]
    public void ByCardinality_When_ListIsEmpty_Then_ResultShouldBeEmpty()
    {
        var testee = Array.Empty<int>();

        var result = testee.ByCardinality();

        (result is Empty<int>).Should().BeTrue();
    }

    [Test]
    public void ByCardinality_When_ListHasOneItem_Then_ResultShouldBeSingle()
    {
        var testee = new[] { 1 };

        var result = testee.ByCardinality();

        result.TryGetValue(out Single<int> single).Should().BeTrue();
        single.Item.Should().Be(1);
    }

    [Test]
    public void ByCardinality_When_ListHasMultipleItems_Then_ResultShouldBeMultiple()
    {
        var testee = new[] { 1, 2, 3 };

        var result = testee.ByCardinality();

        result.TryGetValue(out Multiple<int> multiple).Should().BeTrue();
        multiple.Items.Should().Equal(testee);
    }

    [Test]
    public void ByCardinality_When_EnumerableYieldsNoItems_Then_ResultShouldBeEmpty()
    {
        var testee = new[] { 1, 2, 3 }.Where(x => x < 1);

        var result = testee.ByCardinality();

        (result is Empty<int>).Should().BeTrue();
    }

    [Test]
    public void ByCardinality_When_EnumerableHasSingleItem_Then_ResultShouldBeSingle()
    {
        var testee = new[] { 1, 2, 3 }.Where(x => x < 2);

        var result = testee.ByCardinality();

        result.TryGetValue(out Single<int> single).Should().BeTrue();
        single.Item.Should().Be(1);
    }

    [Test]
    public void ByCardinality_When_EnumerableHasMultipleItems_Then_ResultShouldBeMultiple()
    {
        var testee = new[] { 1, 2, 3 }.Where(x => x < 3);

        var result = testee.ByCardinality();

        result.TryGetValue(out Multiple<int> multiple).Should().BeTrue();
        multiple.Items.Should().Equal(new[] { 1, 2 });
    }

    [Test]
    public void ByCardinality_When_EnumerableIsNull_Then_ResultShouldBeEmpty()
    {
        IEnumerable<int>? testee = null;

        var result = testee.ByCardinality();

        (result is Empty<int>).Should().BeTrue();
    }
}