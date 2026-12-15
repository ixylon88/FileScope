using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;

namespace DuplicateFinder.Tests;

public sealed partial class DuplicateTests
{
    [TestMethod]
    public void LegacyAndPartialColumnListsKeepAllKnownColumnsAndTheMarkCheckbox()
    {
        var path = Path.Combine(_dir, "settings.json");
        var store = new SettingsStore(path);
        File.WriteAllText(path, """{"PathAutoWidth":false}""");
        var layout = new ResultColumns(store.Load(), LocalizationService.Instance);
        string[] defaults = ["Name", "Priority", "Variant", "Size", "Modified", "Streams", "Signature", "Catalog", "Publisher", "SHA256", "Diagnostic", "Path"];
        CollectionAssert.AreEqual(defaults, layout.ColumnOrder.ToArray());
        Assert.IsTrue(layout.Columns.All(column => column.IsShown));
        Assert.IsFalse(layout.PathAutoWidth);

        File.WriteAllText(path, """
            {"ColumnOrder":["SHA256","Unknown",null,"SHA256","Name"],"HiddenColumns":["Unknown","Name","Variant"]}
            """);
        layout.Restore(store.Load());
        CollectionAssert.AreEqual(defaults.Prepend("SHA256").Distinct().ToArray(), layout.ColumnOrder.ToArray());
        foreach (var column in layout.Columns)
        {
            Assert.AreEqual(column.Id != "Variant", column.IsShown);
            column.IsShown = false;
            Assert.AreEqual(column.Id == "Name", column.IsShown);
        }
        layout.ResetOrderCommand.Execute(null);
        CollectionAssert.AreEqual(defaults, layout.ColumnOrder.ToArray());
        Assert.AreEqual("Name", layout.Columns.Single(column => column.IsShown).Id);
    }

    [TestMethod]
    public void ConcurrentColumnOrderAndVisibilityEditsDoNotOverwriteEachOther()
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        var original = new Preferences { HiddenColumns = ["Size", "Priority"] };
        store.Save(original);
        var first = new ResultColumns(original, LocalizationService.Instance);
        var second = new ResultColumns(original, LocalizationService.Instance);
        first.Columns[^1].IsShown = false;
        store.SaveChanges(original, first.Capture(original));
        second.SelectedColumn = second.Columns[^1];
        second.MoveFirstCommand.Execute(null);
        store.SaveChanges(original, second.Capture(original));

        var reopened = new ResultColumns(store.Load(), LocalizationService.Instance);
        Assert.AreEqual("Path", reopened.Columns[0].Id);
        string[] hidden = ["Path", "Size", "Priority"];
        CollectionAssert.AreEquivalent(hidden,
            reopened.Columns.Where(column => !column.IsShown).Select(column => column.Id).ToArray());
    }
}
