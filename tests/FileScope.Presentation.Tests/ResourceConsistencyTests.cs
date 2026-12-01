using System.Buffers.Binary;
using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FileScope.App.ViewModels;
using FileScope.Core.Models;

namespace FileScope.Presentation.Tests;

/// <summary>
/// Checks relationships between shipped resources without loading WPF.
/// Compilation and the UI scenarios cover C# syntax and runtime bindings.
/// </summary>
[TestClass]
public sealed partial class ResourceConsistencyTests
{
    private const string Shared = "FileScope.Shared";
    private const string FileScopeApp = "FileScope.App";
    private const string DuplicateFinderApp = "DuplicateFinder.App";

    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Behaviors = "clr-namespace:FileScope.App.Behaviors";

    [TestMethod]
    public void FileScopeTranslations() => CheckTranslations(FileScopeApp);

    [TestMethod, TestCategory("DuplicateFinder")]
    public void DuplicateFinderTranslations() => CheckTranslations(DuplicateFinderApp);

    [TestMethod, TestCategory("Shared")]
    public void SharedTranslations() => CheckTranslations(Shared);

    private static void CheckTranslations(string catalog)
    {
        var baseline = ReadStrings(catalog, "en");
        Assert.IsNotEmpty(baseline, $"{catalog}: empty neutral resource set.");

        foreach (var language in LocalizationService.Instance.Languages)
        {
            var translated = ReadStrings(catalog, language.CultureName);
            var context = $"{catalog}/{language.CultureName}";
            AssertSameKeys(baseline.Keys, translated.Keys, context);

            foreach (var (key, value) in translated)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(value), $"{context}/{key}: empty translation.");

                CollectionAssert.AreEqual(Placeholders(baseline[key]), Placeholders(value),
                    $"{context}/{key}: format placeholders differ.");
            }
        }
    }

    [TestMethod]
    public void FileScopeXamlLocalizationKeysExist() => CheckXamlKeys(FileScopeApp, "Source.Xaml.FileScope.");

    [TestMethod, TestCategory("DuplicateFinder")]
    public void DuplicateFinderXamlLocalizationKeysExist() => CheckXamlKeys(DuplicateFinderApp, "DuplicateFinder.Xaml.");

    private static void CheckXamlKeys(string application, string xamlPrefix)
    {
        var keys = ApplicationKeys(application);

        foreach (var (name, document) in ReadXaml(xamlPrefix).Concat(ReadXaml("Source.Xaml.Shared.")))
        {
            foreach (var attribute in document.Descendants().Attributes())
            {
                foreach (Match match in LocalizationReference().Matches(attribute.Value))
                {
                    string key = match.Groups[1].Value;
                    Assert.Contains(key, keys, $"{application}/{name}: unknown localization key {key}.");
                }
            }
        }
    }

    [TestMethod]
    public void FileScopeButtonsUseCommands() => CheckButtonCommands("Source.Xaml.FileScope.");

    [TestMethod, TestCategory("DuplicateFinder")]
    public void DuplicateFinderButtonsUseCommands() => CheckButtonCommands("DuplicateFinder.Xaml.");

    [TestMethod, TestCategory("Shared")]
    public void SharedButtonsUseCommands() => CheckButtonCommands("Source.Xaml.Shared.");

    private static void CheckButtonCommands(string prefix)
    {
        foreach (var (name, document) in ReadXaml(prefix))
        {
            foreach (var button in document.Descendants(Wpf + "Button"))
            {
                var label = (string?)button.Attribute(Xaml + "Name") ?? (string?)button.Attribute("Content");
                Assert.IsFalse(string.IsNullOrWhiteSpace((string?)button.Attribute("Command")),
                    $"{name} / {label}: bind the action to a command.");
                Assert.IsFalse(button.Attributes().Any(a => a.Name.LocalName is "Click" or "Button.Click"),
                    $"{name} / {label}: a second click handler can execute the action twice.");
            }
        }
    }

    [TestMethod]
    public void ModelLabelsExist()
    {
        var available = ApplicationKeys(FileScopeApp);
        var hashIds = Enum.GetNames<ChecksumAlgorithm>().ToHashSet(StringComparer.Ordinal);
        var keys = Enum.GetNames<RowStatus>().Select(value => "Row_" + value)
            .Concat(Enum.GetNames<HashFormat>().Select(value => "HashFormat_" + value))
            .Concat(Enum.GetValues<AnalysisError>().Where(value => value != AnalysisError.None)
                .Select(value => "Error_" + value))
            .Concat(Enum.GetValues<SignatureStatus>().Where(value => value != SignatureStatus.Valid)
                .Select(value => "Signature_" + value))
            .Concat(["Signature_ValidOnline", "Signature_ValidOffline"])
            .Concat(ColumnOption.CreateDefaults(LocalizationService.Instance)
                .Where(column => !hashIds.Contains(column.Id)).Select(column => "Column_" + column.Id));

        foreach (string key in keys)
            Assert.Contains(key, available, $"Missing model label: {key}.");
    }

    [TestMethod, TestCategory("Shared")]
    public void ThemePalettesHaveMatchingKeys()
    {
        var light = PaletteKeys(ReadXamlFile("LightThemePalette.xaml"));
        var dark = PaletteKeys(ReadXamlFile("DarkThemePalette.xaml"));

        AssertSameKeys(light, dark, "Light / Dark palettes");
    }

    [TestMethod, TestCategory("Shared")]
    public void DynamicResourcesExistInBothPalettes()
    {
        // WPF's Fluent theme supplies these resources.
        string[] fluentKeys =
        [
            "SystemFillColorAttentionBrush", "SystemFillColorCriticalBrush",
            "TextOnAccentFillColorSelectedTextBrush", "DataGridHeaderBackgroundPointerOver",
            "DefaultControlFocusVisualStyle", "DefaultExpanderToggleButtonDownStyle",
            "ExpanderContentBackground", "ExpanderHeaderBorderPointerOverBrush",
            "SymbolThemeFontFamily", "ExpanderChevronSize", "ExpanderChevronDownGlyph", "ExpanderChevronUpGlyph"
        ];
        var light = PaletteKeys(ReadXamlFile("LightThemePalette.xaml"));
        var dark = PaletteKeys(ReadXamlFile("DarkThemePalette.xaml"));

        foreach (var (name, document) in ReadXaml().Concat(ReadXaml("DuplicateFinder.Xaml.")))
        {
            foreach (var attribute in document.Descendants().Attributes())
            {
                foreach (Match match in DynamicReference().Matches(attribute.Value))
                {
                    string key = match.Groups[1].Value;
                    Assert.IsTrue(fluentKeys.Contains(key, StringComparer.Ordinal)
                        || (light.Contains(key) && dark.Contains(key)),
                        $"{name}: dynamic resource {key} must exist in both palettes.");
                }
            }
        }
    }

    [TestMethod]
    public void TableColumnsMatchTheOptionsCatalog()
    {
        var columns = TableColumns();
        string[] ids = columns.Select(column => (string?)column.Attribute(Behaviors + "ColumnLayoutBehavior.Id") ?? "").ToArray();
        string[] expected = ColumnOption.CreateDefaults(LocalizationService.Instance).Select(column => column.Id).ToArray();

        Assert.IsTrue(ids.All(id => !string.IsNullOrWhiteSpace(id)), "Every table column needs an ID.");
        CollectionAssert.AllItemsAreUnique(ids, "Table column IDs must be unique.");
        CollectionAssert.AllItemsAreUnique(expected, "Options column IDs must be unique.");
        AssertSameKeys(expected, ids, "Table / options columns");
    }

    [TestMethod]
    public void TableDefaultsKeepAutomaticWidthsAndPlainRows()
    {
        var grid = ReadXamlFile("MainWindow.xaml").Descendants(Wpf + "DataGrid").Single();

        Assert.AreEqual("0", (string?)grid.Attribute("AlternationCount"), "Alternating rows remain disabled.");
        Assert.IsNull(grid.Attribute("AlternatingRowBackground"));

        foreach (var column in TableColumns())
        {
            string id = (string?)column.Attribute(Behaviors + "ColumnLayoutBehavior.Id") ?? "";
            double minimum = double.Parse(column.Attribute("MinWidth")!.Value, CultureInfo.InvariantCulture);

            Assert.AreEqual("Auto", (string?)column.Attribute("Width"), $"Automatic width / {id}.");
            Assert.IsTrue(minimum > 0, $"Positive minimum width / {id}.");

            if (id == "Path")
            {
                Assert.IsNull(column.Attribute("MaxWidth"), "The saved path option controls its maximum width.");
            }
            else
            {
                double maximum = double.Parse(column.Attribute("MaxWidth")!.Value, CultureInfo.InvariantCulture);
                Assert.IsTrue(minimum <= maximum && maximum < 1000, $"Width bounds / {id}.");
            }
        }
    }

    [TestMethod, TestCategory("Shared")]
    public void SharedStylesKeepNativeControlTemplates()
    {
        var controls = ReadXamlFile("Controls.xaml");

        var template = controls.Descendants(Wpf + "ControlTemplate").Single();
        Assert.AreSame(controls.Root, template.Parent);
        Assert.AreEqual("ImmediateDownExpanderTemplate", (string?)template.Attribute(Xaml + "Key"));
        Assert.AreEqual("Expander", (string?)template.Attribute("TargetType"));
        Assert.IsFalse(controls.Descendants(Wpf + "Setter").Any(setter => (string?)setter.Attribute("Property") == "Template"),
            "Views opt in to the immediate expander. Shared styles must keep the native templates.");

        var tab = controls.Descendants(Wpf + "Style").Single(style => (string?)style.Attribute(Xaml + "Key") == "TabItemStyle");
        var hover = tab.Descendants(Wpf + "MultiTrigger").Single();
        var conditions = hover.Descendants(Wpf + "Condition")
            .ToDictionary(condition => (string)condition.Attribute("Property")!, condition => (string)condition.Attribute("Value")!);

        Assert.AreEqual("True", conditions["IsMouseOver"]);
        Assert.AreEqual("True", conditions["IsEnabled"]);
        Assert.AreEqual("False", conditions["IsSelected"], "The selected tab keeps its accent under the pointer.");

        var background = hover.Elements(Wpf + "Setter").Single(setter => (string?)setter.Attribute("Property") == "Background");
        Assert.AreEqual("{DynamicResource DataGridHeaderBackgroundPointerOver}", (string?)background.Attribute("Value"));
    }

    [TestMethod]
    public void SplashIsEmbeddedAndUsesTheSmallPng()
    {
        using var projectStream = OpenAsset("Source.AppProject.xml");
        var project = XDocument.Load(projectStream);
        var splashes = project.Descendants("SplashScreen").ToArray();

        Assert.HasCount(1, splashes);
        Assert.AreEqual("Resources/FileScopeSplash.png",
            splashes[0].Attribute("Include")?.Value.Replace('\\', '/'));

        using var image = OpenAsset("Source.Splash.png");
        Span<byte> header = stackalloc byte[24];
        image.ReadExactly(header);

        Assert.IsTrue(header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }), "PNG signature.");
        Assert.IsTrue(header.Slice(12, 4).SequenceEqual("IHDR"u8), "PNG dimension header.");
        Assert.AreEqual(256u, BinaryPrimitives.ReadUInt32BigEndian(header.Slice(16, 4)), "Splash width.");
        Assert.AreEqual(256u, BinaryPrimitives.ReadUInt32BigEndian(header.Slice(20, 4)), "Splash height.");
    }

    private static HashSet<string> ApplicationKeys(string application)
    {
        var keys = ReadStrings(application, "en").Keys.ToHashSet(StringComparer.Ordinal);
        foreach (var key in ReadStrings(Shared, "en").Keys)
            Assert.IsTrue(keys.Add(key), $"{application} also defines the shared key {key}.");

        return keys;
    }

    private static Dictionary<string, string> ReadStrings(string catalog, string culture)
    {
        var assembly = catalog == Shared ? typeof(LocalizationService).Assembly : typeof(ResourceConsistencyTests).Assembly;
        var manager = new ResourceManager(catalog + ".Resources.Strings", assembly);
        var resourceCulture = culture == "en" ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(culture);

        // No parent fallback: a missing translation must not pass as English.
        using var resources = manager.GetResourceSet(resourceCulture, createIfNotExists: true, tryParents: false);
        Assert.IsNotNull(resources, $"Missing resource set: {catalog}/{culture}.");

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in resources)
            values.Add((string)entry.Key, (string)entry.Value!);

        return values;
    }

    private static string[] Placeholders(string value) =>
        FormatPlaceholder().Matches(value).Select(match => match.Value).Order(StringComparer.Ordinal).ToArray();

    private static void AssertSameKeys(IEnumerable<string> expected, IEnumerable<string> actual, string context)
    {
        string[] missing = expected.Except(actual, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        string[] extra = actual.Except(expected, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        Assert.IsTrue(missing.Length == 0 && extra.Length == 0,
            $"{context}: missing [{string.Join(", ", missing)}]; unexpected [{string.Join(", ", extra)}].");
    }

    private static HashSet<string> PaletteKeys(XDocument document)
    {
        string[] keys = document.Root!.Elements().Select(element => element.Attribute(Xaml + "Key")!.Value).ToArray();

        Assert.IsTrue(keys.Length > 0, "A palette must contain resources.");
        CollectionAssert.AllItemsAreUnique(keys, "Palette resource keys must be unique.");
        return keys.ToHashSet(StringComparer.Ordinal);
    }

    private static XElement[] TableColumns() => ReadXamlFile("MainWindow.xaml").Descendants()
        .Where(element => element.Name.LocalName is "DataGridTextColumn" or "DataGridTemplateColumn" or "CellBoundTemplateColumn")
        .ToArray();

    private static IEnumerable<(string Name, XDocument Document)> ReadXaml(string prefix = "Source.Xaml.")
    {
        string[] names = typeof(ResourceConsistencyTests).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal)).ToArray();

        Assert.IsTrue(names.Length > 0, "XAML sources must be embedded in the test assembly.");

        foreach (string name in names)
        {
            using var stream = OpenAsset(name);
            yield return (name, XDocument.Load(stream));
        }
    }

    private static XDocument ReadXamlFile(string name) =>
        ReadXaml().Single(asset => asset.Name.EndsWith(name, StringComparison.Ordinal)).Document;

    private static Stream OpenAsset(string name)
    {
        var stream = typeof(ResourceConsistencyTests).Assembly.GetManifestResourceStream(name);
        Assert.IsNotNull(stream, $"Missing embedded test asset: {name}.");
        return stream;
    }

    [GeneratedRegex(@"\{\d+[^}]*\}", RegexOptions.CultureInvariant)]
    private static partial Regex FormatPlaceholder();

    [GeneratedRegex(@"(?:\{loc:Loc\s+|\{Binding\s+Strings\[)([A-Za-z_]\w*)", RegexOptions.CultureInvariant)]
    private static partial Regex LocalizationReference();

    [GeneratedRegex(@"\{DynamicResource\s+([A-Za-z_]\w*)\s*\}", RegexOptions.CultureInvariant)]
    private static partial Regex DynamicReference();
}
