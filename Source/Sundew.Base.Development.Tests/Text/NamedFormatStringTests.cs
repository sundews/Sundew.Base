// --------------------------------------------------------------------------------------------------------------------
// <copyright file="NamedFormatStringTests.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.Tests.Text;

using System;
using System.Collections.Generic;
using AwesomeAssertions;
using Sundew.Base.Text;

public class NamedFormatStringTests
{
    [Test]
    [Arguments("Can this {Resemble->A.Path}.", new string[] { "Resemble->A.Path" }, new object[] { "work" }, "Can this work.")]
    [Arguments("Hello {Name}.", new string[] { "Name" }, new object[] { "World" }, "Hello World.")]
    [Arguments("{Greeting} how are you?", new string[] { "Greeting" }, new object[] { "Hello" }, "Hello how are you?")]
    [Arguments("What do you mean{Punctuation}", new string[] { "Punctuation" }, new object[] { "?" }, "What do you mean?")]
    [Arguments("Don't insert here: {{Escaped}}, but here: {Insertion}", new string[] { "Insertion" }, new object[] { "Inserted" }, "Don't insert here: {Escaped}, but here: Inserted")]
    [Arguments("Multiple insertions: {One}, {Two}", new string[] { "One", "Two" }, new object[] { "first", "second" }, "Multiple insertions: first, second")]
    [Arguments("Formatted number insertions: {One:N2}, {Two:N4}", new string[] { "One", "Two" }, new object[] { 1.23456, 9.87654321 }, "Formatted number insertions: 1.23, 9.8765")]
    [Arguments("Accept normal indices: {0:N2}, {1:N4}, {One:N3}, {Two:N2}", new string[] { "One", "Two" }, new object[] { 1.23456, 9.87654321 }, "Accept normal indices: 1.23, 9.8765, 1.235, 9.88")]
    [Arguments("Padding: {0,-10:N2}, {1,10:N4}, {One,-10:N3}, {Two,10:N2}", new string[] { "One", "Two" }, new object[] { 1.23456, 9.87654321 }, "Padding: 1.23      ,     9.8765, 1.235     ,       9.88")]
    [Arguments("Escaped around: {{{Name}}}", new string[] { "Name" }, new object[] { "World" }, "Escaped around: {World}")]
    [Arguments("Escaped after: {Name}}}", new string[] { "Name" }, new object[] { "World" }, "Escaped after: World}")]
    [Arguments("Escaped before: {{{Name}", new string[] { "Name" }, new object[] { "World" }, "Escaped before: {World")]
    [Arguments("Double escaped: {{{{Name}}}}", new string[] { "Name" }, new object[] { "World" }, "Double escaped: {{Name}}")]
    [Arguments("Adjacent: {One}{Two}", new string[] { "One", "Two" }, new object[] { "first", "second" }, "Adjacent: firstsecond")]
    [Arguments("Spaces in names: {First Name}", new string[] { "First Name" }, new object[] { "Ada" }, "Spaces in names: Ada")]
    public void FormatInvariant_Then_ResultShouldBeExpectedResult(string format, string[] names, object[] input, string expectedResult)
    {
        var testee = NamedFormatString.CreateInvariant(format, names);

        var result = testee.Format(input);

        result.Should().Be(expectedResult);
    }

    [Test]
    [Arguments("{}")]
    [Arguments("{,5}")]
    [Arguments("{:N2}")]
    [Arguments("{Name")]
    [Arguments("{Name,5")]
    [Arguments("Name}")]
    [Arguments("{Name}}")]
    [Arguments("{Name{}")]
    [Arguments("{Name:{0}}")]
    [Arguments("{Name,{0}}")]
    [Arguments("{")]
    public void TryCreateInvariant_When_FormatIsInvalid_Then_ResultShouldBeFalseWithoutUnknownNames(string format)
    {
        var result = NamedFormatString.TryCreateInvariant(format, ["Name"], out var namedFormatString, out var unknownNames);

        result.Should().BeFalse();
        unknownNames.Should().BeEmpty();
        namedFormatString.IsValid.Should().BeFalse();
    }

    [Test]
    [Arguments("{}")]
    [Arguments("{Name:{0}}")]
    [Arguments("Name}")]
    public void CreateInvariant_When_FormatIsInvalid_Then_FormatExceptionShouldBeThrown(string format)
    {
        Action act = () => NamedFormatString.CreateInvariant(format, ["Name"]);

        act.Should().Throw<FormatException>();
    }

    [Test]
    public void TryCreateInvariant_When_NameIsUnknown_Then_UnknownNamesShouldContainName()
    {
        var result = NamedFormatString.TryCreateInvariant("{Name} {Other}", ["Name"], out _, out var unknownNames);

        result.Should().BeFalse();
        unknownNames.Should().Equal(["Other"]);
    }

