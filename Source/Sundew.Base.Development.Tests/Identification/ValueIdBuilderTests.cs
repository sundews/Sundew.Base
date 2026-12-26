// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ValueIdBuilderTests.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.Tests.Identification;

using System;
using System.Globalization;
using AwesomeAssertions;
using AwesomeAssertions.Execution;
using Sundew.Base.Identification;

public class ValueIdBuilderTests
{
    private static readonly CultureInfo Danish = CultureInfo.GetCultureInfo("da-DK");
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    [Test]
    public void From_When_OptionsAreInvariantAndWrittenUnderDanish_Then_ReadingUnderEnglishShouldGiveTheSameValues()
    {
        var state = new ScrollState(310.5, -1234);

        var text = WithCulture(Danish, () => ValueId.From(state, ValueIdOptions.Invariant, (value, builder) => builder.Add(value.Offset).Add(value.Count)).ToString());
        var result = WithCulture(English, () =>
        {
            var valueId = ValueId.Parse(text, CultureInfo.InvariantCulture);
            return new ScrollState(valueId.GetScalar(0d, CultureInfo.InvariantCulture, "Offset"), valueId.GetScalar(0, CultureInfo.InvariantCulture, "Count"));
        });

        using (new AssertionScope())
        {
            text.Should().EndWith("=(Offset=310.5&Count=-1234)");
            result.Should().Be(state);
        }
    }

    [Test]
    public void From_When_OptionsAreDefault_Then_ValuesShouldBeInvariant()
    {
        var state = new ScrollState(310.5, 3);

        var result = WithCulture(Danish, () => ValueId.From(state, (value, builder) => builder.Add(value.Offset).Add(value.Count)));

        ((ComplexValue)result.Value).Items[0].ValueId.Value.Should().Be(new ScalarValue("310.5"));
    }

    [Test]
    public void ToValue_When_NoCultureIsGiven_Then_WritingAndReadingShouldBeInvariant()
    {
        var page = new PageState(new OptionsAwareScroll(310.5, 3), 2);

        var (withoutProvider, withNull) = WithCulture(Danish, () =>
        {
            var valueId = ValueId.Parse(page.Id.ToString(), null);
            return (valueId.ToValue(new PageState(new OptionsAwareScroll(0, 0), 0)), PageState.From(new PageState(new OptionsAwareScroll(0, 0), 0), valueId, null));
        });

        using (new AssertionScope())
        {
            withoutProvider.Should().Be(page);
            withNull.Should().Be(page);
            default(ValueIdOptions).FormatProvider.Should().Be(CultureInfo.InvariantCulture);
        }
    }

    [Test]
    public void ToValue_When_ValueIsWrittenUnderDanishWithInvariantOptions_Then_ResultShouldRoundTripUnderAnyCulture()
    {
        var state = new InvariantScrollState(0.1 + 0.2, int.MinValue);

        var text = WithCulture(Danish, () => state.Id.ToString());
        var result = WithCulture(English, () => ValueId.Parse(text, CultureInfo.InvariantCulture).ToValue(new InvariantScrollState(0, 0), CultureInfo.InvariantCulture));

        result.Should().Be(state);
    }

    [Test]
    public void Add_When_ValueIsAValueId_Then_ItShouldBeNestedAsANamedBranch()
    {
        var scrollId = ValueId.From(new ScrollState(2.5, 7), ValueIdOptions.InvariantWithoutTypeMetadata, (value, builder) => builder.Add(value.Offset).Add(value.Count));
        var parent = new Parent(scrollId, 4);

        var valueId = ValueId.From(parent, ValueIdOptions.InvariantWithoutTypeMetadata, (value, builder) => builder.Add(value.Scroll).Add(value.SelectedTab));
        var text = valueId.ToString();
        var parsed = ValueId.Parse(text, CultureInfo.InvariantCulture);
        var found = parsed.TryGetValueId("this.Scroll", out var scroll);

        using (new AssertionScope())
        {
            text.Should().Be("(Scroll=(Offset=2.5&Count=7)&SelectedTab=4)");
            parsed.Should().Be(valueId);
            found.Should().BeTrue();
            scroll!.GetScalar(0d, CultureInfo.InvariantCulture, "Offset").Should().Be(2.5);
            scroll.GetScalar(0, CultureInfo.InvariantCulture, "Count").Should().Be(7);
            parsed.GetScalar(0, CultureInfo.InvariantCulture, "SelectedTab").Should().Be(4);
        }
    }

    [Test]
    public void Add_When_ValueIdIsBuiltInlineAndNamed_Then_ItShouldUseTheGivenNameAndTheBuilderOptions()
    {
        var state = new ScrollState(2.5, 7);

        var valueId = WithCulture(Danish, () => ValueId.From(state, ValueIdOptions.InvariantWithoutTypeMetadata, (value, builder) => builder
            .Add(ValueId.From(value, builder.Options, (scroll, child) => child.Add(scroll.Offset)), "Scroll")));

        valueId.ToString().Should().Be("(Scroll=(Offset=2.5))");
    }

    [Test]
    public void Add_When_ValueIdIsNull_Then_ANullLiteralShouldBeAdded()
    {
        ValueId? missing = null;

        var valueId = ValueId.From(1, ValueIdOptions.InvariantWithoutTypeMetadata, (_, builder) => builder.Add(missing));

        using (new AssertionScope())
        {
            valueId.ToString().Should().Be("(missing=^null)");
            valueId.TryGetValueId("missing", out var result).Should().BeTrue();
            result!.Value.Should().Be(new LiteralValue(LiteralValue.Null));
        }
    }

