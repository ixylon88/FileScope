using FileScope.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace FileScope.Architecture.Tests;

[TestClass]
public sealed class LayerTests
{
    private static readonly MetadataReference Runtime = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
    private static readonly CSharpCompilationOptions Library = new(OutputKind.DynamicallyLinkedLibrary,
        generalDiagnosticOption: ReportDiagnostic.Error);

    [TestMethod]
    [DataRow("FileScope.UI", "FileScope.Core")]
    [DataRow("FileScope.Presentation", "FileScope.Core")]
    [DataRow("FileScope.Contracts", "FileScope.Core")]
    [DataRow("FileScope.UI", "FileScope.Presentation")]
    [DataRow("FileScope.Presentation", "FileScope.UI")]
    [DataRow("FileScope.Presentation", "DuplicateFinder.Core")]
    [DataRow("FileScope.UI", "DuplicateFinder.Core")]
    [DataRow("DuplicateFinder.Core", "FileScope.UI")]
    [DataRow("DuplicateFinder.Core", "FileScope.Presentation")]
    [DataRow("FileScope.Core", "FileScope.UI")]
    [DataRow("FileScope.Core", "FileScope.Presentation")]
    [DataRow("FileScope.Core", "DuplicateFinder.Core")]
    [DataRow("FileScope.App", "DuplicateFinder.App")]
    [DataRow("FileScope.App", "DuplicateFinder.Core")]
    [DataRow("DuplicateFinder.App", "FileScope.App")]
    public async Task ReportsForbiddenReferencesEvenWhenUnused(string source, string target)
    {
        var result = (await Analyze(source, "", target)).Single();
        Assert.AreEqual("FSARCH002", result.Id);
        Assert.AreEqual(DiagnosticSeverity.Error, result.Severity);
        Assert.Contains(source, result.GetMessage());
        Assert.Contains(target, result.GetMessage());
    }

    [TestMethod]
    public async Task PermitsCommonContractsAppCompositionAndExistingScannerDependency()
    {
        foreach (var project in new[] { "FileScope.UI", "FileScope.Presentation", "FileScope.Core", "DuplicateFinder.Core" })
        {
            Assert.IsEmpty(await Analyze(project, "", "FileScope.Contracts"));
        }
        Assert.IsEmpty(await Analyze("DuplicateFinder.Core", "", "FileScope.Core"));
        Assert.IsEmpty(await Analyze("FileScope.App", "", "FileScope.Core", "FileScope.UI", "FileScope.Presentation", "PresentationFramework"));
        Assert.IsEmpty(await Analyze("DuplicateFinder.App", "", "FileScope.Core", "DuplicateFinder.Core", "FileScope.UI", "FileScope.Presentation"));
    }

    [TestMethod]
    [DataRow("public void Run() { }")]
    [DataRow("public int Sum(int x, int y) => x + y;")]
    [DataRow("public int Size => 42;")]
    [DataRow("public int Size { get { return 42; } }")]
    [DataRow("public Contract() { }")]
    [DataRow("public Contract(int value = 0) { }")]
    public async Task ReportsExplicitImplementationsOnlyInContracts(string member)
    {
        var code = $"public class Contract {{ {member} }}";
        var result = (await Analyze("FileScope.Contracts", code)).Single();
        Assert.AreEqual("FSARCH003", result.Id);
        Assert.AreEqual(DiagnosticSeverity.Error, result.Severity);
        Assert.IsTrue(result.Location.IsInSource);
        Assert.IsEmpty(await Analyze("FileScope.Presentation", code));
    }

    [TestMethod]
    public async Task AllowsDataAndInterfaceDeclarations()
    {
        var results = await Analyze("FileScope.Contracts", """
            public enum State { Ready, Complete }
            public record Result(string Path, State State);
            public sealed class Selection(string name) { public string Name { get; } = name; }
            public class Options { public int Count { get; init; } }
            public interface IReader { Result Read(string path); }
            """);
        Assert.IsEmpty(results);
    }

    [TestMethod]
    public async Task OptionalParametersDoNotGiveRecordsOrInterfacesAnImplementation()
    {
        var results = await Analyze("FileScope.Contracts", """
            public sealed record Entry(string Path, int? Code = null, bool IsDirectory = false);
            public interface IReader { Entry Read(string path, bool retry = false); }
            """);
        Assert.IsEmpty(results);
    }

    [TestMethod]
    public async Task DetectsADefaultInterfaceImplementation()
    {
        var result = (await Analyze("FileScope.Contracts", "public interface IReader { int Read() => 1; }")).Single();
        Assert.AreEqual("FSARCH003", result.Id);
    }

    [TestMethod]
    [DataRow("FileScope.Core", "PresentationCore")]
    [DataRow("DuplicateFinder.Core", "PresentationFramework")]
    [DataRow("FileScope.Presentation", "System.Xaml")]
    [DataRow("FileScope.Contracts", "PresentationFramework")]
    public async Task ReportsWpfReferencesInPortableLayers(string source, string reference)
    {
        var result = (await Analyze(source, "", reference, "WindowsBase")).Single();
        Assert.AreEqual("FSARCH005", result.Id);
        Assert.AreEqual(DiagnosticSeverity.Error, result.Severity);
        Assert.IsEmpty(await Analyze("FileScope.UI", "", reference));
    }

    private static async Task<Diagnostic[]> Analyze(string project, string source, params string[] references)
    {
        // Roslyn can bind to in-memory assemblies even on a host without the Windows desktop runtime.
        var targets = references.Select(name =>
            CSharpCompilation.Create(name, references: [Runtime], options: Library).ToMetadataReference());
        var compilation = CSharpCompilation.Create(project, [CSharpSyntaxTree.ParseText(source)], [Runtime, .. targets], Library);
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error);
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors));
        return [.. await compilation.WithAnalyzers([new LayerAnalyzer()]).GetAnalyzerDiagnosticsAsync()];
    }
}