    [Test]
    [Arguments("{1}", "1")]
    [Arguments("{-1}", "-1")]
    public void TryCreateInvariant_When_IndexIsOutOfRange_Then_UnknownNamesShouldContainIndex(string format, string expectedUnknownName)
    {
        var result = NamedFormatString.TryCreateInvariant(format, ["Name"], out _, out var unknownNames);

        result.Should().BeFalse();
        unknownNames.Should().Equal([expectedUnknownName]);
    }

    [Test]
    public void CreateInvariant_When_FormatContainsEscapedBraces_Then_FormatNamesShouldBeExpectedResult()
    {
        var testee = NamedFormatString.CreateInvariant("{{{One}}} {{Two}} {Two,-3:N1}", ["One", "Two"]);

        string result = testee;

        result.Should().Be("{{{0}}} {{Two}} {1,-3:N1}");
        testee.FormatNames.Should().Equal(new[] { ("One", 0), ("Two", 1) });
    }

    [Test]
    public void FormatInvariant_When_FormatIsInvalid_Then_FormatExceptionShouldBeThrown()
    {
        Action act = () => NamedFormatString.FormatInvariant("{Dollar:{0}}", NamedValues.Create(("Dollar", "$")));

        act.Should().Throw<FormatException>();
    }

    [Test]
    public void FormatInvariant_When_UsingGetNamedValueAndFormatIsInvalid_Then_FormatExceptionShouldBeThrown()
    {
        Action act = () => NamedFormatString.FormatInvariant("{Dollar:{0}}", (name, _) => R.SuccessOption<string?>("$"));

        act.Should().Throw<FormatException>();
    }

    [Test]
    public void FormatInvariant_When_UsingNamedValuesWithEscapedBraces_Then_ContentShouldBeExpectedResult()
    {
        var result = NamedFormatString.FormatInvariant("{{{Dollar}}}, {DQ}}}, {0}", NamedValues.Create(("Dollar", "$"), ("DQ", "\"")), 4);

        result.Value!.Result.Should().Be("{$}, \"}, 4");
    }

    [Test]
    public void FormatInvariant_When_UsingGetNamedValueWithEscapedBraces_Then_ContentShouldBeExpectedResult()
    {
        var result = NamedFormatString.FormatInvariant("{{{Dollar}}}, {{DQ}}, {Dollar,3}, {0}", (name, _) => name switch { "Dollar" => R.SuccessOption("$"), _ => R.Error(), }, "4");

        result.Value!.Result.Should().Be("{$}, {DQ},   $, 4");
    }

    [Test]
    public void TryCreateInvariant_When_SameNameIsUnknownTwice_Then_UnknownNamesShouldContainItTwice()
    {
        var result = NamedFormatString.TryCreateInvariant("{X}{X}", ["Name"], out _, out var unknownNames);

        result.Should().BeFalse();
        unknownNames.Should().Equal(["X", "X"]);
    }

    [Test]
    public void CreateInvariant_When_NameLooksLikeAnIndex_Then_NameShouldWinOverIndex()
    {
        var testee = NamedFormatString.CreateInvariant("{0}-{1}", ["1", "0"]);

        string result = testee;

        result.Should().Be("{1}-{0}");
    }

    [Test]
    public void GetNullArguments_When_ItemsAreNextToEscapedBraces_Then_NullArgumentsShouldBeOrderedByIndex()
    {
        var testee = NamedFormatString.CreateInvariant("{Two}}} {{{1} {One}", ["One", "Two"]);

        var result = testee.GetNullArguments(null, null);

        result.Should().Equal(new[] { ("One", 0), ("Two", 1) });
    }

    [Test]
    public void FormatInvariant_When_FormatIsInvalidAndHasUnknownNames_Then_FormatExceptionShouldBeThrown()
    {
        Action act = () => NamedFormatString.FormatInvariant("{Unknown} {", NamedValues.Create(("Dollar", "$")));

        act.Should().Throw<FormatException>();
    }

    [Test]
    public void FormatInvariant_When_UsingGetNamedValueWithUnknownName_Then_ValueShouldBeRequestedOncePerName()
    {
        var requestedNames = new List<string>();

        var result = NamedFormatString.FormatInvariant(
            "{Unknown}{Dollar}{Dollar,2}{-1}",
            (name, _) =>
            {
                requestedNames.Add(name);
                return name == "Dollar" ? R.SuccessOption<string?>("$") : R.Error();
            });

        result.Error!.Names.Should().BeEquivalentTo(["Unknown", "-1"]);
        requestedNames.Should().Equal(["Unknown", "Dollar", "-1"]);
    }

