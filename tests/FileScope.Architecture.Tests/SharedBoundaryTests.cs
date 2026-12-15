using FileScope.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace FileScope.Architecture.Tests;

[TestClass]
public sealed class SharedBoundaryTests
{
    private static readonly MetadataReference Runtime = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
    private static readonly CSharpCompilationOptions Library = new(OutputKind.DynamicallyLinkedLibrary,
        generalDiagnosticOption: ReportDiagnostic.Error);

    // A real assembly boundary without running a scanner, opening files or requiring Windows.
    private static readonly MetadataReference Core = CSharpCompilation.Create("FileScope.Core",
        [CSharpSyntaxTree.ParseText("""
            namespace FileScope.Core;
            public enum Status { Ready }
            public static class Origin { public static void Read() { } }
            public class Journal { public void Acknowledge() { } }
            """)], [Runtime], Library).ToMetadataReference();

    [TestMethod]
    [DataRow("Reader.Read();", "Reader.Read()")]
    [DataRow("Task.Run(() => Reader.Read());", "Reader.Read()")]
    [DataRow("Task.Run(journal.Acknowledge);", "journal.Acknowledge")]
    [DataRow("Action callback = Reader.Read;", "Reader.Read")]
    public async Task ReportsCoreOperationsAtTheActualCallSite(string code, string expected)
    {
        var diagnostic = (await Analyze(code)).Single();
        Assert.AreEqual("FSARCH001", diagnostic.Id);
        Assert.AreEqual(expected, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
    }

    [TestMethod]
    public async Task AcceptsResultValuesAndUnrelatedMethods()
    {
        var results = await Analyze("""
            _ = Status.Ready;
            Origin.Read();
            _ = "Reader.Read()";
            _ = nameof(Reader.Read);
            """);
        Assert.IsEmpty(results);
    }

    [TestMethod]
    [DataRow("Controls", "File.ReadAllText(path);")]
    [DataRow("Dialogs", "Func<string, bool> exists = File.Exists;")]
    [DataRow("Presentation", "Directory.GetFiles(path);")]
    [DataRow("Controls.Nested", "using var fileStream = new FileStream(path, FileMode.Open);")]
    [DataRow("Controls", "using var reader = new StreamReader(path);")]
    [DataRow("Dialogs", "using var writer = new StreamWriter(path);")]
    [DataRow("Presentation", "long size = info.Length;")]
    public async Task RejectsDirectFileAccess(string area, string code)
    {
        var diagnostic = (await Analyze(code, area)).Single();
        Assert.AreEqual("FSARCH004", diagnostic.Id);
    }

    [TestMethod]
    public async Task AllowsPathFormattingAndReadingAnExistingStream()
    {
        Assert.IsEmpty(await Analyze("Path.GetFileName(path); using var reader = new StreamReader(stream);"));
    }

    [TestMethod]
    public async Task AllowsNamesWithoutReadingFiles()
    {
        Assert.IsEmpty(await Analyze("_ = nameof(File.Open); _ = nameof(info.Length);"));
    }

    [TestMethod]
    public async Task AHelperNamespaceCannotBypassTheFileAccessRule()
    {
        var diagnostic = (await Analyze("File.Exists(path);", "Unrelated.Infrastructure")).Single();
        Assert.AreEqual("FSARCH004", diagnostic.Id);
    }

    [TestMethod]
    [DataRow("FileScope.App")]
    [DataRow("DuplicateFinder.App")]
    [DataRow("DuplicateFinder.Core")]
    public async Task SharedRulesDoNotBlockApplicationAndScannerWork(string assembly)
    {
        Assert.IsEmpty(await Analyze("File.Exists(path); Reader.Read();", assembly: assembly));
    }

    [TestMethod]
    [DataRow("FileScope.UI")]
    [DataRow("FileScope.Presentation")]
    public async Task BothLibrariesRejectCoreCallsAndFileAccess(string assembly)
    {
        var results = await Analyze("File.Exists(path); Reader.Read();", assembly: assembly);
        string[] expected = ["FSARCH001", "FSARCH004"];
        CollectionAssert.AreEquivalent(expected, results.Select(diagnostic => diagnostic.Id).ToArray());
        Assert.IsTrue(results.All(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
    }

    private static async Task<Diagnostic[]> Analyze(string body, string area = "Controls",
        string assembly = "FileScope.UI")
    {
        var source = CSharpSyntaxTree.ParseText($$"""
            using System;
            using System.IO;
            using System.Threading.Tasks;
            using FileScope.Core;
            using Reader = FileScope.Core.Origin;
            namespace {{area}};
            static class Origin { public static void Read() { } }
            class Example
            {
                void Show(string path, Journal journal, Stream stream, FileInfo info)
                {
                    {{body}}
                }
            }
            """);
        var compilation = CSharpCompilation.Create(assembly, [source], [Runtime, Core], Library);
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors));
        var analysis = compilation.WithAnalyzers([new SharedBoundaryAnalyzer()]);
        return [.. await analysis.GetAnalyzerDiagnosticsAsync()];
    }
}
