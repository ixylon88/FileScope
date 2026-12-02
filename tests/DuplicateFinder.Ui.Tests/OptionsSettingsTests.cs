using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using DuplicateFinder.App;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using FileScope.Core.Models;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task SearchFolderListKeepsHorizontalScrollBarVisible(bool longPath) => WpfTestHost.RunAsync((app, _) =>
    {
        var path = longPath
            ? Path.Combine(_settingsFolder, string.Join(Path.DirectorySeparatorChar, Enumerable.Repeat("Long folder name", 16)))
            : @"C:\short";
        var window = ShowResults(new ResultsViewModel(), new ThemeService(app), new Preferences { Roots = [new SearchRoot(path, 1)] });
        InOptions(window, dialog =>
        {
            var grid = (DataGrid)dialog.FindName("RootsGrid");
            var viewer = (ScrollViewer)grid.Template.FindName("DG_ScrollViewer", grid);
            var bar = (ScrollBar)viewer.Template.FindName("PART_HorizontalScrollBar", viewer);
            Assert.IsTrue(bar.IsVisible);
            Assert.AreEqual(longPath, viewer.ScrollableWidth > 0);
            viewer.ScrollToRightEnd();
            DrainLayout();
            Assert.AreEqual(viewer.ScrollableWidth, viewer.HorizontalOffset, 1);
        });
        window.Close();
    });

    [TestMethod]
    public Task FileScopePickerStagesTheFullPathUntilOptionsAreSaved() => WpfTestHost.RunAsync((_, _) =>
    {
        Directory.CreateDirectory(_settingsFolder);
        var executable = Path.Combine(_settingsFolder, "FileScope.App.exe");
        File.WriteAllBytes(executable, []);
        var oldFolder = Directory.CreateDirectory(Path.Combine(_settingsFolder, "older"));
        var oldExecutable = Path.Combine(oldFolder.FullName, "FileScope.App.exe");
        File.WriteAllBytes(oldExecutable, []);
        var original = new Preferences { FileScopePath = oldExecutable };
        Store.Save(original);

        ChooseAndClose(save: false);
        ChooseAndClose(save: true);
        Assert.AreEqual(executable, FileScopeExecutable.Resolve(Store.Load().FileScopePath));
        var reopened = new OptionsWindow(Store.Load());
        Assert.AreEqual(executable, ((TextBlock)reopened.FindName("FileScopePathText")).Text);
        reopened.Close();

        void ChooseAndClose(bool save)
        {
            string? selection = null;
            var dialog = new OptionsWindow(Store.Load(), (_, _) => selection);
            dialog.Saving += Store.Save;
            var inspect = dialog.Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    var button = (Button)dialog.FindName("ChooseFileScopeButton");
                    var display = (TextBlock)dialog.FindName("FileScopePathText");
                    var tabs = (TabControl)((TabItem)dialog.FindName("SearchTab")).Parent;
                    tabs.SelectedIndex = 1;
                    dialog.UpdateLayout();
                    Assert.IsTrue(button.IsVisible && display.IsVisible);
                    button.Command.Execute(null);
                    Assert.AreEqual(original.FileScopePath, display.Text);
                    selection = executable;
                    button.Command.Execute(null);
                    Assert.AreEqual(executable, display.Text);
                    Assert.AreEqual(original.FileScopePath, Store.Load().FileScopePath);
                    (save ? dialog.SaveCommand : dialog.CloseCommand).Execute(null);
                }
                finally { if (dialog.IsVisible) dialog.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            dialog.ShowDialog();
            inspect.Task.GetAwaiter().GetResult();
            Assert.AreEqual(save ? executable : original.FileScopePath, Store.Load().FileScopePath);
        }
    });

    [TestMethod]
    public Task FactoryResetClearsSearchPathsAndWindowSettingsAndSurvivesRestart() => WpfTestHost.RunAsync((app, strings) =>
    {
        var size = new WindowPreferences(900, 650, true);
        var original = new Preferences
        {
            Roots = [new SearchRoot(_settingsFolder, 5)], FileScopePath = Path.Combine(_settingsFolder, "FileScope.App.exe"),
            Hashes = [ChecksumAlgorithm.MD5], Embedded = false, Catalogs = false, Online = true,
            SizeRange = new FileSizeRange(2, 100), PathAutoWidth = false, Theme = AppTheme.Dark,
            MainWindow = size, OptionsWindow = size, AboutWindow = size, ShortcutsWindow = size
        };
        Store.Save(original);
        var theme = new ThemeService(app);
        var window = ShowResults(new ResultsViewModel(), theme, original);
        InOptions(window, dialog =>
        {
            // Invalid unfinished input must survive a declined reset and must not block a confirmed one.
            var maximum = (TextBox)dialog.FindName("MaximumSize");
            maximum.Text = "invalid";
            var footer = new OptionsFooterChecks(dialog);
            footer.RequestReset(confirm: false);
            Assert.IsTrue(dialog.IsVisible);
            Assert.AreEqual("invalid", maximum.Text);
            Assert.AreEqual(original.FileScopePath, Store.Load().FileScopePath);
            using (File.OpenRead(Path.Combine(_settingsFolder, "settings.json")))
            {
                footer.RequestReset(confirm: true);
                Assert.IsTrue(dialog.IsVisible && footer.Error.IsVisible);
                Assert.AreEqual(original.FileScopePath, Store.Load().FileScopePath);
            }
            footer.RequestReset(confirm: true);
            Assert.IsFalse(dialog.IsVisible);
        });
        var defaults = new Preferences { Language = strings.DefaultLanguage };
        Assert.AreEqual(JsonSerializer.Serialize(defaults), JsonSerializer.Serialize(Store.Load()));
        Assert.AreEqual(WindowState.Normal, window.WindowState);
        Assert.AreEqual(defaults.Theme, theme.CurrentTheme);
        Assert.IsFalse(window.ScanCommand.CanExecute(null));
        window.Close();
        var afterClose = Store.Load();
        Assert.IsFalse(afterClose.MainWindow!.Maximized);
        Assert.AreEqual(JsonSerializer.Serialize(defaults), JsonSerializer.Serialize(afterClose with { MainWindow = null }));
    });
}
