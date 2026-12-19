// --------------------------------------------------------------------------------------------------------------------
// <copyright file="StringBuilderExtensionsTests.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.Tests.Text;

using System;
using System.Text;
using AwesomeAssertions;
using Sundew.Base.Text;

public class StringBuilderExtensionsTests
{
    [Test]
    public void ToString_When_PassingRange_Then_ResultShouldBeExpectedResult()
    {
        const string expectedResult = "1,2,3,4";
        var values = new[] { 1, 2, 3, 4 };
        var stringBuilder = new StringBuilder();
        stringBuilder.AppendItems(values, (builder, i) => builder.Append(i).Append(','));

        var result = stringBuilder.ToString(..^1);

        result.Should().Be(expectedResult);
    }

    [Test]
    public void ToStringWithoutLast_Then_ResultShouldBeExpectedResult()
    {
        const string expectedResult = "1,2,3,4";
        var values = new[] { 1, 2, 3, 4 };
        var stringBuilder = new StringBuilder().AppendItems(values, (builder, i) => builder.Append(i).Append(','));

        var result = stringBuilder.ToStringWithoutLast(0);

        result.Should().Be(expectedResult);
    }

    [Test]
    public void ToString_When_UserEndOffset_Then_ResultShouldBeExpectedResult()
    {
        const string expectedResult = "1, 2, 3, 4";
        var values = new[] { 1, 2, 3, 4 };
        const string separator = ", ";
        var stringBuilder = new StringBuilder().AppendItems(values, (builder, i) => builder.Append(i).Append(separator));

        var result = stringBuilder.ToString(0, separator);

        result.Should().Be(expectedResult);
    }

    [Test]
    public void Remove_When_UserEndOffset_Then_ResultShouldBeExpectedResult()
    {
        const string expectedResult = "1, 2, 3, 4";
        var values = new[] { 1, 2, 3, 4 };
        const string separator = ", ";
        var stringBuilder = new StringBuilder().AppendItems(values, (builder, i) => builder.Append(i).Append(separator));

        var result = stringBuilder.Remove(separator);

        result.ToString().Should().Be(expectedResult);
    }

    [Test]
    [Arguments("ab   cdefgh", 8, false, "ab...   ")]
    [Arguments("abcdefgh", 8, false, "abcdefgh")]
    [Arguments("abcdefghij", 8, false, "abcde...")]
    [Arguments("abcdef   gh", 8, true, "   ...gh")]
    [Arguments("abcdefghij", 8, true, "...fghij")]
    [Arguments("ab\t\u00A0\u2003cdefgh", 6, false, "ab...\t")]
    public void Append_When_ValueIsLimited_Then_WhitespaceNextToTheLimitIndicatorShouldBeMovedOutside(string value, int length, bool isLeft, string expectedResult)
    {
        var result = new StringBuilder().Append(value, length, ' ', Alignment.Left, Limit.WithDots(isLeft)).ToString();

        result.Should().Be(expectedResult);
    }

    [Test]
    [Arguments("abcdef", 2, false)]
    [Arguments("abcdef", 2, true)]
    [Arguments("a", int.MinValue + 2, false)]
    public void Append_When_LengthIsShorterThanLimitIndicator_Then_ArgumentOutOfRangeExceptionShouldBeThrown(string value, int length, bool isLeft)
    {
        var stringBuilder = new StringBuilder();

        Action act = () => stringBuilder.Append(value, length, ' ', Alignment.Left, Limit.WithDots(isLeft));

        act.Should().Throw<ArgumentOutOfRangeException>();
        stringBuilder.Length.Should().Be(0);
    }
}
