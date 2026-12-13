// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DisposerTests.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.Tests.Disposal;

using System;
using System.Threading.Tasks;
using global::Disposal.Interfaces;
using NSubstitute;
using Sundew.Base.Disposal;

public class DisposerTests
{
    [Test]
    public void Dispose_Then_DisposedShouldBeCalledOncePerDisposableInOrder()
    {
        var disposableReporter = Substitute.For<IDisposalReporter>();
        var disposable1 = Substitute.For<IDisposable>();
        var disposable2 = Substitute.For<IDisposable>();

        var testee = new Disposer.SynchronousDisposables(disposable1, disposable2);

        testee.Dispose(disposableReporter);

        Received.InOrder(() =>
        {
            disposableReporter.Disposed(Arg.Any<object>(), disposable1);
            disposableReporter.Disposed(Arg.Any<object>(), disposable2);
        });
    }

    [Test]
    public void Dispose_Then_DisposedAndOnDisposedAsyncShouldBeCalledOnceInOrder()
    {
        var disposableReporter = Substitute.For<IDisposalReporter>();
        var disposable = Substitute.For<IDisposable>();
        var asyncDisposable = Substitute.For<IAsyncDisposable>();
        var disposer = new Disposer.Disposers(new Disposer.Synchronous(disposable), new Disposer.Asynchronous(asyncDisposable));

        disposer.Dispose(disposableReporter);

        Received.InOrder(() =>
        {
            disposableReporter.Disposed(Arg.Any<object>(), disposable);
            disposableReporter.Disposed(Arg.Any<object>(), asyncDisposable);
        });
    }

    [Test]
    public async Task DisposeAsync_Then_DisposedShouldBeCalledOncePerDisposableInOrder()
    {
        var disposableReporter = Substitute.For<IDisposalReporter>();
        var disposable1 = Substitute.For<IDisposable>();
        var disposable2 = Substitute.For<IDisposable>();

        var testee = new Disposer.SynchronousDisposables(disposable1, disposable2);

        await testee.DisposeAsync(disposableReporter);

        Received.InOrder(() =>
        {
            disposableReporter.Disposed(Arg.Any<object>(), disposable1);
            disposableReporter.Disposed(Arg.Any<object>(), disposable2);
        });
    }

    [Test]
    public async Task DisposeAsync_Then_DisposedAndOnDisposedAsyncShouldBeCalledOnceInOrder()
    {
        var disposableReporter = Substitute.For<IDisposalReporter>();
        var disposable = Substitute.For<IDisposable>();
        var asyncDisposable = Substitute.For<IAsyncDisposable>();
        var disposer = new Disposer.Disposers(new Disposer.Synchronous(disposable), new Disposer.Asynchronous(asyncDisposable));

        await disposer.DisposeAsync(disposableReporter);

        Received.InOrder(() =>
        {
            disposableReporter.Disposed(Arg.Any<object>(), disposable);
            disposableReporter.Disposed(Arg.Any<object>(), asyncDisposable);
        });
    }
}