    [Test]
    public void TryGetValueId_When_NameIsUnknown_Then_ResultShouldBeFalse()
    {
        var valueId = ValueId.From(new ScrollState(1, 2), ValueIdOptions.Invariant, (value, builder) => builder.Add(value.Offset));

        valueId.TryGetValueId("Unknown", out _).Should().BeFalse();
    }

    [Test]
    public void From_When_TypeMetadataIsOmitted_Then_NoTypeNamesShouldBeWritten()
    {
        var position = new IdTests.Position3D(new IdTests.Position(4, 5), 6);

        var result = ValueId.From(position, ValueIdOptions.InvariantWithoutTypeMetadata, (value, builder) => builder.Add(value.Position).Add(value.Z));

        using (new AssertionScope())
        {
            result.Metadata.Should().BeNull();
            result.ToString().Should().Be("(Position=(X=4&Y=5)&Z=6)");
            result.ToValue(new IdTests.Position3D(new IdTests.Position(0, 0), 0), CultureInfo.InvariantCulture).Should().Be(position);
        }
    }

    [Test]
    public void From_When_TypeMetadataIsOmittedAndValueIsDerived_Then_NoTypeNameShouldBeWrittenForTheValue()
    {
        var holder = new Holder(new DerivedShape("round"));

        var withMetadata = ValueId.From(holder, ValueIdOptions.Invariant, (value, builder) => builder.Add(value.Shape));
        var withoutMetadata = ValueId.From(holder, ValueIdOptions.InvariantWithoutTypeMetadata, (value, builder) => builder.Add(value.Shape));

        using (new AssertionScope())
        {
            withMetadata.ToString().Should().Contain("Shape!ValueIdBuilderTests+DerivedShape~");
            withoutMetadata.ToString().Should().Be("(Shape=round)");
        }
    }

    [Test]
    public void Add_When_NestedValueImplementsGetId_Then_NestedValueShouldBeBuiltWithTheParentOptions()
    {
        var page = new PageState(new OptionsAwareScroll(310.5, 3), 2);

        var text = WithCulture(Danish, () => ValueId.From(page, ValueIdOptions.InvariantWithoutTypeMetadata, PageState.Build).ToString());
        var result = WithCulture(English, () => ValueId.Parse(text, CultureInfo.InvariantCulture).ToValue(new PageState(new OptionsAwareScroll(0, 0), 0), CultureInfo.InvariantCulture));

        using (new AssertionScope())
        {
            text.Should().Be("(Scroll=(Offset=310.5&Count=3)&SelectedTab=2)");
            result.Should().Be(page);
        }
    }

    [Test]
    public void Add_When_NestedValueOnlyImplementsId_Then_NestedValueShouldKeepItsOwnOptions()
    {
        var holder = new ScrollHolder(new CurrentCultureScroll(310.5));

        var text = WithCulture(Danish, () => ValueId.From(holder, ValueIdOptions.InvariantWithoutTypeMetadata, (value, builder) => builder.Add(value.Scroll)).ToString());

        text.Should().Be("(Scroll=(Offset=310%2C5))");
    }

    private static TResult WithCulture<TResult>(CultureInfo culture, Func<TResult> func)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture;
        try
        {
            return func();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    public sealed record ScrollState(double Offset, int Count);

    public sealed record Parent(ValueId Scroll, int SelectedTab);

    public sealed record InvariantScrollState(double Offset, int Count) : IValueIdentifiable<InvariantScrollState>
    {
        public ValueId Id => ValueId.From(this, ValueIdOptions.Invariant, (value, builder) => builder.Add(value.Offset).Add(value.Count));

        public static InvariantScrollState From(InvariantScrollState value, ValueId valueId, IFormatProvider? formatProvider)
        {
            return new InvariantScrollState(
                valueId.GetScalar(value.Offset, formatProvider),
                valueId.GetScalar(value.Count, formatProvider));
        }
    }

    public sealed record OptionsAwareScroll(double Offset, int Count) : IValueIdentifiable<OptionsAwareScroll>
    {
        public ValueId Id => this.GetId(default);

        public static OptionsAwareScroll From(OptionsAwareScroll value, ValueId valueId, IFormatProvider? formatProvider)
        {
            return new OptionsAwareScroll(
                valueId.GetScalar(value.Offset, formatProvider),
                valueId.GetScalar(value.Count, formatProvider));
        }

        public ValueId GetId(ValueIdOptions options) => ValueId.From(this, options, (value, builder) => builder.Add(value.Offset).Add(value.Count));
    }

    public sealed record PageState(OptionsAwareScroll Scroll, int SelectedTab) : IValueIdentifiable<PageState>
    {
        public ValueId Id => ValueId.From(this, Build);

        public static PageState From(PageState value, ValueId valueId, IFormatProvider? formatProvider)
        {
            return new PageState(
                valueId.GetValue(value.Scroll, formatProvider),
                valueId.GetScalar(value.SelectedTab, formatProvider));
        }

        public static void Build(PageState value, ValueIdBuilder builder) => builder.Add(value.Scroll).Add(value.SelectedTab);
    }

    public sealed record CurrentCultureScroll(double Offset) : IValueIdentifiable<CurrentCultureScroll>
    {
        public ValueId Id => ValueId.From(this, new ValueIdOptions(CultureInfo.CurrentCulture), (value, builder) => builder.Add(value.Offset));

        public static CurrentCultureScroll From(CurrentCultureScroll value, ValueId valueId, IFormatProvider? formatProvider)
        {
            return new CurrentCultureScroll(valueId.GetScalar(value.Offset, formatProvider));
        }
    }

    public sealed record ScrollHolder(CurrentCultureScroll Scroll);

    public record Shape(string Name)
    {
        public override string ToString() => this.Name;
    }

    public sealed record DerivedShape(string Name) : Shape(Name)
    {
        public override string ToString() => this.Name;
    }

    public sealed record Holder(Shape Shape);
}
