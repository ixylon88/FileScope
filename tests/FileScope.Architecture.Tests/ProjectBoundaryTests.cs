using System.Xml.Linq;
using FileScope.Analyzers;
using Microsoft.CodeAnalysis;

namespace FileScope.Architecture.Tests;

[TestClass]
public sealed class ProjectBoundaryTests
{
    private static readonly XElement Production = ReadXml("Production.props");
    private static readonly Dictionary<string, XElement> Projects = ReadProjects();

    private static XElement ReadXml(string name)
    {
        using var stream = typeof(ProjectBoundaryTests).Assembly.GetManifestResourceStream(name)!;
        return XElement.Load(stream);
    }

    private static Dictionary<string, XElement> ReadProjects()
    {
        var assembly = typeof(ProjectBoundaryTests).Assembly;
        var projects = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("Project.", StringComparison.Ordinal)))
        {
            projects.Add(name["Project.".Length..^".csproj".Length], ReadXml(name));
        }
        return projects;
    }

    [TestMethod]
    public void ProductionLoadsTheAnalyzerOnlyAtBuildTime()
    {
        var analyzer = Production.Descendants("ProjectReference").Single(r => ProjectName(r) == "FileScope.Analyzers");
        Assert.AreEqual("Analyzer", (string?)analyzer.Attribute("OutputItemType"));
        Assert.AreEqual("false", (string?)analyzer.Attribute("ReferenceOutputAssembly"));
        Assert.AreEqual("all", (string?)analyzer.Attribute("PrivateAssets"));
        Assert.IsFalse(analyzer.AncestorsAndSelf().Any(item => item.Attribute("Condition") != null));
    }

    [TestMethod]
    public void BothApplicationsComposeTheTwoIndependentLibraries()
    {
        Assert.IsFalse(Projects.ContainsKey("FileScope.Shared"));
        var ui = Projects["FileScope.UI"];
        Assert.AreEqual("net10.0-windows", ui.Descendants("TargetFramework").Single().Value);
        Assert.AreEqual("true", ui.Descendants("UseWPF").Single().Value);

        foreach (var name in new[] { "FileScope.App", "DuplicateFinder.App" })
        {
            var references = Projects[name].Descendants("ProjectReference").Select(ProjectName).ToArray();
            Assert.Contains("FileScope.UI", references, name);
            Assert.Contains("FileScope.Presentation", references, name);
        }
    }

    [TestMethod]
    public void OnlyPendingArchitectureRulesMayRemainWarnings()
    {
        var rules = new SharedBoundaryAnalyzer().SupportedDiagnostics.AddRange(new LayerAnalyzer().SupportedDiagnostics);
        var ids = rules.Select(rule => rule.Id).ToArray();
        CollectionAssert.AllItemsAreUnique(ids);
        Assert.IsTrue(rules.All(rule => rule.IsEnabledByDefault && rule.DefaultSeverity == DiagnosticSeverity.Warning));
        Assert.AreEqual("true", ReadXml("Repository.props").Descendants("TreatWarningsAsErrors").Single().Value);
        var warnings = Production.Descendants("ArchitectureWarnings").Single().Value
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        CollectionAssert.AllItemsAreUnique(warnings);
        CollectionAssert.IsSubsetOf(warnings, ids);
        Assert.DoesNotContain("FSARCH001", warnings);
        Assert.DoesNotContain("FSARCH003", warnings);
        Assert.DoesNotContain("FSARCH004", warnings);
        Assert.DoesNotContain("FSARCH005", warnings);
        Assert.AreEqual("$(WarningsNotAsErrors);$(ArchitectureWarnings)", Production.Descendants("WarningsNotAsErrors").Single().Value);
        Assert.IsFalse(Production.Descendants("NoWarn").Any());
        Assert.IsFalse(Production.Descendants("TreatWarningsAsErrors").Any());
    }

    [TestMethod]
    public void PortableProjectsHaveASingleTargetWithoutWpf()
    {
        foreach (var name in new[] { "FileScope.Contracts", "FileScope.Core", "DuplicateFinder.Core", "FileScope.Presentation" })
        {
            var project = Projects[name];
            Assert.AreEqual("net10.0", project.Descendants("TargetFramework").Single().Value, name);
            Assert.IsEmpty(project.Descendants("TargetFrameworks"), name);
            Assert.IsEmpty(project.Descendants("UseWPF"), name);
        }
    }

    [TestMethod]
    public void DeclaredProjectReferencesResolveWithoutCycles()
    {
        // Layer policy is FSARCH002. An unconditional assertion here would override its warning stage.
        foreach (var name in Projects.Keys) CheckReferences([name]);

        static void CheckReferences(string[] path)
        {
            var name = path[^1];
            foreach (var reference in Projects[name].Descendants("ProjectReference"))
            {
                if ((string?)reference.Attribute("ReferenceOutputAssembly") == "false") continue;
                var target = ProjectName(reference);
                string[] next = [.. path, target];
                var route = string.Join(" → ", next);
                Assert.DoesNotContain(target, path, $"Cyclic project dependency in {route}");
                Assert.IsTrue(Projects.ContainsKey(target), $"Missing production project in {route}");
                CheckReferences(next);
            }
        }
    }

    private static string ProjectName(XElement reference) =>
        Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value.Replace('\\', '/'));
}
