// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AttempterTests.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.Tests.Computation;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using Sundew.Base.Computation;

public class AttempterTests
{
    [Test]
    public void Attempt_Then_ResultsShouldEqualExpectedResults()
    {
        var expectedResults = new[] { true, true, false };
        var testee = new Attempter(2);

        var results = new List<bool>();
        foreach (var ignored in expectedResults)
        {
            results.Add(testee.Attempt());
        }

        results.Should().Equal(expectedResults);
    }

    [Test]
    public void Attempt_When_SucceedingAtFirstAttempt_Then_ResultShouldBeExpectedResult()
    {
        const int expectedResult = 5;
        var testee = new Attempter(2);

        var numberOfCalls = 0;
        var result = testee.Attempt(
            x =>
            {
                numberOfCalls = x.CurrentAttempt;
                return expectedResult;
            },
            ExceptionFilter.HandleAll());

        numberOfCalls.Should().Be(1);
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(expectedResult);
    }

    [Test]
    public void Attempt_When_SucceedingAtSecondAttempt_Then_ResultShouldBeExpectedResult()
    {
        const int expectedResult = 5;
        var testee = new Attempter(2);

        var numberOfCalls = 0;
        var result = testee.Attempt(
            x =>
            {
                numberOfCalls = x.CurrentAttempt;
                if (numberOfCalls == 1)
                {
                    throw new InvalidOperationException("Something went right");
                }

                return expectedResult;
            },
            ExceptionFilter.HandleOnly(typeof(SystemException)));

        numberOfCalls.Should().Be(2);
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(expectedResult);
    }

    [Test]
    public void Attempt_When_HandlingSystemExceptionAndInvalidOperationExceptionIsThrown_Then_AggregateExceptionShouldBeThrownAfter2Attempts()
    {
        var testee = new Attempter(2);

        var numberOfCalls = 0;
        var test = () => testee.Attempt(
            x =>
            {
                numberOfCalls = x.CurrentAttempt;
                throw new InvalidOperationException("Something went right");
            },
            ExceptionFilter.HandleOnly(typeof(SystemException)));

        test.Should().Throw<AggregateException>().Which.InnerExceptions.Should().Contain(x => x is InvalidOperationException);
        numberOfCalls.Should().Be(2);
    }

    [Test]
    public void Attempt_When_HandlingAllExceptionsAndTaskCancelledExceptionIsThrown_Then_ItShouldBeThrownAfter1Attempt()
    {
        var testee = new Attempter(2);

        var numberOfCalls = 0;
        var test = () => testee.Attempt(
            x =>
            {
                numberOfCalls = x.CurrentAttempt;
                throw new TaskCanceledException("Something went right");
            },
            ExceptionFilter.HandleAll());

        test.Should().Throw<TaskCanceledException>();
        numberOfCalls.Should().Be(1);
    }

    [Test]
    public void Attempt_When_HandlingAllExceptionOperationCancelledExceptionAndDifferentExceptionIsThrown_Then_AggregateExceptionShouldBeThrownAfter2Attempts()
    {
        var testee = new Attempter(2);

        var numberOfCalls = 0;
        var test = () => testee.Attempt(
            x =>
            {
                numberOfCalls = x.CurrentAttempt;
                throw new DivideByZeroException("Something went right");
            },
            ExceptionFilter.HandleAllExcept(typeof(InvalidOperationException)));

        test.Should().Throw<AggregateException>().Which.InnerExceptions.Should().Contain(x => x is DivideByZeroException);
        numberOfCalls.Should().Be(2);
    }

    [Test]
    public void Attempt_When_AllAttemptsReturnErrors_Then_CountShouldBeNumberOfFailedAttempts()
    {
        var testee = new Attempter(3);

        var result = testee.Attempt(
            x => R.Error<int, string>($"Error {x.CurrentAttempt}"),
            ExceptionFilter.HandleAll());

        result.IsSuccess.Should().BeFalse();
        result.Error.Count.Should().Be(3);
        result.Error.Should().HaveCount(3);
        result.Error.Select(x => x.Error).Should().Equal("Error 1", "Error 2", "Error 3");
    }

    [Test]
    public async Task AttemptAsync_When_AllAttemptsThrowHandledExceptions_Then_CountShouldBeNumberOfFailedAttempts()
    {
        var testee = new Attempter(2);

        var result = await testee.AttemptAsync<int, string>(
            (_, _) => throw new InvalidOperationException("Failed"),
            ExceptionFilter.HandleAll());

        result.IsSuccess.Should().BeFalse();
        result.Error.Count.Should().Be(2);
    }

    [Test]
    public void FailedAttempts_When_Default_Then_CountShouldBeZeroAndEnumerationShouldBeEmpty()
    {
        FailedAttempts<string> testee = default;

        testee.Count.Should().Be(0);
        testee.Should().BeEmpty();
    }
}