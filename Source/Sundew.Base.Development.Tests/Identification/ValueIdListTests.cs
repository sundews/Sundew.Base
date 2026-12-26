// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ValueIdListTests.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.Tests.Identification;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using AwesomeAssertions;
using AwesomeAssertions.Execution;
using Sundew.Base.Identification;

public class ValueIdListTests
{
    [Test]
    public void ToValue_When_StateHasLists_Then_ItemsShouldRoundTripInTheParentCulture()
    {
        var state = new State(
            [1.5, -2],
            ["a", string.Empty, "x,y]&z", null!, "null", "empty", "^empty"],
            [new ValueIdBuilderTests.OptionsAwareScroll(310.5, 1), new ValueIdBuilderTests.OptionsAwareScroll(0.5, 2)],
            [],
            [[1, 2], [], [3]]);

        var text = ValueId.From(state, ValueIdOptions.InvariantWithoutTypeMetadata, State.Build).ToString();
        var result = ValueId.Parse(text, CultureInfo.InvariantCulture).ToValue(new State([9], ["default"], [], [9], []), CultureInfo.InvariantCulture);

        using (new AssertionScope())
        {
            text.Should().Be("(Offsets=[1.5,-2]&Names=[a,^empty,x%2Cy%5D%26z,^null,null,empty,%5Eempty]&Scrolls=[(Offset=310.5&Count=1),(Offset=0.5&Count=2)]&None=[]&Nested=[[1,2],[],[3]])");
            result.Should().BeEquivalentTo(state, options => options.WithStrictOrdering().Excluding(x => x.Id));
        }
    }

    [Test]
    [Arguments(new string[0], "(Names=[])")]
    [Arguments(new[] { "" }, "(Names=[^empty])")]
    [Arguments(new[] { "", "" }, "(Names=[^empty,^empty])")]
    public void GetScalars_When_ItemsAreEmptyStrings_Then_CountShouldRoundTrip(string[] names, string expectedText)
    {
        var text = ValueId.From(names, ValueIdOptions.InvariantWithoutTypeMetadata, (value, builder) => builder.Add(value, "Names")).ToString();

        using (new AssertionScope())
        {
            text.Should().Be(expectedText);
            ValueId.Parse(text, CultureInfo.InvariantCulture).GetScalars(["default"], CultureInfo.InvariantCulture, "Names").Should().Equal(names);
        }
    }

    [Test]
    public void GetScalars_When_ListIsMissingOrNull_Then_DefaultShouldBeReturned()
    {
        var valueId = ValueId.From(0, ValueIdOptions.InvariantWithoutTypeMetadata, (_, builder) => builder.Add((int[]?)null, "Null").Add(5, "Scalar"));

        using (new AssertionScope())
        {
            valueId.GetScalars([7], null, "Null").Should().Equal(7);
            valueId.GetScalars([7], null, "Scalar").Should().Equal(7);
            valueId.GetScalars([7], null, "Missing").Should().Equal(7);
        }
    }

    [Test]
    public void Add_When_ListTypeIsUnknownOrItemsAreDerived_Then_OnlyTheItemsShouldHaveMetadata()
    {
        IEnumerable<ValueIdBuilderTests.Shape> shapes = new ValueIdBuilderTests.Shape[] { new("a"), new ValueIdBuilderTests.DerivedShape("b") }.Where(_ => true);

        var result = ValueId.From(shapes, ValueIdOptions.Invariant, (value, builder) => builder.Add(value, "Shapes"));

        ((ComplexValue)result.Value).Items[0].ToString().Should().NotContain("Iterator");
        ((ComplexValue)result.Value).Items[0].ValueId.ToString().Should().Be("[a,!ValueIdBuilderTests+DerivedShape~Sundew.Base.Development.Tests.Identification$Sundew.Base.Development.Tests=b]");
    }

