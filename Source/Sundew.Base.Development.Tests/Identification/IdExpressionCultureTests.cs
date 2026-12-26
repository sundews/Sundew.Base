// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IdExpressionCultureTests.cs" company="Sundews">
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

public class IdExpressionCultureTests
{
    private const string Prefix = "IdExpressionCultureTests+IScroller~Sundew.Base.Development.Tests.Identification$Sundew.Base.Development.Tests/";
    private static readonly CultureInfo Danish = CultureInfo.GetCultureInfo("da-DK");

    public interface IScroller
    {
        void ScrollTo(string anchor);

        void ScrollTo(double offset);

        void ScrollTo(bool toEnd);

        void Select(int index);

        void Select(char key);

        void Show(ValueIdBuilderTests.OptionsAwareScroll scroll);
    }

    [Test]
    public void From_When_CurrentCultureIsDanish_Then_ArgumentsShouldBeInvariantAndOverloadShouldBeFound()
    {
        var offset = 310.5;

        using (new CultureScope(Danish))
        using (new AssertionScope())
        {
            foreach (var id in new[] { Id.From<IScroller>(x => x.ScrollTo(310.5)), Id.From<IScroller>(x => x.ScrollTo(offset)) })
            {
                id.ToString().Should().Be(Prefix + "ScrollTo(offset=310.5)");
                id.TryGetInputTypes().Value.Should().Equal([typeof(double)]);
                id.TryGetResultType().Value.Should().Be(typeof(void));
                id.TryGetTargetContainingType().Value.Should().Be(typeof(IScroller));
            }
        }
    }

    [Test]
    public void From_When_FormatProviderIsPassed_Then_ArgumentsShouldUseItAndOverloadShouldBeFoundWithIt()
    {
        var id = Id.From<IScroller>(x => x.ScrollTo(310.5), Danish);

        using (new AssertionScope())
        {
            id.ToString().Should().Be(Prefix + "ScrollTo(offset=310%2C5)");
            id.TryGetInputTypes(Danish).Value.Should().Equal([typeof(double)]);
            id.TryGetResultType(Danish).Value.Should().Be(typeof(void));
            id.TryGetTargetContainingType(Danish).Value.Should().Be(typeof(IScroller));
        }
    }

    [Test]
    public void From_When_ValueImplementsGetId_Then_ValueShouldBeBuiltWithTheFormatProvider()
    {
        var scroll = new ValueIdBuilderTests.OptionsAwareScroll(310.5, 3);

        using (new CultureScope(Danish))
        using (new AssertionScope())
        {
            Id.From<IScroller>(x => x.Show(Id.Argument<ValueIdBuilderTests.OptionsAwareScroll>()), scroll).ToString().Should().EndWith("=(Offset=310.5&Count=3))");
            Id.From<IScroller>(x => x.Show(Id.Argument<ValueIdBuilderTests.OptionsAwareScroll>()), scroll, Danish).ToString().Should().EndWith("=(Offset=310%2C5&Count=3))");
        }
    }

    [Test]
    [Arguments("ScrollTo(1E%2B20)", typeof(double))]
    [Arguments("ScrollTo(-5)", typeof(double))]
    [Arguments("ScrollTo(true)", typeof(bool))]
    [Arguments("ScrollTo(the%20top)", typeof(string))]
    [Arguments("ScrollTo(^null)", typeof(string))]
    [Arguments("Select(3)", typeof(int))]
    [Arguments("Select(%2F)", typeof(char))]
    public void TryGetInputTypes_When_MethodIsOverloaded_Then_OverloadShouldBeTheOneTheValueFits(string target, Type expectedType)
    {
        var result = Id.Parse(Prefix + target, CultureInfo.InvariantCulture).TryGetInputTypes();

        result.Value.Should().Equal([expectedType]);
    }

    [Test]
    [Arguments("Select(neither)")]
    [Arguments("Select(99999999999)")]
    [Arguments("Select(^null)")]
    [Arguments("Select((A=1))")]
    public void TryGetInputTypes_When_NoOverloadFitsTheValue_Then_ResultShouldBeAnError(string target)
    {
        var id = Id.Parse(Prefix + target, CultureInfo.InvariantCulture);

        using (new AssertionScope())
        {
            id.TryGetInputTypes().IsSuccess.Should().BeFalse();
            id.TryGetResultType().IsSuccess.Should().BeFalse();
        }
    }

    private sealed class CultureScope : IDisposable
    {
        private readonly CultureInfo previous = CultureInfo.CurrentCulture;

        public CultureScope(CultureInfo culture)
        {
            CultureInfo.CurrentCulture = culture;
        }

        public void Dispose()
        {
            CultureInfo.CurrentCulture = this.previous;
        }
    }
}
