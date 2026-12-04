using System.IO;
using FileScope.TestSupport;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    [TestMethod]
    public async Task ExportCommandProtectsAFilteredSourceReachedThroughAJunction()
    {
        var root = Directory.CreateTempSubdirectory("FileScope-export-").FullName;
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, "inputs")).FullName;
            var link = Path.Combine(root, "linked inputs");
            using var junction = await TestDirectory.CreateDirectoryAliasAsync(link, folder);
            var original = Path.Combine(folder, "archive.json");
            File.WriteAllText(original, "original input");

            await WpfTestHost.RunAsync((_, strings) =>
            {
                var picker = new TestPicker { Files = [original], Destination = Path.Combine(link, "archive.json") };
                using var vm = CreateMainViewModel(new ImmediateAnalysis(), picker, strings, CreateOptions(strings));
                vm.BrowseCommand.Execute(null);
                PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 1);
                FilterByText(vm, "no matching row");
                foreach (var column in vm.Options.Columns) column.IsExportSelected = column.Id == "Name";
                Assert.AreEqual(0, vm.RowsView.Count);
                vm.ExportCommand.Execute(null);
                PumpUntil(() => !vm.IsBusy);
                Assert.AreEqual(strings["ExportSourceConflict"], vm.LastError);
                Assert.AreEqual("original input", File.ReadAllText(original));

                picker.Destination = Path.Combine(root, "archive.json");
                File.WriteAllText(picker.Destination, "old report");
                vm.ExportCommand.Execute(null);
                PumpUntil(() => !vm.IsBusy);
                Assert.IsFalse(vm.HasError);
                Assert.Contains("archive.json", File.ReadAllText(picker.Destination));
            });
        }
        finally { await TestDirectory.DeleteAsync(root); }
    }
}
