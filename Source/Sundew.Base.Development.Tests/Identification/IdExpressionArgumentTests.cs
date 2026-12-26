// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IdExpressionArgumentTests.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.Tests.Identification;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq.Expressions;
using AwesomeAssertions;
using AwesomeAssertions.Execution;
using Sundew.Base.Identification;

public class IdExpressionArgumentTests
{
    private const string Prefix = "IdExpressionArgumentTests+ITarget~Sundew.Base.Development.Tests.Identification$Sundew.Base.Development.Tests/";
    private const string TestTypes = "~Sundew.Base.Development.Tests.Identification$Sundew.Base.Development.Tests=";
    private static readonly double StaticOffset = 4.5;

    public interface ITarget
    {
        double Current { get; }

        void One(double value);

        void Boxed(object value);

        void Optional(string value);

        void Optional(double value);

        void Optional(int? value);

        void OptionalDate(DateTime? value);

        void Show(IdTests.Position position);

        void Show(IdTests.Position position, int zoom);

        void Scroll(ValueIdBuilderTests.OptionsAwareScroll scroll);

        void Open(Place place);

        void Select(string text);

        void Select(int[] indexes);

        void Select(IReadOnlyList<string> names);

        void Select(List<IdTests.Position> positions);

        void Select(IReadOnlyDictionary<string, int> counts);

        void Select(Dictionary<int, IdTests.Position> positionsById);

        void Filter(Filter filter);
    }

    [Test]
    public void From_When_ArgumentIsConvertedOrComputed_Then_ArgumentShouldBeWritten()
    {
        var number = 5;
        var holder = new Holder(new Holder(null, 2.5), 1.5);

        using (new AssertionScope())
        {
            Verify(x => x.One(number), "One(value=5)", typeof(double));
            Verify(x => x.One(holder.Inner!.Value), "One(value=2.5)", typeof(double));
            Verify(x => x.One(StaticOffset), "One(value=4.5)", typeof(double));
            Verify(x => x.One(number + 0.5), "One(value=5.5)", typeof(double));
            Verify(x => x.One((int)holder.Value), "One(value=1)", typeof(double));
            Verify(x => x.One(Math.Abs(-3.5)), "One(value=3.5)", typeof(double));
            Verify(x => x.Boxed(number), "Boxed(value=5)", typeof(object));
            Verify(x => x.Show(new IdTests.Position(number + 1, (int)holder.Value)), $"Show(position!IdTests+Position{TestTypes}(X=6&Y=1))", typeof(IdTests.Position));
        }
    }

    [Test]
    public void From_When_ArgumentUsesTheTarget_Then_ItShouldThrowInsteadOfLosingTheArgument()
    {
        var act = () => Id.From<ITarget>(x => x.One(x.Current));

        act.Should().Throw<InvalidOperationException>();
    }

    [Test]
    public void From_When_PlaceholderHasNoValue_Then_ArgumentShouldBeLeftOpen()
    {
        var result = Id.From<ITarget>(x => x.One(Id.Argument<int>()));

        result.ToString().Should().Be(Prefix + "One()");
    }

    [Test]
    public void From_When_CapturedVariableIsIdentifiable_Then_ItsIdShouldBeWrittenAndReadBack()
    {
        var position = new IdTests.Position(1, 2);
        var scroll = new ValueIdBuilderTests.OptionsAwareScroll(310.5, 3);
        var place = new Place(InstanceId.Create(7));

        using (new AssertionScope())
        {
            var id = Verify(x => x.Show(position), $"Show(position!IdTests+Position{TestTypes}(X=1&Y=2))", typeof(IdTests.Position));
            id.Path!.Segments[0].Arguments!.Items[0].ValueId.ToValue(new IdTests.Position(0, 0), CultureInfo.InvariantCulture).Should().Be(position);
            id.Should().Be(Id.From<ITarget>(x => x.Show(new IdTests.Position(1, 2))));
            Verify(x => x.Open(place), $"Open(place!IdExpressionArgumentTests+Place{TestTypes}^7)", typeof(Place));
            Id.From<ITarget>(x => x.Scroll(scroll), CultureInfo.GetCultureInfo("da-DK")).ToString().Should().EndWith("=(Offset=310%2C5&Count=3))");
        }
    }

