// --------------------------------------------------------------------------------------------------------------------
// <copyright file="NotificationOwnerGeneratorTests.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Generator.Development.Tests.Notifications;

extern alias NotificationsGenerator;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NotificationsGenerator::Sundew.Base.Notifications.Generator;

public class NotificationOwnerGeneratorTests
{
    private const string Usings = """
        using System.Threading;
        using System.Threading.Tasks;
        using Sundew.Base.Notifications;

        """;

    private const string TargetSubscriptionsImplementation = "global::Sundew.Base.Notifications.INotificationOwner.TargetSubscriptions";

    [Test]
    [Arguments("namespace Tests; public partial class Target : INotificationOwner { }", "Tests.Target.TargetSubscriptions.g.cs")]
    [Arguments("public partial class Target : INotificationOwner { }", "Target.TargetSubscriptions.g.cs")]
    [Arguments("namespace Tests; public partial record Target : INotificationOwner { }", "Tests.Target.TargetSubscriptions.g.cs")]
    [Arguments("namespace Tests; public sealed partial class Target : INotificationOwner { }", "Tests.Target.TargetSubscriptions.g.cs")]
    [Arguments("namespace Tests; public partial class Target<TKey, TValue> : INotificationOwner where TKey : notnull { }", "Tests.Target`2.TargetSubscriptions.g.cs")]
    [Arguments("namespace Tests; public partial class Outer<T> { internal sealed partial class Inner : INotificationOwner { } }", "Tests.Outer`1.Inner.TargetSubscriptions.g.cs")]
    [Arguments("namespace Tests; public interface IExtended : INotificationOwner { } public partial class Target : IExtended { }", "Tests.Target.TargetSubscriptions.g.cs")]
    [Arguments("namespace Tests; public interface IExtended : INotificationOwner { } public interface IFurtherExtended : IExtended { } public partial class Target : IFurtherExtended { }", "Tests.Target.TargetSubscriptions.g.cs")]
    [Arguments("namespace Tests; public partial class Target : INotificationOwner { } public partial class Target { }", "Tests.Target.TargetSubscriptions.g.cs")]
    [Arguments("namespace Tests; public partial class Base : INotificationOwner { } public partial class Derived : Base { }", "Tests.Base.TargetSubscriptions.g.cs")]
    [Arguments("namespace Tests; public partial class Base : INotificationOwner { } public partial class Derived : Base, INotificationOwner { }", "Tests.Base.TargetSubscriptions.g.cs")]
    public void Generate_WhenPartial_Then_TargetSubscriptionsShouldBeGeneratedOnce(string source, string expectedHintName)
    {
        var (diagnostics, compileErrors, generated) = Generate(Usings + source);

        diagnostics.Should().BeEmpty();
        compileErrors.Should().BeEmpty();
        generated.Should().ContainSingle().Which.FilePath.Should().EndWith(expectedHintName);
        generated[0].Text.Should().Contain(TargetSubscriptionsImplementation);
    }

    [Test]
    [Arguments("namespace Tests; public class Target : INotificationOwner { public Subscriptions TargetSubscriptions { get; } = new(); }")]
    [Arguments("namespace Tests; public partial class Target : INotificationOwner { public Subscriptions TargetSubscriptions { get; } = new(); }")]
    [Arguments("namespace Tests; public partial class Target : INotificationOwner { Subscriptions INotificationOwner.TargetSubscriptions { get; } = new(); }")]
    [Arguments("namespace Tests; public class Base : INotificationOwner { public Subscriptions TargetSubscriptions { get; } = new(); } public partial class Derived : Base, INotificationOwner { }")]
    [Arguments("namespace Tests; public interface IConcept : INotificationOwner { } public abstract class ConceptBase : IConcept { public Subscriptions TargetSubscriptions { get; } = new(); } public partial class Concept : ConceptBase { }")]
    [Arguments("namespace Tests; public interface IConcept : INotificationOwner { } public abstract class ConceptBase : IConcept { public Subscriptions TargetSubscriptions { get; } = new(); } public partial class Concept : ConceptBase, IConcept { }")]
    public void Generate_WhenTargetSubscriptionsIsImplemented_Then_NothingShouldBeGenerated(string source)
    {
        var (diagnostics, compileErrors, generated) = Generate(Usings + source);

        diagnostics.Should().BeEmpty();
        compileErrors.Should().BeEmpty();
        generated.Should().BeEmpty();
    }

