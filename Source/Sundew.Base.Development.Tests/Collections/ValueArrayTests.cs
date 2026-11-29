// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ValueArrayTests.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.Tests.Collections;

using System;
using System.Collections.Immutable;
using System.Reflection;
using AwesomeAssertions;
using Sundew.Base.Collections.Immutable;

public class ValueArrayTests
{
    [Test]
    public void Equals_When_IsDefault_Then_LhsAndRhsShouldBeEqual()
    {
        ValueArray<int> lhs = default;
        ValueArray<int> rhs = default;

        ((object)lhs).Should().Be(rhs);
    }

    [Test]
    public void Equals_When_OneIsDefaultAndTheOtherIsEmpty_Then_LhsAndRhsShouldBeEqual()
    {
        ValueArray<int> lhs = ValueArray<int>.Empty;
        ValueArray<int> rhs = default;

        ((object)lhs).Should().Be(rhs);
    }

    [Test]
    public void Equals_When_UsedWithInt_Then_LhsAndRhsShouldBeEqual()
    {
        ValueArray<int> lhs = System.Collections.Immutable.ImmutableArray.Create(4, 5, 6);
        ValueArray<int> rhs = System.Collections.Immutable.ImmutableArray.Create(4, 5, 6);

        ((object)lhs).Should().Be(rhs);
    }

    [Test]
    public void GetHashCode_When_UsedWithInt_Then_LhsAndRhsShouldBeEqual()
    {
        ValueArray<int> lhs = System.Collections.Immutable.ImmutableArray.Create(4, 5, 6);
        ValueArray<int> rhs = System.Collections.Immutable.ImmutableArray.Create(4, 5, 6);

        lhs.GetHashCode().Should().Be(rhs.GetHashCode());
    }

    [Test]
    public void Equals_When_UsedWithString_Then_LhsAndRhsShouldBeEqual()
    {
        ValueArray<string> lhs = System.Collections.Immutable.ImmutableArray.Create("4", "5", "6");
        ValueArray<string> rhs = System.Collections.Immutable.ImmutableArray.Create("4", "5", "6");

        ((object)lhs).Should().Be(rhs);
    }

    [Test]
    public void GetHashCode_When_UsedWithString_Then_LhsAndRhsShouldBeEqual()
    {
        ValueArray<string> lhs = System.Collections.Immutable.ImmutableArray.Create("4", "5", "6");
        ValueArray<string> rhs = System.Collections.Immutable.ImmutableArray.Create("4", "5", "6");

        lhs.GetHashCode().Should().Be(rhs.GetHashCode());
    }

    [Test]
    public void Equals_When_UsedWithAnotherArray_Then_LhsAndRhsShouldBeEqual()
    {
        ValueArray<ValueArray<string>> lhs = ImmutableArray.Create<ValueArray<string>>(["1", "2", "3"], ["4", "5", "6"]);
        ValueArray<ValueArray<string>> rhs = ImmutableArray.Create<ValueArray<string>>(["1", "2", "3"], ["4", "5", "6"]);

        ((object)lhs).Should().Be(rhs);
    }

    [Test]
    public void GetHashCode_When_UsedWithAnotherArray_Then_LhsAndRhsShouldBeEqual()
    {
        ValueArray<ValueArray<string>> lhs = ImmutableArray.Create<ValueArray<string>>(["1", "2", "3"], ["4", "5", "6"]);
        ValueArray<ValueArray<string>> rhs = ImmutableArray.Create<ValueArray<string>>(["1", "2", "3"], ["4", "5", "6"]);

        lhs.GetHashCode().Should().Be(rhs.GetHashCode());
    }

    [Test]
    public void Equals_When_NestedArraysDiffer_Then_LhsAndRhsShouldNotBeEqual()
    {
        ValueArray<ValueArray<string>> lhs = [["1", "2", "3"], ["4", "5", "6"]];
        ValueArray<ValueArray<string>> rhs = [["1", "2", "3"], ["4", "5", "7"]];

        ((object)lhs).Should().NotBe(rhs);
    }

    [Test]
    public void CollectionExpression_When_ItemsAreSpecified_Then_ResultShouldContainItems()
    {
        ValueArray<string> result = ["a", "b"];

        result.Count.Should().Be(2);
        result.IsDefault.Should().BeFalse();
        result.Should().Equal("a", "b");
        ((object)result).Should().Be(new[] { "a", "b" }.ToValueArray());
    }

    [Test]
    public void CollectionExpression_When_ValueTypeItemsAreSpecified_Then_ResultShouldContainItems()
    {
        ValueArray<int> result = [1, 2, 3];

        result.Should().Equal(1, 2, 3);
    }

    [Test]
    public void CollectionExpression_When_PassedAsArgument_Then_ResultShouldContainItems()
    {
        var result = Identity(["x"]);

        result.Should().Equal("x");
    }

    [Test]
    public void CollectionExpression_When_SpreadIsUsed_Then_ResultShouldContainItems()
    {
        ValueArray<string> source = ["a", "b"];

        ValueArray<string> result = [.. source, "c", .. new[] { "d" }];

        result.Should().Equal("a", "b", "c", "d");
    }

    [Test]
    public void CollectionExpression_When_Empty_Then_ResultShouldBeEmptyAndNotDefault()
    {
        ValueArray<string> result = [];

        result.IsEmpty.Should().BeTrue();
        result.IsDefault.Should().BeFalse();
        ((object)result).Should().Be(ValueArray<string>.Empty);
    }

    [Test]
    public void CollectionExpression_When_ItemsDiffer_Then_ResultsShouldNotBeEqual()
    {
        ValueArray<string> lhs = ["a"];
        ValueArray<string> rhs = ["b"];

        ((object)lhs).Should().NotBe(rhs);
    }

    [Test]
    public void ParameterlessConstructor_Then_ItShouldBeObsoleteAsErrorSoCollectionInitializersDoNotCompile()
    {
        var obsoleteAttribute = typeof(ValueArray<string>).GetConstructor(Type.EmptyTypes)?.GetCustomAttribute<ObsoleteAttribute>();

        obsoleteAttribute.Should().NotBeNull();
        obsoleteAttribute!.IsError.Should().BeTrue();
    }

    private static ValueArray<string> Identity(ValueArray<string> valueArray) => valueArray;
}