    [Test]
    public void From_When_CapturedVariableIsNullable_Then_OverloadShouldBeFound()
    {
        int? value = 5;
        int? none = null;
        DateTime? date = new DateTime(2026, 12, 26);

        using (new AssertionScope())
        {
            Verify(x => x.Optional(value), "Optional(value!int=5)", typeof(int?));
            Verify(x => x.Optional(none), "Optional(value!int=^null)", typeof(int?));
            Verify(x => x.OptionalDate(date), "OptionalDate(value!DateTime~System$System.Private.CoreLib=12%2F26%2F2026%2000%3A00%3A00)", typeof(DateTime?));
        }
    }

    [Test]
    public void From_When_VariableHasAnotherNameThanTheParameter_Then_ParameterNameShouldBeWritten()
    {
        var a = 1;
        var b = 2;
        var start = 310.5;

        using (new AssertionScope())
        {
            Verify(x => x.One(start), "One(value=310.5)", typeof(double));
            var id = Verify(x => x.Show(new IdTests.Position(a, b)), $"Show(position!IdTests+Position{TestTypes}(X=1&Y=2))", typeof(IdTests.Position));
            id.Path!.Segments[0].Arguments!.Items[0].ValueId.ToValue(new IdTests.Position(0, 0), CultureInfo.InvariantCulture).Should().Be(new IdTests.Position(a, b));
        }
    }

    [Test]
    public void From_When_ArgumentIsAList_Then_ItemsShouldBeWrittenAndOverloadShouldBeFound()
    {
        var numbers = new[] { 1, -2 };
        var positions = new List<IdTests.Position> { new(1, 2), new(3, 4) };
        var position = $"!IdTests+Position{TestTypes}";

        using (new AssertionScope())
        {
            Verify(x => x.Select(numbers), "Select(indexes=[1,-2])", typeof(int[]));
            Verify(x => x.Select(new[] { numbers[0], 5 }), "Select(indexes=[1,5])", typeof(int[]));
            Verify(x => x.Select(new List<string> { "a,b", string.Empty, "c]" }), "Select(names=[a%2Cb,^empty,c%5D])", typeof(IReadOnlyList<string>));
            Verify(x => x.Select(positions), $"Select(positions=[{position}(X=1&Y=2),{position}(X=3&Y=4)])", typeof(List<IdTests.Position>));
            Verify(x => x.Select(new List<IdTests.Position>(positions)), $"Select(positions=[{position}(X=1&Y=2),{position}(X=3&Y=4)])", typeof(List<IdTests.Position>));
            Verify(x => x.Select("[1,2]"), "Select(text=%5B1%2C2%5D)", typeof(string));
        }
    }

    [Test]
    public void From_When_ArgumentIsADictionary_Then_EntriesShouldBeWrittenAndOverloadShouldBeFound()
    {
        var counts = new Dictionary<string, int> { ["a"] = 1, ["b&c"] = 2 };
        var positions = new Dictionary<int, IdTests.Position> { [7] = new(1, 2) };

        using (new AssertionScope())
        {
            Verify(x => x.Select(counts), "Select(counts=[(Key=a&Value=1),(Key=b%26c&Value=2)])", typeof(IReadOnlyDictionary<string, int>));
            Verify(x => x.Select(positions), $"Select(positionsById=[(Key=7&Value!IdTests+Position{TestTypes}(X=1&Y=2))])", typeof(Dictionary<int, IdTests.Position>));
        }
    }

    [Test]
    public void From_When_ConstructorHasNoArguments_Then_IdShouldBeParsable()
    {
        Verify(x => x.Filter(new Filter()), $"Filter(filter!IdExpressionArgumentTests+Filter{TestTypes}())", typeof(Filter));
    }

    private static Id Verify(Expression<Action<ITarget>> expression, string expectedPath, Type expectedInputType)
    {
        var result = Id.From(expression);

        result.ToString().Should().Be(Prefix + expectedPath);
        Id.Parse(result.ToString(), CultureInfo.InvariantCulture).Should().Be(result);
        result.TryGetInputTypes().Value.Should().Equal([expectedInputType]);
        return result;
    }

    public sealed record Filter;

    public sealed record Place(InstanceId Id) : IIdentifiable<InstanceId>;

    public sealed record Holder(Holder? Inner, double Value);
}
