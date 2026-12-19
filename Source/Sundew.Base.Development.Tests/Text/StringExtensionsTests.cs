// --------------------------------------------------------------------------------------------------------------------
// <copyright file="StringExtensionsTests.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.Tests.Text;

using AwesomeAssertions;
using Sundew.Base.Text;

public class StringExtensionsTests
{
    [Test]
    [Arguments(" a\tb\r\nc\u00A0d\u2003\u2028e\u0085 ", "abcde")]
    [Arguments("   ", "")]
    [Arguments("", "")]
    [Arguments("a b", "ab")]
    public void RemoveWhitespace_Then_ResultShouldBeExpectedResult(string input, string expectedResult)
    {
        var result = input.RemoveWhitespace();

        result.Should().Be(expectedResult);
    }

    [Test]
    public void RemoveWhitespace_When_InputHasNoWhitespace_Then_InputShouldBeReturned()
    {
        const string input = "abc";

        var result = input.RemoveWhitespace();

        result.Should().BeSameAs(input);
    }

    [Test]
    public void RemoveWhitespace_Then_EveryCharacterShouldBeRemovedExactlyWhenItIsWhitespace()
    {
        for (var code = 0; code <= char.MaxValue; code++)
        {
            var character = (char)code;
            var input = $"x{character}y";

            var result = input.RemoveWhitespace();

            result.Should().Be(char.IsWhiteSpace(character) ? "xy" : input, "U+{0:X4} should be handled like char.IsWhiteSpace", code);
        }
    }

    [Test]
    public void RemoveWhitespace_When_InputIsLongerThanStackBuffer_Then_ResultShouldBeExpectedResult()
    {
        var input = string.Concat(System.Linq.Enumerable.Repeat("ab cd\t", 100));

        var result = input.RemoveWhitespace();

        result.Should().Be(string.Concat(System.Linq.Enumerable.Repeat("abcd", 100)));
    }
}
