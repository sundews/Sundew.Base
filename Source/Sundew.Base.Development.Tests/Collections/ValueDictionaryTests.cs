// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ValueDictionaryTests.cs" company="Sundews">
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

public class ValueDictionaryTests
{
    [Test]
    public void Equals_When_OneIsDefaultAndTheOtherIsEmpty_Then_LhsAndRhsShouldBeEqual()
    {
        ValueDictionary<int, int> lhs = ValueDictionary<int, int>.Empty;
        ValueDictionary<int, int> rhs = default;

        ((object)lhs).Should().Be(rhs);
    }

    [Test]
    public void Equals_When_UsedWithInt_Then_LhsAndRhsShouldBeEqual()
    {
        ValueDictionary<int, int> lhs = ImmutableDictionary.Create<int, int>().Add(1, 2).Add(3, 4);
        ValueDictionary<int, int> rhs = ImmutableDictionary.Create<int, int>().Add(1, 2).Add(3, 4);

        ((object)lhs).Should().Be(rhs);
    }

    [Test]
    public void GetHashCode_When_UsedWithInt_Then_LhsAndRhsShouldBeEqual()
    {
        ValueDictionary<int, int> lhs = ImmutableDictionary.Create<int, int>().Add(1, 2).Add(3, 4);
        ValueDictionary<int, int> rhs = ImmutableDictionary.Create<int, int>().Add(1, 2).Add(3, 4);

        lhs.GetHashCode().Should().Be(rhs.GetHashCode());
    }

    [Test]
    public void ParameterlessConstructor_Then_ItShouldBeObsoleteAsErrorSoCollectionInitializersDoNotCompile()
    {
        var obsoleteAttribute = typeof(ValueDictionary<string, int>).GetConstructor(Type.EmptyTypes)?.GetCustomAttribute<ObsoleteAttribute>();

        obsoleteAttribute.Should().NotBeNull();
        obsoleteAttribute!.IsError.Should().BeTrue();
    }
}