    [Test]
    public void FormatInvariant_When_UsingGetNamedValueAfterUnknownName_Then_IndicesShouldStayAligned()
    {
        var result = NamedFormatString.FormatInvariant(
            "{Dollar}{Unknown}{Dollar}",
            (name, _) => name == "Unknown" ? R.SuccessOption<string?>(null) : R.SuccessOption<string?>("$"));

        result.Value!.Result.Should().Be("$$");
        result.Value!.HasNulls.Should().BeTrue();
    }

    [Test]
    public void ImplicitFormatOperator_Then_ResultShouldBeExpectedResult()
    {
        var testee = NamedFormatString.CreateInvariant("{One}, {Two}, {0}", ["One", "Two"]);

        string result = testee;

        result.Should().Be("{0}, {1}, {0}");
        testee.FormatNames.Should().Equal(new[] { ("One", 0), ("Two", 1) });
    }

    [Test]
    public void GetNullArguments_Then_NullNamesShouldBeExpectedResult()
    {
        var expectedResult = new List<(string Name, int Index)>() { ("Two", 1) };
        var testee = NamedFormatString.CreateInvariant("{One}, {Two}, {0}", ["One", "Two"]);

        var result = testee.GetNullArguments(1, null);

        result.Should().Equal(expectedResult);
        result.IsValid.Should().BeFalse();
    }

    [Test]
    public void FormatInvariant_When_PassingNullArray_Then_ArgumentNullExceptionShouldBeThrown()
    {
        var testee = NamedFormatString.CreateInvariant("{One}", ["One"]);
        object[]? array = null;

#pragma warning disable CS8604 // Possible null reference argument.
        Action act = () => testee.Format(array);
#pragma warning restore CS8604 // Possible null reference argument.

        act.Should().Throw<ArgumentNullException>();
    }

    [Test]
    public void FormatInvariant_Then_ResultShouldBeStringFormattedWithExpectedResult()
    {
        const string expectedResult = "$, \", 4";

        var result = NamedFormatString.FormatInvariant("{Dollar}, {DQ}, {0}", NamedValues.Create(("Dollar", "$"), ("DQ", "\"")), 4);
        result.TryGet(out var content, out var _);

        content!.Result.Should().Be(expectedResult);
    }

    [Test]
    public void FormatInvariant_Then_ContentShouldBeExpectedResult()
    {
        const string expectedResult = "$, \", 4";

        var result = NamedFormatString.FormatInvariant("{Dollar}, {DQ}, {0}", NamedValues.Create(("Dollar", "$"), ("DQ", "\"")), 4);

        result.TryGet(out var content, out var _);

        content!.Result.Should().Be(expectedResult);
    }

    [Test]
    public void FormatInvariant_When_PassingStringArray_Then_ContentShouldBeExpectedResult()
    {
        const string expectedResult = "$, \", 4";
        var arguments = new[] { "4" };

        var result = NamedFormatString.FormatInvariant("{Dollar}, {DQ}, {0}", NamedValues.Create(("Dollar", "$"), ("DQ", "\"")), arguments);

        result.TryGet(out var content, out var _);

        content!.Result.Should().Be(expectedResult);
    }

    [Test]
    public void FormatInvariant_When_AllNamesAreFound_Then_ContentShouldBeExpectedResult()
    {
        const string expectedResult = "$, \", 4";
        var arguments = new[] { "4" };

        var result = NamedFormatString.FormatInvariant("{Dollar}, {DQ}, {0}", (name, _) => name switch { "Dollar" => R.SuccessOption("$"), "DQ" => R.SuccessOption("\""), _ => R.SuccessOption(default(string?)), }, arguments);

        var content = result.Value!;

        content.Result.Should().Be(expectedResult);
        content.HasNulls.Should().BeFalse();
    }

    [Test]
    public void FormatInvariant_When_SomeNameMapToNull_Then_ContentShouldBeExpectedResult()
    {
        const string expectedResult = "$, , 4";
        var arguments = new[] { "4" };

        var result = NamedFormatString.FormatInvariant("{Dollar}, {DQ}, {0}", (name, _) => name switch { "Dollar" => R.SuccessOption("$"), _ => R.SuccessOption(default(string?)), }, arguments);

        var content = result.Value!;

        content.Result.Should().Be(expectedResult);
        content.HasNulls.Should().BeTrue();
    }

    [Test]
    public void FormatInvariant_When_OneNameCannotBeFound_Then_ContentShouldBeExpectedResult()
    {
        var arguments = new[] { "4" };

        var result = NamedFormatString.FormatInvariant("{Dollar}, {DQ}, {0}", (name, _) => name switch { "Dollar" => R.SuccessOption("$"), _ => R.Error(), }, arguments);

        var content = result.Error!;

        content.Names.Should().Equal(["DQ"]);
    }
}