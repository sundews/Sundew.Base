// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ValueListTests.cs" company="Sundews">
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

public class ValueListTests
{
    [Test]
    public void Equals_When_OneIsDefaultAndTheOtherIsEmpty_Then_LhsAndRhsShouldBeEqual()
    {
        ValueList<int> lhs = ValueList<int>.Empty;
        ValueList<int> rhs = default;

        ((object)lhs).Should().Be(rhs);
    }

    [Test]
    public void Equals_When_UsedWithInt_Then_LhsAndRhsShouldBeEqual()
    {
        ValueList<int> lhs = System.Collections.Immutable.ImmutableList.Create(4, 5, 6);
        ValueList<int> rhs = System.Collections.Immutable.ImmutableList.Create(4, 5, 6);

        ((object)lhs).Should().Be(rhs);
    }

    [Test]
    public void GetHashCode_When_UsedWithInt_Then_LhsAndRhsShouldBeEqual()
    {
        ValueList<int> lhs = System.Collections.Immutable.ImmutableList.Create(4, 5, 6);
        ValueList<int> rhs = System.Collections.Immutable.ImmutableList.Create(4, 5, 6);

        lhs.GetHashCode().Should().Be(rhs.GetHashCode());
    }

    [Test]
    public void Equals_When_UsedWithString_Then_LhsAndRhsShouldBeEqual()
    {
        ValueList<string> lhs = System.Collections.Immutable.ImmutableList.Create("4", "5", "6");
        ValueList<string> rhs = System.Collections.Immutable.ImmutableList.Create("4", "5", "6");

        ((object)lhs).Should().Be(rhs);
    }

    [Test]
    public void GetHashCode_When_UsedWithString_Then_LhsAndRhsShouldBeEqual()
    {
        ValueList<string> lhs = System.Collections.Immutable.ImmutableList.Create("4", "5", "6");
        ValueList<string> rhs = System.Collections.Immutable.ImmutableList.Create("4", "5", "6");

        lhs.GetHashCode().Should().Be(rhs.GetHashCode());
    }

    [Test]
    public void Equals_When_UsedWithAnotherArray_Then_LhsAndRhsShouldBeEqual()
    {
        ValueList<ValueList<string>> lhs = ImmutableArray.Create<ValueList<string>>(["1", "2", "3"], ["4", "5", "6"]);
        ValueList<ValueList<string>> rhs = ImmutableArray.Create<ValueList<string>>(["1", "2", "3"], ["4", "5", "6"]);

        ((object)lhs).Should().Be(rhs);
    }

    [Test]
    public void GetHashCode_When_UsedWithAnotherArray_Then_LhsAndRhsShouldBeEqual()
    {
        ValueList<ValueList<string>> lhs = ImmutableArray.Create<ValueList<string>>(["1", "2", "3"], ["4", "5", "6"]);
        ValueList<ValueList<string>> rhs = ImmutableArray.Create<ValueList<string>>(["1", "2", "3"], ["4", "5", "6"]);

        lhs.GetHashCode().Should().Be(rhs.GetHashCode());
    }

    [Test]
    public void Equals_When_NestedListsDiffer_Then_LhsAndRhsShouldNotBeEqual()
    {
        ValueList<ValueList<string>> lhs = [["1", "2", "3"], ["4", "5", "6"]];
        ValueList<ValueList<string>> rhs = [["1", "2", "3"], ["4", "5", "7"]];

        ((object)lhs).Should().NotBe(rhs);
    }

    [Test]
    public void CollectionExpression_When_ItemsAreSpecified_Then_ResultShouldContainItems()
    {
        ValueList<string> result = ["a", "b"];

        result.Count.Should().Be(2);
        result.Should().Equal("a", "b");
        ((object)result).Should().Be(new[] { "a", "b" }.ToValueList());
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
        ValueList<string> source = ["a", "b"];

        ValueList<string> result = [.. source, "c", .. new[] { "d" }];

        result.Should().Equal("a", "b", "c", "d");
    }

    [Test]
    public void CollectionExpression_When_Empty_Then_ResultShouldBeEmpty()
    {
        ValueList<string> result = [];

        result.IsEmpty.Should().BeTrue();
        ((object)result).Should().Be(ValueList<string>.Empty);
    }

    [Test]
    public void CollectionExpression_When_ItemsDiffer_Then_ResultsShouldNotBeEqual()
    {
        ValueList<string> lhs = ["a"];
        ValueList<string> rhs = ["b"];

        ((object)lhs).Should().NotBe(rhs);
    }

    [Test]
    public void ParameterlessConstructor_Then_ItShouldBeObsoleteAsErrorSoCollectionInitializersDoNotCompile()
    {
        var obsoleteAttribute = typeof(ValueList<string>).GetConstructor(Type.EmptyTypes)?.GetCustomAttribute<ObsoleteAttribute>();

        obsoleteAttribute.Should().NotBeNull();
        obsoleteAttribute!.IsError.Should().BeTrue();
    }

    private static ValueList<string> Identity(ValueList<string> valueList) => valueList;
}
