using System.Xml.Linq;
using FileScope.Analyzers;
using Microsoft.CodeAnalysis;

namespace FileScope.Architecture.Tests;

[TestClass]
public sealed class ProjectBoundaryTests
{
    private static readonly XElement Production = ReadXml("Production.props");
    private static readonly Dictionary<string, XElement> Projects = ReadProjects();
    private static readonly XElement Diagram = ReadXml("ProjectDependencies.svg");
    private static readonly XElement Layers = ReadXml("ArchitectureLayers.svg");
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";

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
            var references = References(name).ToArray();
            Assert.Contains("FileScope.UI", references, name);
            Assert.Contains("FileScope.Presentation", references, name);
        }
    }

    [TestMethod]
    public void ProductionEnforcesAllArchitectureRulesWithoutExemptions()
    {
        var rules = new SharedBoundaryAnalyzer().SupportedDiagnostics.AddRange(new LayerAnalyzer().SupportedDiagnostics);
        CollectionAssert.AllItemsAreUnique(rules.Select(rule => rule.Id).ToArray());
        Assert.IsTrue(rules.All(rule => rule.IsEnabledByDefault &&
            rule.DefaultSeverity is DiagnosticSeverity.Warning or DiagnosticSeverity.Error));

        var repository = ReadXml("Repository.props");
        Assert.AreEqual("../Directory.Build.props", (string?)Production.Element("Import")?.Attribute("Project"));
        Assert.AreEqual("true", repository.Descendants("TreatWarningsAsErrors").Single().Value);
        Assert.IsEmpty(Production.Descendants("WarningsNotAsErrors"));
        foreach (var project in Projects.Values.Append(Production).Append(repository))
        {
            Assert.IsTrue(project.Descendants("TreatWarningsAsErrors").All(setting => setting.Value == "true"));
            foreach (var setting in project.Descendants("WarningsNotAsErrors").Concat(project.Descendants("NoWarn")))
                Assert.IsFalse(setting.Value.Contains("FSARCH", StringComparison.OrdinalIgnoreCase), setting.ToString());
        }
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
    public void DiagramLabelsMatchProductionProjectsAndTargetFrameworks()
    {
        var expected = Projects.Select(project =>
            $"{project.Key} ({project.Value.Descendants("TargetFramework").Single().Value})");
        var labels = Diagram.Descendants(Svg + "text").Where(text => (string?)text.Attribute("class") == "name");
        var shown = labels.Select(label =>
        {
            var target = label.Parent!.Elements(Svg + "text").Single(text => (string?)text.Attribute("class") == "target");
            return $"{label.Value} ({target.Value})";
        });
        CollectionAssert.AreEquivalent(expected.ToArray(), shown.ToArray());
    }

    [TestMethod]
    public void DiagramArrowsMatchDirectProductionReferences()
    {
        var arrows = Diagram.Descendants(Svg + "g").Single(group => (string?)group.Attribute("class") == "references");
        var shown = arrows.Elements(Svg + "path").Select(ReadArrow);
        CollectionAssert.AreEquivalent(DirectReferences().ToArray(), shown.ToArray());
    }

    [TestMethod]
    public void RingsPlaceEachProductionProjectInItsLayer()
    {
        var expected = Projects.Keys.Select(name => (Layer(name), name));
        var shown = Layers.Descendants(Svg + "text")
            .Select(label => (label.Parent?.Attribute("id")?.Value ?? "", label.Value));
        CollectionAssert.AreEquivalent(expected.ToArray(), shown.ToArray());
    }

    [TestMethod]
    public void RingArrowsShowOnlyReferencesWithinTheSameLayer()
    {
        var expected = DirectReferences().Where(edge => Layer(edge.From) == Layer(edge.To));
        var shown = Layers.Descendants(Svg + "path")
            .Where(path => path.Attribute("data-from") != null)
            .Select(ReadArrow);
        CollectionAssert.AreEquivalent(expected.ToArray(), shown.ToArray());
    }

    private static string Layer(string name)
    {
        if (name == "FileScope.Contracts") return "contracts";
        return Projects[name].Descendants("OutputType").Any(type => type.Value == "WinExe") ? "apps" : "libraries";
    }

    private static IEnumerable<(string From, string To)> DirectReferences() =>
        from source in Projects.Keys
        from target in References(source)
        select (source, target);

    private static (string From, string To) ReadArrow(XElement path) =>
        (path.Attribute("data-from")?.Value ?? "", path.Attribute("data-to")?.Value ?? "");

    [TestMethod]
    public void DeclaredProjectReferencesResolveWithoutCycles()
    {
        foreach (var name in Projects.Keys) CheckReferences([name]);

        static void CheckReferences(string[] path)
        {
            var name = path[^1];
            foreach (var target in References(name))
            {
                string[] next = [.. path, target];
                var route = string.Join(" → ", next);
                Assert.DoesNotContain(target, path, $"Cyclic project dependency in {route}");
                Assert.IsTrue(Projects.ContainsKey(target), $"Missing production project in {route}");
                CheckReferences(next);
            }
        }
    }

    private static IEnumerable<string> References(string name) =>
        Projects[name].Descendants("ProjectReference")
            .Where(reference => (string?)reference.Attribute("ReferenceOutputAssembly") != "false")
            .Select(ProjectName);

    private static string ProjectName(XElement reference) =>
        Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value.Replace('\\', '/'));
}
