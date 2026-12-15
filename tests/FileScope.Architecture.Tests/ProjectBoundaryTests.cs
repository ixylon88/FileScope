using System.Xml.Linq;

namespace FileScope.Architecture.Tests;

[TestClass]
public sealed class ProjectBoundaryTests
{
    // Check the union of declared edges, including conditional references, on every host.
    private static readonly Dictionary<string, XElement> Projects = ReadProjects();

    private static Dictionary<string, XElement> ReadProjects()
    {
        var assembly = typeof(ProjectBoundaryTests).Assembly;
        var projects = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("Project.", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            projects.Add(name["Project.".Length..^".csproj".Length], XElement.Load(stream));
        }
        return projects;
    }

    [TestMethod]
    public void SharedLoadsTheAnalyzerOnlyAtBuildTimeForBothTargets()
    {
        var project = Projects["FileScope.Shared"];
        var analyzer = project.Descendants("ProjectReference").Single(r => ProjectName(r) == "FileScope.Analyzers");
        Assert.AreEqual("Analyzer", (string?)analyzer.Attribute("OutputItemType"));
        Assert.AreEqual("false", (string?)analyzer.Attribute("ReferenceOutputAssembly"));
        Assert.AreEqual("all", (string?)analyzer.Attribute("PrivateAssets"));
        Assert.IsFalse(analyzer.AncestorsAndSelf().Any(item => item.Attribute("Condition") != null));
        string[] targets = ["net10.0", "net10.0-windows"];
        CollectionAssert.AreEquivalent(targets, project.Descendants("TargetFrameworks").Single().Value.Split(';'));
    }

    [TestMethod]
    public void CoreProjectsRemainPortable()
    {
        foreach (var name in new[] { "FileScope.Core", "DuplicateFinder.Core" })
        {
            var project = Projects[name];
            Assert.AreEqual("net10.0", project.Descendants("TargetFramework").Single().Value, name);
            Assert.IsFalse(project.Descendants("UseWPF").Any(item => item.Value != "false"), name);
            Assert.IsFalse(project.Descendants("FrameworkReference").Any(item =>
                item.Attribute("Include")?.Value.StartsWith("Microsoft.WindowsDesktop", StringComparison.Ordinal) == true), name);
        }
    }

    [TestMethod]
    public void ProductionReferencesStayWithinTheirBoundaries()
    {
        // Upper bounds only. Removing a dependency during #85 must not break the tests.
        var permitted = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["FileScope.Core"] = [],
            ["DuplicateFinder.Core"] = ["FileScope.Core"],
            ["FileScope.Shared"] = ["FileScope.Core"],
            ["FileScope.App"] = ["FileScope.Core", "FileScope.Shared"],
            ["DuplicateFinder.App"] = ["DuplicateFinder.Core", "FileScope.Shared"]
        };
        foreach (var name in Projects.Keys) CheckReferences([name]);

        void CheckReferences(string[] path)
        {
            var name = path[^1];
            foreach (var reference in Projects[name].Descendants("ProjectReference"))
            {
                if ((string?)reference.Attribute("ReferenceOutputAssembly") == "false") continue;
                var target = ProjectName(reference);
                string[] next = [.. path, target];
                var route = string.Join(" → ", next);
                Assert.DoesNotContain(target, path, $"Cyclic project dependency in {route}");
                Assert.Contains(target, permitted.GetValueOrDefault(name) ?? [], $"Unexpected project dependency in {route}");
                Assert.IsTrue(Projects.ContainsKey(target), $"Missing production project in {route}");
                CheckReferences(next);
            }
        }
    }

    private static string ProjectName(XElement reference) =>
        Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value.Replace('\\', '/'));
}