    [Test]
    public void Generate_WhenPartial_Then_GeneratedPropertyShouldBeUsable()
    {
        const string source = """
            namespace Tests;

            public partial class Target : INotificationOwner
            {
                public Target(INotifyAny<object> notifyAny)
                {
                    notifyAny.Subscribe((string @event, CancellationToken cancellationToken) => default, this);
                }

                public int Count => ((INotificationOwner)this).TargetSubscriptions.Count;
            }
            """;

        var (diagnostics, compileErrors, generated) = Generate(Usings + source);

        diagnostics.Should().BeEmpty();
        compileErrors.Should().BeEmpty();
        generated.Should().ContainSingle();
    }

    [Test]
    [Arguments("namespace Tests; public class Target : INotificationOwner { }")]
    [Arguments("namespace Tests; public class Outer { public partial class Inner : INotificationOwner { } }")]
    public void Generate_WhenNotPartial_Then_NotPartialInfoShouldBeReportedAndNothingGenerated(string source)
    {
        var (diagnostics, compileErrors, generated) = Generate(Usings + source);

        diagnostics.Select(x => x.Id).Should().Equal("SBN0001");
        diagnostics.Should().OnlyContain(x => x.Severity == DiagnosticSeverity.Info);
        compileErrors.Should().NotBeEmpty();
        generated.Should().BeEmpty();
    }

    /// <summary>
    /// Runs the generator and returns its diagnostics, the errors of the resulting compilation together with any warnings in generated
    /// code, and the generated files.
    /// </summary>
    private static (List<Diagnostic> Diagnostics, List<string> CompileErrors, List<(string FilePath, string Text)> Generated) Generate(string source)
    {
        var parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        var compilation = CSharpCompilation.Create(
            "GeneratorTest",
            [CSharpSyntaxTree.ParseText(source, parseOptions, path: "Target.cs")],
            GetReferences(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var driver = CSharpGeneratorDriver.Create([new NotificationOwnerGenerator().AsSourceGenerator()], parseOptions: parseOptions);

        driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var generatorDiagnostics);

        var diagnostics = generatorDiagnostics.ToList();
        var compileErrors = outputCompilation.GetDiagnostics()
            .Where(x => x.Severity == DiagnosticSeverity.Error || (x.Severity == DiagnosticSeverity.Warning && IsGenerated(x.Location.SourceTree)))
            .Select(x => x.ToString())
            .ToList();
        var generated = outputCompilation.SyntaxTrees.Where(IsGenerated).Select(x => (x.FilePath, x.ToString())).ToList();
        return (diagnostics, compileErrors, generated);
    }

    private static bool IsGenerated(SyntaxTree? syntaxTree)
    {
        return syntaxTree?.FilePath.EndsWith(".g.cs") == true;
    }

    private static IEnumerable<MetadataReference> GetReferences()
    {
        // The list uses the platform's path separator: a semicolon on Windows, a colon elsewhere.
        var trustedAssemblies = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var sundewAssemblies = new[]
        {
            typeof(Sundew.Base.Notifications.Subscription).Assembly.Location,
            typeof(Sundew.Base.Collections.Parallelism).Assembly.Location,
            typeof(Sundew.Base.Disposal.DisposeAction).Assembly.Location,
        };

        // The generator assembly carries its own copy of the contract, so it must not be a reference of the compilation it runs on.
        var generatorAssembly = typeof(NotificationOwnerGenerator).Assembly.Location;
        return trustedAssemblies.Concat(sundewAssemblies).Distinct().Where(x => x != generatorAssembly).Select(x => MetadataReference.CreateFromFile(x));
    }
}
