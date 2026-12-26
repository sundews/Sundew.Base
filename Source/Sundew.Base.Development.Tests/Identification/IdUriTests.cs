// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IdUriTests.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.Tests.Identification;

using System;
using AwesomeAssertions;
using AwesomeAssertions.Execution;
using Sundew.Base.Identification;

public class IdUriTests
{
    [Test]
    [Arguments("order", "https://example.com/order")]
    [Arguments("order?OrderId=42", "https://example.com/order?OrderId=42")]
    [Arguments("order/Details?OrderId=42#SelectedTab=2", "https://example.com/order/Details?OrderId=42#SelectedTab=2")]
    [Arguments("order#SelectedTab=2", "https://example.com/order#SelectedTab=2")]
    [Arguments("order/Show(x=(X=1&Y=^null))?a=1", "https://example.com/order/Show(x=(X=1&Y=%5Enull))?a=1")]
    [Arguments("order?Ids=[1,2]&Names=[a,^empty,^null]&None=", "https://example.com/order?Ids=[1,2]&Names=[a,%5Eempty,%5Enull]&None=")]
    [Arguments("order?A=^null&B=%5Enull&C=%5E%5E5&D=%5Ex&E=^7", "https://example.com/order?A=%5Enull&B=%5E%5Enull&C=%5E%5E%5E5&D=%5Ex&E=%5E7")]
    [Arguments("order?^1", "https://example.com/order?%5E1")]
    [Arguments("order?q=a%3Eb%3Fc%23d%2Fe%3Bf%40g%25h%2B", "https://example.com/order?q=a%3Eb%3Fc%23d%2Fe%3Bf%40g%25h%2B")]
    [Arguments("Dictionary[string,int]~System.Collections.Generic$System.Runtime/Item(key=a%2Fb)", "https://example.com/Dictionary[string,int]~System.Collections.Generic$System.Runtime/Item(key=a%2Fb)")]
    [Arguments("R\u00f8d side/\u00c5ben?N\u00f8gle=1", "https://example.com/R%C3%B8d%20side/%C3%85ben?N%C3%B8gle=1")]
    public void ToUri_Then_UriShouldBeExpectedAndReadBack(string text, string expectedUri)
    {
        var id = Id.Parse(text, null);

        var result = id.ToUri("https", "example.com");

        using (new AssertionScope())
        {
            result.AbsoluteUri.Should().Be(expectedUri);
            Id.From(result).Value.Should().Be(id);
            Id.From(new Uri(result.AbsoluteUri)).Value.Should().Be(id);
            Id.From(new Uri(result.ToString())).Value.Should().Be(id);
            Id.From(id.ToUriWithScheme("myapp")).Value.Should().Be(id);
            IdRoute.From(result).Value!.Path.Should().Equal(id);
        }
    }

    [Test]
    [Arguments("https://example.com/order/", "order")]
    [Arguments("https://example.com/order/?OrderId=42", "order?OrderId=42")]
    [Arguments("https://example.com/order?#", "order")]
    [Arguments("https://example.com/order?A=^null", "order?A=^null")]
    [Arguments("myapp:order?OrderId=42#Tab=2", "order?OrderId=42#Tab=2")]
    [Arguments("https://example.com/search?mail=a@b.dk;c", "search?mail=a%40b.dk%3Bc")]
    public void From_Then_IdShouldBeExpected(string uri, string expectedId)
    {
        Id.From(new Uri(uri)).Value!.ToString().Should().Be(expectedId);
    }

    [Test]
    public void From_When_UriHasNoPath_Then_ResultShouldBeAnError()
    {
        using (new AssertionScope())
        {
            Id.From(new Uri("https://example.com/")).IsSuccess.Should().BeFalse();
            IdRoute.From(new Uri("https://example.com/")).IsSuccess.Should().BeFalse();
        }
    }

    [Test]
    public void ToUri_When_SchemeIsMissing_Then_UriShouldBeRelativeOrHttps()
    {
        var id = Id.Parse("order/Details?OrderId=42&A=^null#Tab=2", null);
        var route = IdRoute.Parse("shell>order?OrderId=42", null);

        using (new AssertionScope())
        {
            id.ToUri().IsAbsoluteUri.Should().BeFalse();
            id.ToUri().ToString().Should().Be("/order/Details?OrderId=42&A=%5Enull#Tab=2");
            Id.From(id.ToUri()).Value.Should().Be(id);
            id.ToUriWithHost("example.com").AbsoluteUri.Should().Be("https://example.com/order/Details?OrderId=42&A=%5Enull#Tab=2");
            id.ToUri("example.com", 8443).AbsoluteUri.Should().StartWith("https://example.com:8443/order");
            IdRoute.From(route.ToUri(null, null)).Value.Should().Be(route);
        }
    }

    [Test]
    public void ToUri_When_PortIsGiven_Then_ItShouldBeKept()
    {
        Id.Parse("order", null).ToUri("https", "example.com", 8443).ToString().Should().Be("https://example.com:8443/order");
    }

    [Test]
    [Arguments("shell", "https://example.com/shell")]
    [Arguments("shell>order?OrderId=42", "https://example.com/shell;order?OrderId=42")]
    [Arguments("shell>order?OrderId=42#Tab=2>details/Lines?LineId=7#Offset=3", "https://example.com/shell;order?OrderId=42@Tab=2;details/Lines?LineId=7#Offset=3")]
    [Arguments("shell#Tab=2>order", "https://example.com/shell@Tab=2;order")]
    [Arguments("search?q=a%3Eb%3B%40%23>search?q=^null", "https://example.com/search?q=a%3Eb%3B%40%23;search?q=%5Enull")]
    [Arguments("place?^1>order?x=1>list?5&y=[1]>list?[(X=1)]", "https://example.com/place?%5E1;order?x=1;list?5&y=[1];list?[(X=1)]")]
    [Arguments("A~B$C/Find(5)/Go(x=1)>order", "https://example.com/A~B$C/Find(5)/Go(x=1);order")]
    public void IdRouteToUri_Then_UriShouldBeExpectedAndReadBack(string text, string expectedUri)
    {
        var route = IdRoute.Parse(text, null);

        var result = route.ToUri("https", "example.com");

        using (new AssertionScope())
        {
            route.Path.Should().HaveCount(text.Split('>').Length);
            route.ToString().Should().Be(text);
            result.AbsoluteUri.Should().Be(expectedUri);
            IdRoute.From(result).Value.Should().Be(route);
            IdRoute.From(new Uri(result.AbsoluteUri)).Value.Should().Be(route);
            IdRoute.From(route.ToUriWithScheme("myapp")).Value.Should().Be(route);
        }
    }

    [Test]
    public void Parse_When_FirstArgumentHasNoName_Then_ItShouldNotBecomePartOfTheNextName()
    {
        var result = Id.Parse("order?5&x=1", null);

        using (new AssertionScope())
        {
            result.Arguments!.Items.Should().HaveCount(2);
            result.Arguments!.Items[1].Name.Should().Be("x");
        }
    }
}