    [Test]
    public void GetValues_When_ItemsHaveNoValues_Then_TheyShouldNotBeReadAsNull()
    {
        var text = ValueId.From(new[] { new Marker(), null }, ValueIdOptions.InvariantWithoutTypeMetadata, (value, builder) => builder.Add(value, "Markers")).ToString();

        using (new AssertionScope())
        {
            text.Should().Be("(Markers=[(),^null])");
            ValueId.Parse(text, null).GetValues([], new Marker(), null, "Markers").Should().Equal(new Marker(), null!);
        }
    }

    [Test]
    public void Add_When_ItemsAreValueIds_Then_TheyShouldBeNestedAsGiven()
    {
        var children = new[] { ValueId.Parse("(X=1)", null), ValueId.Parse("!A~B$C=(Y=2)", null) }.ToImmutableArray();

        var result = ValueId.From(children, ValueIdOptions.InvariantWithoutTypeMetadata, (value, builder) => builder.Add(value, "Children"));

        using (new AssertionScope())
        {
            result.ToString().Should().Be("(Children=[(X=1),!A~B$C=(Y=2)])");
            ValueId.Parse(result.ToString(), null).Should().Be(result);
        }
    }

    [Test]
    [Arguments("(Name=&X=1)")]
    [Arguments("(X=1&Name=)")]
    public void GetScalar_When_StringIsEmpty_Then_ItShouldBeReadAsEmpty(string text)
    {
        var result = ValueId.Parse(text, null);

        using (new AssertionScope())
        {
            result.ToString().Should().Be(text);
            result.GetScalar("default", null, "Name").Should().BeEmpty();
            result.GetScalar(0, null, "X").Should().Be(1);
        }
    }

    [Test]
    public void GetScalar_When_StringIsNull_Then_DefaultShouldBeReturned()
    {
        ValueId.Parse("(Name=^null)", null).GetScalar("default", null, "Name").Should().Be("default");
    }

    [Test]
    [Arguments("search?q=")]
    [Arguments("search?q=&page=1#tab=")]
    [Arguments("search/Find(q=)?page=1")]
    public void IdParse_When_ValueIsEmpty_Then_TextShouldRoundTrip(string text)
    {
        Id.Parse(text, null).ToString().Should().Be(text);
        IdRoute.Parse(text + ">" + text, null).Path[1].ToString().Should().Be(text);
    }

    public sealed record Marker : IValueIdentifiable<Marker>
    {
        public ValueId Id => this.GetId(default);

        public static Marker From(Marker value, ValueId valueId, IFormatProvider? formatProvider) => value;

        public ValueId GetId(ValueIdOptions options) => ValueId.From(this, options, (_, _) => { });
    }

    public sealed record State(
        double[] Offsets,
        IReadOnlyList<string> Names,
        ImmutableArray<ValueIdBuilderTests.OptionsAwareScroll> Scrolls,
        List<int> None,
        int[][] Nested) : IValueIdentifiable<State>
    {
        public ValueId Id => ValueId.From(this, Build);

        public static State From(State value, ValueId valueId, IFormatProvider? formatProvider)
        {
            return new State(
                [.. valueId.GetScalars(value.Offsets, formatProvider)],
                valueId.GetScalars(value.Names, formatProvider),
                [.. valueId.GetValues(value.Scrolls, new ValueIdBuilderTests.OptionsAwareScroll(0, 0), formatProvider)],
                [.. valueId.GetScalars(value.None, formatProvider)],
                GetRows(value.Nested, valueId, formatProvider));
        }

        public static void Build(State value, ValueIdBuilder builder) => builder.Add(value.Offsets).Add(value.Names).Add(value.Scrolls).Add(value.None).Add(value.Nested);

        private static int[][] GetRows(int[][] defaultValue, ValueId valueId, IFormatProvider? formatProvider)
        {
            return valueId.TryGetValueId("Nested", out var nested) && nested.Value is ArrayValue rows
                ? [.. rows.Items.Select(x => ((ArrayValue)x.Value).Items.Select(y => int.Parse(((ScalarValue)y.Value).Value, formatProvider)).ToArray())]
                : defaultValue;
        }
    }
}
