// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ValueIdDictionaryTests.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.Tests.Identification;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using AwesomeAssertions;
using AwesomeAssertions.Execution;
using Sundew.Base.Collections.Immutable;
using Sundew.Base.Identification;

public class ValueIdDictionaryTests
{
    private const string CountsText = "(Counts=[(Key=a%3Db&Value=1.5),(Key=&Value=-2)])";

    [Test]
    public void GetScalarDictionary_When_AnyDictionaryTypeIsAdded_Then_EntriesShouldRoundTrip()
    {
        var expected = new Dictionary<string, double> { ["a=b"] = 1.5, [string.Empty] = -2 };

        using (new AssertionScope())
        {
            Verify(expected);
            Verify<IReadOnlyDictionary<string, double>>(expected);
            Verify(new[] { new KeyValuePair<string, double>("a=b", 1.5), new KeyValuePair<string, double>(string.Empty, -2) });
            Read(Write(expected.ToImmutableDictionary())).Should().BeEquivalentTo(expected);
            Read(Write(expected.ToImmutableDictionary().ToValueDictionary())).Should().BeEquivalentTo(expected);
            Write(new Hashtable { [1] = 2 }).Should().Be("(Counts=[(Key=1&Value=2)])");
        }

        void Verify<TDictionary>(TDictionary dictionary)
        {
            var text = Write(dictionary);
            text.Should().Be(CountsText);
            Read(text).Should().BeEquivalentTo(expected);
        }
    }

    [Test]
    public void GetValueDictionary_Then_ValuesShouldRoundTripWithTheComparerOfTheDefaultValue()
    {
        var scrolls = new Dictionary<string, ValueIdBuilderTests.OptionsAwareScroll?> { ["A"] = new(310.5, 1), ["B"] = null };

        var text = ValueId.From(scrolls, ValueIdOptions.InvariantWithoutTypeMetadata, (value, builder) => builder.Add(value, "Scrolls")).ToString();
        var result = ValueId.Parse(text, null).GetValueDictionary(
            new Dictionary<string, ValueIdBuilderTests.OptionsAwareScroll>(StringComparer.OrdinalIgnoreCase),
            new ValueIdBuilderTests.OptionsAwareScroll(0, 0),
            null,
            "Scrolls");

        using (new AssertionScope())
        {
            text.Should().Be("(Scrolls=[(Key=A&Value=(Offset=310.5&Count=1)),(Key=B&Value=^null)])");
            result["a"].Should().Be(scrolls["A"]);
            result["b"].Should().BeNull();
        }
    }

    [Test]
    public void GetScalarDictionary_When_ItIsEmptyMissingNullOrMalformed_Then_ResultShouldBeExpected()
    {
        var defaultValue = new Dictionary<int, int> { [1] = 1 };
        var valueId = ValueId.Parse("(Empty=[]&Null=^null&List=[1])", null);

        using (new AssertionScope())
        {
            valueId.GetScalarDictionary(defaultValue, null, "Empty").Should().BeEmpty();
            valueId.GetScalarDictionary(defaultValue, null, "Null").Should().BeSameAs(defaultValue);
            valueId.GetScalarDictionary(defaultValue, null, "Missing").Should().BeSameAs(defaultValue);
            valueId.Invoking(x => x.GetScalarDictionary(defaultValue, null, "List")).Should().Throw<FormatException>();
        }
    }

    [Test]
    [Arguments("(Filter=())")]
    [Arguments("(Filter=()&X=1)")]
    [Arguments("(Items=[(),(X=1)])")]
    public void Parse_When_ObjectIsEmpty_Then_TextShouldRoundTrip(string text)
    {
        ValueId.Parse(text, null).ToString().Should().Be(text);
    }

    private static IReadOnlyDictionary<string, double> Read(string text)
    {
        return ValueId.Parse(text, null).GetScalarDictionary(new Dictionary<string, double>(), null, "Counts");
    }

    private static string Write<TDictionary>(TDictionary dictionary)
    {
        return ValueId.From(dictionary, ValueIdOptions.InvariantWithoutTypeMetadata, (value, builder) => builder.Add(value, "Counts")).ToString();
    }
}
