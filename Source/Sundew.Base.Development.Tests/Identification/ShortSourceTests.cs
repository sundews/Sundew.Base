// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ShortSourceTests.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.Tests.Identification;

using System.Globalization;
using AwesomeAssertions;
using AwesomeAssertions.Execution;
using Sundew.Base.Collections.Immutable;
using Sundew.Base.Identification;

public class ShortSourceTests
{
    [Test]
    [Arguments("order", "", "", "order")]
    [Arguments("order/Details", "", "", "order")]
    [Arguments("order?OrderId=42", "", "", "order")]
    [Arguments("order#SelectedTab=2", "", "", "order")]
    [Arguments("order/Details?OrderId=42#SelectedTab=2&Lines=(SelectedLineId=7&ScrollOffset=310.5)", "", "", "order")]
    [Arguments("Order~App.Pages?OrderId=42", "", "App.Pages", "Order")]
    [Arguments("Order$App?OrderId=42", "App", "", "Order")]
    [Arguments("Order~App.Pages$App?OrderId=42#SelectedTab=2", "App", "App.Pages", "Order")]
    [Arguments("Dictionary[string,int]~System.Collections.Generic$System.Runtime/Count", "System.Runtime", "System.Collections.Generic", "Dictionary[string,int]")]
    public void Parse_When_SourceIsShortOrHasNoPath_Then_SourceShouldBeReadAndTextShouldRoundTrip(string input, string expectedOrigin, string expectedPath, string expectedName)
    {
        var result = Id.Parse(input, CultureInfo.InvariantCulture);

        using (new AssertionScope())
        {
            result.Source.Should().Be(new Source(expectedOrigin, expectedPath, expectedName));
            result.ToString().Should().Be(input);
            Id.Parse(result.ToString(), CultureInfo.InvariantCulture).Should().Be(result);
        }
    }

    [Test]
    public void Parse_When_SourceIsShortWithArgumentsAndFragment_Then_ArgumentsAndFragmentShouldBeSeparate()
    {
        var result = Id.Parse("order?OrderId=42#SelectedTab=2", CultureInfo.InvariantCulture);

        using (new AssertionScope())
        {
            result.Path.Should().BeNull();
            result.Arguments!.Items.Should().Equal(new Argument("OrderId", new ValueId(null, new ScalarValue("42"))));
            result.Fragment!.Items.Should().Equal(new Argument("SelectedTab", new ValueId(null, new ScalarValue("2"))));
        }
    }

    [Test]
    public void Parse_When_FullSourceHasArgumentsButNoPath_Then_OriginShouldNotContainTheArguments()
    {
        var result = Id.Parse("Order~App.Pages$App?OrderId=42", CultureInfo.InvariantCulture);

        using (new AssertionScope())
        {
            result.Source.Origin.Should().Be("App");
            result.Arguments!.Items.Should().ContainSingle();
        }
    }

    [Test]
    public void Parse_When_ValueContainsSeparators_Then_ValueShouldRoundTripEscaped()
    {
        var id = new Id(new Source(string.Empty, string.Empty, "search"), null, new Arguments(new[] { new Argument("Text", new ValueId(null, new ScalarValue("a>b?c#d/e"))) }.ToValueArray()));

        var text = id.ToString();
        var result = Id.Parse(text, CultureInfo.InvariantCulture);

        using (new AssertionScope())
        {
            text.Should().Be("search?Text=a%3Eb%3Fc%23d%2Fe");
            result.Should().Be(id);
        }
    }

    [Test]
    public void IdRouteParse_When_IdsAreShort_Then_EachIdShouldBeRead()
    {
        var result = IdRoute.Parse("shell>order?OrderId=42#SelectedTab=2>details/Lines", CultureInfo.InvariantCulture);

        using (new AssertionScope())
        {
            result.Path.Should().HaveCount(3);
            result.Path[0].ToString().Should().Be("shell");
            result.Path[1].ToString().Should().Be("order?OrderId=42#SelectedTab=2");
            result.Path[2].ToString().Should().Be("details/Lines");
        }
    }

    [Test]
    [Arguments("Name", "", "", "Name")]
    [Arguments("Name~Name.Space", "", "Name.Space", "Name")]
    [Arguments("Name$Assembly", "Assembly", "", "Name")]
    [Arguments("Name+Nested~Name.Space$Assembly", "Assembly", "Name.Space", "Name+Nested")]
    public void SourceParse_Then_PartsShouldMatchTheIdGrammarAndTextShouldRoundTrip(string input, string expectedOrigin, string expectedPath, string expectedName)
    {
        var result = Source.Parse(input, CultureInfo.InvariantCulture);

        using (new AssertionScope())
        {
            result.Should().Be(new Source(expectedOrigin, expectedPath, expectedName));
            result.ToString().Should().Be(input);
        }
    }

    [Test]
    public void SourceTryGetType_When_SourceIsAKnownTypeName_Then_TypeShouldBeResolved()
    {
        var result = Id.Parse("int", CultureInfo.InvariantCulture).Source.TryGetType();

        result.Value.Should().Be(typeof(int));
    }
}
