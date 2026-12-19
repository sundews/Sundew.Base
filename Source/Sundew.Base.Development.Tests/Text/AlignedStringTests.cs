// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AlignedStringTests.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.Tests.Text;

using System;
using System.Globalization;
using AwesomeAssertions;
using Sundew.Base.Text;

public class AlignedStringTests
{
    [Test]
    [Arguments(1.23, "{0:12,-=><}", @"/----1.23----\")]
    [Arguments(1.20, "{0:12,-=><}", @"/-----1.2----\")]
    [Arguments(1.20, "{0:12,-=<}", @"/----1.2-----\")]
    [Arguments(1.23, "{0:12,-=<<}", @"/----1.23----\")]
    [Arguments(1.20, "{0:12,-=<<}", @"/----1.2-----\")]
    [Arguments(1.20, "{0:12,-<<}", @"/1.2---------\")]
    [Arguments(1.23, "{0:12,-<<}", @"/1.23--------\")]
    [Arguments(1.20, "{0:12,-><}", @"/---------1.2\")]
    [Arguments(1.23, "{0:12,-><}", @"/--------1.23\")]
    [Arguments(1.23, "{0:12, =><}", @"/    1.23    \")]
    [Arguments(1.20, "{0:12, =><}", @"/     1.2    \")]
    [Arguments(1.20, "{0:12, =<}", @"/    1.2     \")]
    [Arguments(1.23, "{0:12, =<<}", @"/    1.23    \")]
    [Arguments(1.20, "{0:12, =<<}", @"/    1.2     \")]
    [Arguments(1.20, "{0:12, <<}", @"/1.2         \")]
    [Arguments(1.23, "{0:12, <<}", @"/1.23        \")]
    [Arguments(1.20, "{0:12, ><}", @"/         1.2\")]
    [Arguments(1.23, "{0:12, ><}", @"/        1.23\")]
    [Arguments(1.2345678910111213, "{0:12,-=<>:N}", @"/----1.23----\")]
    [Arguments(1.2345678910111213, "{0:12,-=<>:N3}", @"/---1.235----\")]
    [Arguments(1.2345678910111213, "{0:12,-=<>}", @"/1.2345678910\")]
    [Arguments(1.2345678910111213, "{0:12,-=<<}", @"/678910111213\")]
    [Arguments(1.2345678910111213, "{0:12,-=<<:N}", @"/----1.23----\")]
    [Arguments(1.2345678910111213, "{0:12,-=<<:N3}", @"/---1.235----\")]
    [Arguments(1.2345678910111213, "{0:12,-=<>E:N14}", @"/1.234567891…\")]
    [Arguments(null, @"{0:12,-=<<}", @"/------------\")]
    [Arguments(Strings.Empty, @"{0:12,-=<<}", @"/------------\")]
    [Arguments("A long text that should be limited", "{0:12,-<>E}", @"/A long text…\")]
    [Arguments("A long text that should be limited", "{0:12,-<>D}", @"/A long te...\")]
    [Arguments("A long text that should be limited", "{0:12,-<<E}", @"/ …be limited\")]
    [Arguments("A long text that should be limited", "{0:12,-<<D}", @"/...e limited\")]
    [Arguments("A long text that should be limited", "{0:11,-<<D}", @"/ ...limited\")]
    [Arguments("A long text that should be limited", "{0:13,-<>E}", @"/A long text… \")]
    [Arguments("A long text that should be limited", "{0:10,-<>D}", @"/A long... \")]
    [Arguments("A long text             with space", "{0:18,-<>D}", @"/A long text...    \")]
    [Arguments("A long text             with space", "{0:18,-<>E}", @"/A long text…      \")]
    public void Format_Then_ResultShouldBeExpectedResult(object? value, string format, string expectedResult)
    {
        var result = AlignedString.FormatInvariant($@"/{format}\", value);

        result.Should().Be(expectedResult);
    }

    [Test]
    [Arguments(1.5, "{0}", "/1.5\\")]
    [Arguments(null, "{0}", "/\\")]
    [Arguments(1234.5, "{0:N2}", "/1,234.50\\")]
    [Arguments(1234.5, "{0::N2}", "/1,234.50\\")]
    [Arguments(1234.5, "{0:0.00}", "/1234.50\\")]
    [Arguments(1234.5, "{0:#,##0.0}", "/1,234.5\\")]
    [Arguments(1234.5, "{0:10, <>:0.00}", "/1234.50   \\")]
    [Arguments(1234.5, "{0:10, ><:#,##0.0}", "/   1,234.5\\")]
    [Arguments(123456789.0, "{0:8,-<>|\u2026:N0}", "/123,456\u2026\\")]
    [Arguments("A long text", "{0:8,-<>|~~}", "/A long~~\\")]
    [Arguments("A long text", "{0:8,-<<|~~}", "/~~g text\\")]
    [Arguments("A long text", "{0:4,-<>|}", "/A lo\\")]
    [Arguments("A long text", "{0:12,-<>|ab|cd}", "/A long text-\\")]
    [Arguments("A long text that should be limited", "{0:12,-<>|ab|cd}", "/A longab|cd \\")]
    [Arguments(1234.5, "{0:}", "/1234.5\\")]
    [Arguments(1234.5, "{0:12, <>:}", "/1234.5      \\")]
    [Arguments(1234.5, "{0:12, <>D:}", "/1234.5      \\")]
    [Arguments(1234.5, "{0:12, <>|:N2}", "/1,234.50    \\")]
    [Arguments("abc", "{0:5,\n<<}", "/abc\n\n\\")]
    [Arguments(1.5, "{0:\u0661\u0662, <>}", "/\u0661\u0662 <>\\")]
    public void Format_When_UsingValueFormats_Then_ResultShouldBeExpectedResult(object? value, string format, string expectedResult)
    {
        var result = AlignedString.FormatInvariant($@"/{format}\", value);

        result.Should().Be(expectedResult);
    }

    [Test]
    public void Format_When_UsingDateFormatWithAlignment_Then_ResultShouldBeExpectedResult()
    {
        var result = AlignedString.FormatInvariant("[{0:yyyy-MM-dd}] [{0:12,.><:yyyy-MM-dd}]", new DateTime(2020, 1, 2));

        result.Should().Be("[2020-01-02] [..2020-01-02]");
    }

    [Test]
    public void Format_When_MixingPlainAndAlignedItems_Then_ResultShouldBeExpectedResult()
    {
        var result = AlignedString.FormatInvariant("{0}: {1:6,.<>}", "x", "abc");

        result.Should().Be("x: abc...");
    }

    [Test]
    [Arguments("{0:12, <>DE}")]
    [Arguments("{0:12, <>D N2}")]
    [Arguments("{0:12, <>DD:N2}")]
    [Arguments("{0:12, <>E.}")]
    public void Format_When_TextFollowsTheLimit_Then_FormatExceptionShouldBeThrown(string format)
    {
        Action act = () => AlignedString.FormatInvariant(format, "A long text that should be limited");

        act.Should().Throw<FormatException>().WithMessage("*was invalid at index*");
    }

    [Test]
    [Arguments("{0:12, <>X}")]
    [Arguments("{0:12, <> }")]
    public void Format_When_LimitModeIsUnknown_Then_FormatExceptionShouldBeThrown(string format)
    {
        Action act = () => AlignedString.FormatInvariant(format, "A long text that should be limited");

        act.Should().Throw<FormatException>().WithMessage("Invalid limit mode*");
    }

    [Test]
    [Arguments("{0:12, <}")]
    [Arguments("{0:12, =}")]
    [Arguments("{0:12,-<x}")]
    public void Format_When_LimitIsMissing_Then_FormatExceptionShouldBeThrown(string format)
    {
        Action act = () => AlignedString.FormatInvariant(format, "A long text");

        act.Should().Throw<FormatException>().WithMessage("*is missing a limit*");
    }

    [Test]
    public void Format_When_ValueFormatContainsColons_Then_ResultShouldBeExpectedResult()
    {
        var value = new DateTime(2020, 1, 2, 3, 4, 5);

        var result = AlignedString.FormatInvariant("[{0:12, <>:HH:mm:ss}] [{0::HH:mm}]", value);

        result.Should().Be("[03:04:05    ] [03:04]");
    }

    [Test]
    public void Format_When_ValueIsNotFormattable_Then_ToStringShouldBeUsed()
    {
        var result = AlignedString.FormatInvariant("{0:12, <>:N2}", new object());

        result.Should().Be("System.Objec");
    }

    [Test]
    public void Format_When_InnerFormatterReturnsNull_Then_ToStringShouldBeUsed()
    {
        var result = AlignedString.Format(new NullFormatProvider(), "{0:15, <>:abc}", new object());

        result.Should().Be("System.Object  ");
    }

    [Test]
    public void Format_When_LimitStringIsLongerThanLength_Then_ArgumentOutOfRangeExceptionShouldBeThrown()
    {
        Action act = () => AlignedString.FormatInvariant("{0:2,-<>|~~~}", "A long text");

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Test]
    [Arguments("{0:6,-<<}", "-abc12")]
    [Arguments("{0:6,-><}", "abc12-")]
    [Arguments("{0:3,-<>}", "c12")]
    [Arguments("{0:3,-<<}", "abc")]
    public void Format_When_CultureIsRightToLeft_Then_AlignmentAndLimitShouldBeMirrored(string format, string expectedResult)
    {
        var result = AlignedString.Format(CultureInfo.GetCultureInfo("ar-SA"), format, "abc12");

        result.Should().Be(expectedResult);
    }

    private sealed class NullFormatProvider : IFormatProvider, ICustomFormatter
    {
        public object? GetFormat(Type? formatType) => formatType == typeof(ICustomFormatter) ? this : null;

        public string Format(string? format, object? arg, IFormatProvider? formatProvider) => null!;
    }
}
