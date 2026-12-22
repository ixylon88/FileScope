using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using DuplicateFinder.App;
using DuplicateFinder.App.Presentation;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Abstractions;
using DuplicateFinder.Core.Files;
using DuplicateFinder.Core.Models;
using DuplicateFinder.Core.Services;
using FileScope.Presentation.Tests;
using FileScope.TestSupport;
using FileScope.Ui.Tests;

using static FileScope.Ui.Tests.VisualTreeQueries;

namespace DuplicateFinder.Ui.Tests;

[TestClass]
public sealed partial class WindowTests
{
    private readonly string _settingsFolder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private SettingsStore Store => new(Path.Combine(_settingsFolder, "settings.json"));

    [TestCleanup]
    public Task RemoveSettings() => Directory.Exists(_settingsFolder) ? TestDirectory.DeleteAsync(_settingsFolder) : Task.CompletedTask;

    private static FoundFile FileAt(string name, int priority) => new(name, new("search", priority))
    { Group = 1, Variant = 1, Streams = StreamComparison.Identical };

    [TestMethod]
    public Task FilterBarDistinguishesOnlineAndCacheAndResetsTheView() => WpfTestHost.RunAsync((app, strings) =>
    {
        var online = FileAt("AlphaOnline.bin", 10);
        var offline = FileAt("AlphaOffline.bin", 0);
        online.Embedded = new(SignatureStatus.Valid, RevocationMode.Online);
        offline.Embedded = new(SignatureStatus.Valid, RevocationMode.OfflineCache);
        var model = new ResultsViewModel();
        model.Replace([online, offline]);
        model.Rows[0].Marked = true;
        var window = ShowResults(model, new ThemeService(app));
        var text = window.FilterField.Editor;
        var kind = (ComboBox)window.FindName("KindBox");
        var signature = (ComboBox)window.FindName("SignatureBox");
        var reset = (Button)window.FindName("ResetFiltersButton");

        ResultFilterChecks.Check(window, false);
        text.Text = "   ";
        ResultFilterChecks.Check(window, false);
        text.Focus();
        text.Text = " Alpha ";
        ResultFilterChecks.Check(window, true);
        kind.Focus();
        kind.SelectedValue = ResultKind.Duplicates;
        ResultFilterChecks.Check(window, true);
        Assert.AreEqual(" Alpha ", model.SearchText);
        Assert.AreEqual(ResultKind.Duplicates, model.SelectedKind);
        signature.SelectedValue = SignatureFilter.Exact(SignatureGroup.From(SignatureStatus.Valid, RevocationMode.OfflineCache)!.Value);
        Assert.AreSame(offline, model.View.Cast<ResultRow>().Single().File);
        Assert.IsTrue(model.Rows[0].Marked);
        Assert.AreSame(model.ResetFiltersCommand, reset.Command);
        Assert.IsTrue(reset.Command.CanExecute(null));

        var resets = 0;
        ((INotifyCollectionChanged)model.View).CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Reset) resets++;
        };
        text.Text = "Alpha";
        Assert.AreEqual(0, resets, "Trimming only the displayed input keeps the effective filter.");
        reset.Command.Execute(null);

        Assert.AreEqual(1, resets, "Resetting the three filters refreshes the grouped view once.");
        Assert.AreEqual("", text.Text);
        ResultFilterChecks.Check(window, false);
        Assert.AreEqual(ResultKind.AllFiles, kind.SelectedValue);
        Assert.AreEqual(SignatureFilter.All, signature.SelectedValue);
        Assert.HasCount(2, model.View.Cast<ResultRow>().ToArray());
        Assert.AreEqual(1, model.MarkedCount);

        window.Width = 720;
        window.UpdateLayout();
        var narrow = text.ActualWidth;
        window.Width = 1070;
        window.UpdateLayout();
        Assert.IsGreaterThan(narrow + 100, text.ActualWidth);
        var panel = (Grid)window.FindName("FiltersPanel");
        Assert.AreEqual(panel.ActualWidth, reset.TranslatePoint(new Point(reset.ActualWidth, 0), panel).X, 1.0);
    });

    [TestMethod]
    public Task BulkMarkCommandsIncludeHiddenFilesAndKeepTheSelectedRow() => WpfTestHost.RunAsync((app, strings) =>
    {
        strings.SetCulture("de");
        var model = new ResultsViewModel();
        model.Replace([FileAt(@"C:\shown\keep.bin", 10), FileAt(@"D:\hidden\copy.bin", 1),
            new(@"C:\shown\single.bin", new("root", 1))]);
        var bin = new RecordingRecycleBin();
        var window = ShowResults(model, new ThemeService(app), new Preferences { Roots = [new(@"C:\shown", 1)] }, recycleBin: bin);
        var grid = (DataGrid)window.FindName("Files");
        var markAll = (Button)window.FindName("MarkAllButton");
        var clear = (Button)window.FindName("ClearMarksButton");
        var recycle = (Button)window.FindName("RecycleButton");
        Assert.AreEqual("Alle Häkchen setzen", markAll.Content);
        Assert.AreEqual(strings["MarkAllTip"], markAll.ToolTip);
        Assert.IsTrue(markAll.IsEnabled);
        Assert.AreEqual("Alle Häkchen entfernen", clear.Content);
        Assert.IsFalse(clear.IsEnabled);

        model.SearchText = "shown";
        WpfTestHost.PumpUntil(() => !model.IsFiltering);
        var selected = model.Rows[0];
        selected.Group!.IsExpanded = true;
        grid.SelectedItem = selected;
        var countChanges = 0;
        model.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(model.MarkedCount)) countChanges++; };
        InvokeButton(markAll);

        Assert.AreEqual(1, countChanges);
        Assert.AreEqual(2, model.VisibleCount);
        Assert.AreEqual(3, model.MarkedCount);
        Assert.AreEqual(1, model.HiddenMarks);
        Assert.Contains(strings.Format("HiddenMarks", 1), window.Status.Text);
        Assert.HasCount(3, model.Manual());
        Assert.AreEqual(2, model.LastCopiesSelected());
        Assert.IsEmpty(bin.Paths);
        Assert.IsFalse(markAll.IsEnabled);
        Assert.AreSame(selected, grid.SelectedItem);
        Assert.IsTrue(selected.Group.IsExpanded);
        Assert.IsFalse(model.Rows[2].Group!.IsExpanded);
        Assert.IsTrue(clear.IsEnabled && recycle.IsEnabled);
        var check = VisualChildren<CheckBox>(grid).Single(box => box.DataContext == selected);
        Assert.IsTrue(check.IsChecked);

        countChanges = 0;
        InvokeButton(clear);

        Assert.AreEqual(1, countChanges);
        Assert.AreEqual(0, model.MarkedCount);
        Assert.IsEmpty(model.Manual());
        Assert.IsFalse(check.IsChecked);
        Assert.IsTrue(markAll.IsEnabled);
        Assert.IsFalse(clear.IsEnabled || recycle.IsEnabled);
        Assert.AreEqual(ExpectedStatus("Summary", strings.Format("Summary", 2, 3, 0, 0)), ((TextBlock)window.FindName("Status")).Text);
        Assert.AreSame(selected, grid.SelectedItem);
        Assert.AreEqual(selected.File.Path, new SelectedFileDetailsChecks(window).Path.Text);
        Assert.AreEqual("shown", model.SearchText);
        Assert.IsTrue(selected.Group.IsExpanded);
        Assert.IsFalse(model.Rows[2].Group!.IsExpanded);

        // Both commands work on a partial selection even when the filter hides every row.
        model.Rows[1].Marked = true;
        model.SearchText = "no matching file";
        WpfTestHost.PumpUntil(() => !model.IsFiltering);
        Assert.AreEqual(0, model.VisibleCount);
        Assert.IsTrue(markAll.IsEnabled && clear.IsEnabled);
        InvokeButton(markAll);
        Assert.AreEqual(3, model.HiddenMarks);
        Assert.AreEqual(0, model.VisibleCount);
        InvokeButton(clear);
        Assert.IsFalse(model.Rows[1].Marked);
        Assert.AreEqual(0, model.MarkedCount);
    });

    [TestMethod]
    public Task AboutShowsDuplicateFinderBrandVersionAndOfflineLicense() => WpfTestHost.RunAsync((app, strings) =>
    {
        var owner = ShowResults(new ResultsViewModel(), new ThemeService(app));
        DialogPlacementChecks.Check(owner, () => ShowResults(new ResultsViewModel(), new ThemeService(app), Store.Load()),
            () => Store.Load().AboutWindow, () => Store.Load().ShortcutsWindow);

        var about = AboutWindow.Create(width: 1, height: 600);
        Assert.AreEqual(about.MinWidth, about.Width);
        Assert.AreEqual(Math.Min(600, SystemParameters.WorkArea.Height), about.Height);
        about.Owner = owner;
        about.Show();
        Assert.IsNotNull(owner.Icon);
        Assert.IsNotNull(((Image)about.FindName("ProductIcon")).Source);
        Assert.AreEqual("DuplicateFinder", ((TextBlock)about.FindName("ProductName")).Text);
        var version = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        Assert.AreEqual(version, ((TextBlock)about.FindName("VersionValue")).Text);
        StringAssert.Contains(((TextBox)about.FindName("LicenseText")).Text, "MIT License");

        foreach (var language in strings.Languages)
        {
            strings.SetCulture(language.CultureName);
            about.UpdateLayout();
            StringAssert.Contains(about.Title, "DuplicateFinder");
            Assert.AreEqual(strings["AboutTitle"], about.Title);
            var features = ((ItemsControl)about.FindName("FeatureList")).Items.Cast<string>().ToArray();
            CollectionAssert.Contains(features, strings["AboutComparison"]);
            CollectionAssert.Contains(features, strings["AboutRecycle"]);
            Assert.IsFalse(features.Any(feature => feature.StartsWith('[')));
        }
    });

    [TestMethod]
    public Task FilterScopeIncludesCollapsedRowsAndAnInvisibleKeeper() => WpfTestHost.RunAsync((app, strings) =>
    {
        var model = new ResultsViewModel();
        model.Replace([FileAt("archive", 30), FileAt("backup", 20), FileAt("download", 10)]);
        model.Filter("download", ResultKind.Duplicates, SignatureFilter.All);
        var (filtered, all) = model.CreateCleanupPlans();
        Assert.AreEqual("archive", filtered.Items.Single().Keeper!.Path);
        Assert.AreEqual("download", filtered.Items.Single().File.Path);
        Assert.AreSame(all.Items[0], filtered.Items.Single());
        Assert.HasCount(2, all.Items);

        var dialog = new ScopeWindow(filtered, all);
        dialog.Show();
        Assert.IsTrue(((RadioButton)dialog.FindName("VisibleFiles")).IsChecked);
        Assert.IsTrue(((TextBlock)dialog.FindName("VisibleCount")).Text.Contains('1'));
        Assert.IsFalse(((RadioButton)dialog.FindName("AllFiles")).IsChecked);
    });

    [TestMethod]
    public Task EmptyFilterScopeRequiresExplicitChoiceToIncludeHiddenFiles() => WpfTestHost.RunAsync((app, strings) =>
    {
        var model = new ResultsViewModel();
        model.Replace([FileAt("high", 10), FileAt("low", 0)]);
        model.Filter("no match", ResultKind.AllFiles, SignatureFilter.All);
        var (filtered, all) = model.CreateCleanupPlans();
        var dialog = new ScopeWindow(filtered, all);
        dialog.Show();
        var confirm = (Button)dialog.FindName("Confirm");
        var cancel = VisualChildren<Button>(dialog).Single(button => button.IsCancel);
        Assert.AreEqual(8.0, cancel.TranslatePoint(new Point(), confirm).X - confirm.ActualWidth, 1.0);
        Assert.IsFalse(confirm.IsDefault);
        Assert.IsFalse(confirm.IsEnabled);
        Assert.IsFalse(confirm.Command.CanExecute(null));
        ((RadioButton)dialog.FindName("AllFiles")).IsChecked = true;
        Assert.IsTrue(confirm.IsEnabled);
        Assert.IsTrue(confirm.Command.CanExecute(null));
        Assert.IsFalse(dialog.Filtered);
    });

    [TestMethod]
    public Task EmptyRecycleResultPreservesTheExpandedGroupSelectionAndMarks() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace([FileAt("archive", 20), FileAt("copy", 10)]);
        model.Filter("copy", ResultKind.Duplicates, SignatureFilter.All);
        var window = ShowResults(model, new ThemeService(app));
        var grid = ExpandResults(window);
        var view = model.View;
        var row = model.Rows[1];
        row.Marked = true;
        grid.SelectedItem = row;

        model.RemoveMoved([]);
        window.UpdateLayout();

        Assert.AreSame(view, model.View);
        Assert.AreSame(row, grid.SelectedItem);
        Assert.IsTrue(VisualChildren<Expander>(grid).Single().IsExpanded);
        Assert.AreEqual(1, model.VisibleCount);
        Assert.AreSame(row.File, model.Manual().Single().File);
    });

    [TestMethod]
    public Task FailedRecycleKeepsTheExpandedSelectionAndUpdatesOnlyAffectedFilterMatches() => WpfTestHost.RunAsync((app, _) =>
    {
        var selected = FileAt("locked-copy.bin", 10);
        var other = FileAt("archive.bin", 1);
        var model = new ResultsViewModel();
        model.Replace([selected, other]);
        model.Filter("locked", ResultKind.Duplicates, SignatureFilter.All);
        var window = ShowResults(model, new ThemeService(app));
        var grid = ExpandResults(window);
        var details = new SelectedFileDetailsChecks(window);
        details.Expander.IsExpanded = true;
        var view = model.View;
        var row = model.Rows[0];
        var group = VisualChildren<Expander>(grid).Single();
        grid.SelectedItem = row;
        row.Marked = true;

        model.RemoveMoved([new(selected, false, "File is locked"), new(other, false, "Archive is locked")]);
        window.UpdateLayout();

        Assert.AreSame(view, model.View);
        Assert.AreSame(group, VisualChildren<Expander>(grid).Single());
        Assert.IsTrue(group.IsExpanded);
        Assert.AreSame(row, grid.SelectedItem);
        Assert.AreSame(selected, model.Manual().Single().File);
        Assert.Contains("File is locked", details.Editor.Text);
        Assert.AreEqual(2, model.VisibleCount);

        model.RemoveMoved([new(other, false, "Access denied")]);
        Assert.AreSame(row, model.View.Cast<ResultRow>().Single());
        Assert.AreSame(row, grid.SelectedItem);
        model.Filter("", ResultKind.Diagnostics, SignatureFilter.All);
        Assert.AreEqual(2, model.VisibleCount);
    });

    [TestMethod]
    public Task HiddenMarksSurviveFilterAndWarnAboutLastCopy() => WpfTestHost.RunAsync((app, strings) =>
    {
        var model = new ResultsViewModel();
        model.Replace([FileAt("high", 10), FileAt("low", 0)]);
        foreach (var row in model.Rows) row.Marked = true;
        model.Filter("high", ResultKind.AllFiles, SignatureFilter.All);
        Assert.HasCount(2, model.Manual());
        Assert.AreEqual(1, model.LastCopiesSelected());

        model.RemoveMoved([new(model.Rows[1].File, true, null)]);
        Assert.AreEqual(1, model.MarkedCount);
        Assert.AreEqual(0, model.Rows.Single().CurrentGroup);
        Assert.IsEmpty(model.CreateCleanupPlans().All.Items);
    });

    [TestMethod]
    public Task CleanupScopesShareThePlanUntilAFilterHidesRows() => WpfTestHost.RunAsync((_, _) =>
    {
        var model = new ResultsViewModel();
        var first = FileAt("copy-a", 10);
        var second = FileAt("copy-b", 5);
        var keeper = FileAt("archive", 30);
        model.Replace([first, keeper, second]);

        var (filtered, all) = model.CreateCleanupPlans();
        Assert.AreSame(all, filtered);
        CollectionAssert.AreEqual(new[] { second, first }, all.Items.Select(item => item.File).ToArray());

        model.Filter("copy-", ResultKind.Duplicates, SignatureFilter.All);
        (filtered, all) = model.CreateCleanupPlans();
        CollectionAssert.AreEqual(all.Items.ToArray(), filtered.Items.ToArray());
        Assert.IsTrue(filtered.Items.All(item => ReferenceEquals(item.Keeper, keeper)));

        model.RemoveMoved([new(second, true, null)]);
        var (nextFiltered, nextAll) = model.CreateCleanupPlans();
        Assert.AreSame(first, nextFiltered.Items.Single().File);
        Assert.AreSame(keeper, nextAll.Items.Single().Keeper);
        Assert.HasCount(2, all.Items);
    });

    [TestMethod]
    public Task MainAndOptionsUseTheSharedPalettesAndLocalizedDialogs() => WpfTestHost.RunAsync((app, strings) =>
    {
        var theme = new ThemeService(app);
        app.Dispatcher.VerifyAccess();
        theme.Apply(AppTheme.Dark);
        strings.SetCulture("de");
        var model = new ResultsViewModel();
        var settings = new Preferences();
        var window = new MainWindow(model, new DuplicateScanner(), new CleanupService(new WindowsRecycleBin()), settings, Store, theme, new FileShellService(), _settingsFolder);
        window.Show();
        var button = (Button)window.FindName("RecycleButton");
        Assert.IsFalse(button.IsEnabled);
        model.Replace([FileAt("one", 3)]);
        window.UpdateLayout();
        var grid = (DataGrid)window.FindName("Files");
        var group = VisualChildren<Expander>(grid).First();
        group.IsExpanded = true;
        window.UpdateLayout();

        var checkbox = VisualChildren<CheckBox>(grid).Single();
        var peer = new CheckBoxAutomationPeer(checkbox);
        ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!).Toggle();
        Assert.IsTrue(model.Rows.Single().Marked);
        Assert.IsTrue(button.IsEnabled);
        Assert.AreEqual("In den Papierkorb…", button.Content);
        var options = new OptionsWindow(settings) { Owner = window };
        options.Show();
        Assert.AreEqual("Optionen", options.Title);
        var themes = OptionsHeaderChecks.From(options).ThemeSelector.Items
            .Cast<FilterOption<AppTheme>>().ToDictionary(theme => theme.Value);
        Assert.AreEqual("Hell", themes[AppTheme.Light].Label);
        Assert.AreEqual("Dunkel", themes[AppTheme.Dark].Label);

        strings.SetCulture("zh-Hans");
        Assert.AreEqual("选项", options.Title);
        Assert.AreEqual("浅色", themes[AppTheme.Light].Label);
        Assert.AreEqual("深色", themes[AppTheme.Dark].Label);

        var shortcutsButton = (Button)window.FindName("ShortcutsButton");
        var work = SystemParameters.WorkArea;
        var defaults = ShortcutsWindow.Create();
        var shortcuts = ShortcutsWindow.Create(width: work.Width + 100, height: double.NaN);
        Assert.AreEqual(work.Width, shortcuts.Width);
        Assert.AreEqual(defaults.Height, shortcuts.Height);
        defaults.Close();

        shortcuts.Owner = window;
        shortcuts.Show();
        var help = window.InputBindings.OfType<KeyBinding>().Single(binding => binding.Key == Key.F1);
        Assert.AreSame(ApplicationCommands.Help, help.Command);
        Assert.AreSame(help.Command, shortcutsButton.Command);

        var firstTab = (TabItem)options.FindName("SearchTab");
        Assert.AreEqual(strings["SearchFolders"], firstTab.Header);
        TabHeaderChecks.Check(firstTab);
        var shortcut = ((Panel)shortcuts.FindName("ActionsList")).Children.Cast<HeaderedContentControl>()
            .Single(row => Equals(row.Header, strings["ShortcutFilterKeys"]));
        foreach (var language in strings.Languages)
        {
            strings.SetCulture(language.CultureName);
            DrainLayout();
            MenuButtonChecks.Check(window, strings);
            ShortcutDialogChecks.Check(shortcuts, strings, ["Scan", "Filter"], "Mark", "ContextMenu");
            Assert.AreEqual(strings["ShortcutsTitle"], AutomationProperties.GetName(shortcutsButton));
        }

        strings.SetCulture("de");
        shortcuts.UpdateLayout();
        Assert.AreEqual("Suchordner", firstTab.Header);
        Assert.IsTrue(VisualChildren<TextBlock>(shortcut).Any(text => text.Text == "Strg+F"));
        Assert.IsTrue(VisualChildren<TextBlock>(shortcut).Any(text => text.Text == strings["ShortcutFilterAction"]));
    });

    [TestMethod]
    public Task GroupHeadersOpenAndCloseWithoutMarkingFiles() => WpfTestHost.RunAsync((app, strings) =>
    {
        var theme = new ThemeService(app);
        foreach (var mode in new[] { AppTheme.Light, AppTheme.Dark })
        {
            theme.Apply(mode);
            var model = new ResultsViewModel();
            model.Replace([
                FileAt(@"C:\archive\keep.dat", 10),
                FileAt(@"C:\backup\copy.dat", 1),
                new FoundFile(@"C:\third\single.dat", new("third", 0))
            ]);
            var window = ShowResults(model, theme);
            var grid = (DataGrid)window.FindName("Files");
            window.UpdateLayout();

            Assert.AreEqual(strings["Column_Name"], grid.Columns[0].Header);
            Assert.IsFalse(VisualChildren<Button>(grid).Any(b => b.Command == DataGrid.SelectAllCommand && b.IsVisible));
            var groups = VisualChildren<Expander>(grid).ToArray();
            var duplicates = groups.Single(g => AutomationProperties.GetName(g) == strings.Format("GroupNumber", model.Rows[0].CurrentGroup));
            var singles = groups.Single(g => AutomationProperties.GetName(g) == strings["Singles"]);
            CheckGroupState(duplicates, expanded: false);
            CheckGroupState(singles, expanded: false);

            // The group arrow and shared expander follow the active theme.
            var (header, chevron) = GroupChevron(duplicates);
            Assert.AreSame(header.Foreground, chevron.Stroke);
            Assert.IsInstanceOfType<Style>(duplicates.TryFindResource("DefaultControlFocusVisualStyle"));
            Assert.IsInstanceOfType<Brush>(duplicates.TryFindResource("ExpanderContentBackground"));
            Assert.IsInstanceOfType<Brush>(duplicates.TryFindResource("ExpanderHeaderBorderPointerOverBrush"));

            ToggleGroupHeader(grid, duplicates);
            CheckGroupState(duplicates, expanded: true);
            CheckGroupState(singles, expanded: false);
            Assert.AreEqual(0, model.MarkedCount);

            var rows = VisualChildren<DataGridRow>(duplicates).Where(r => r.IsVisible).ToArray();
            Assert.HasCount(2, rows);
            var row = rows.Single(r => r.Item == model.Rows[1]);
            var nameCell = VisualChildren<DataGridCell>(row).Single(c => c.Column == grid.Columns[0]);
            Assert.IsTrue(VisualChildren<TextBlock>(nameCell).Any(t => t.Text == "copy.dat"));
            var box = VisualChildren<CheckBox>(nameCell).Single();
            Assert.AreEqual(strings["Mark"], box.ToolTip);
            var peer = new CheckBoxAutomationPeer(box);
            ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!).Toggle();
            window.UpdateLayout();

            var cells = VisualChildren<DataGridCellsPanel>(row).Single();
            var mark = Assert.IsInstanceOfType<SolidColorBrush>(cells.Background);
            Assert.AreEqual(SystemColors.AccentColor, mark.Color);
            Assert.IsTrue(model.Rows[1].Marked);

            ToggleGroupHeader(grid, duplicates);
            CheckGroupState(duplicates, expanded: false);
            ToggleGroupHeader(grid, duplicates);
            CheckGroupState(duplicates, expanded: true);
            Assert.IsTrue(VisualChildren<CheckBox>(duplicates).Single(c => c.DataContext == model.Rows[1]).IsChecked);
            Assert.AreEqual(1, model.MarkedCount);

            var name = VisualChildren<TextBlock>(duplicates).Single(text => text.Text == "copy.dat");
            name.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = Mouse.PreviewMouseDownEvent
            });
            Assert.AreEqual(0, model.MarkedCount);
            window.Close();
        }
    });

    private static void InvokeButton(Button button)
    {
        var peer = new ButtonAutomationPeer(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
        DrainLayout();
    }

    private static void ToggleGroupHeader(DataGrid grid, Expander group)
    {
        var toggle = (ToggleButton)group.Template.FindName("HeaderSite", group);
        var title = VisualChildren<TextBlock>(toggle).Single(text => text.Text == AutomationProperties.GetName(group));

        // Hit-test the gap immediately after the title, inside the header and within the visible viewport.
        var point = title.TranslatePoint(new Point(title.ActualWidth + 3, title.ActualHeight / 2), grid);
        var hit = grid.InputHitTest(point) as Visual;
        Assert.IsTrue(hit == toggle || (hit != null && toggle.IsAncestorOf(hit)), "The group header must receive pointer input.");

        var peer = new ToggleButtonAutomationPeer(toggle);
        ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!).Toggle();
        grid.UpdateLayout();
    }

    [TestMethod]
    public Task FileOriginsAreAvailableOnDemandEvenForSingles() => OriginDetailsChecks.WithFilesAsync((first, second) =>
        WpfTestHost.RunAsync((app, _) =>
        {
            var model = new ResultsViewModel();
            model.Replace([new FoundFile(first, new("search", 1)), new FoundFile(second, new("search", 1))]);
            var window = ShowResults(model, new ThemeService(app));
            var grid = ExpandResults(window);

            OriginDetailsChecks.Check(window, grid, model.Rows.Single(row => row.File.Path == first),
                model.Rows.Single(row => row.File.Path == second));
        }));

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task ASlowHardLinkCheckRunsOnlyForExpandedDetailsAndFollowsTheSelection(bool firstReadFails) =>
        OriginDetailsChecks.WithFilesAsync((first, second) => WpfTestHost.RunAsync((app, strings) =>
        {
            var listed = new FileStamp(new FileKey(1, Guid.NewGuid()), 3, DateTime.UnixEpoch, 1, null);
            using var release = new ManualResetEventSlim();
            var reads = 0;
            var facts = new DetailFacts(path =>
            {
                Assert.IsFalse(app.Dispatcher.CheckAccess(), "The metadata read must not block the UI.");
                Assert.AreEqual(first, path);
                var attempt = Interlocked.Increment(ref reads);
                Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(20)));
                if (firstReadFails && attempt == 1) throw new IOException("Temporarily unavailable.");
                return listed with { Links = 2 };
            });
            var file = new FoundFile(first, new("search", 1), facts) { Stamp = listed };
            var model = new ResultsViewModel();
            model.Replace([file, new FoundFile(second, file.Root)]);
            var window = ShowResults(model, new ThemeService(app));
            var grid = ExpandResults(window);
            var details = new SelectedFileDetailsChecks(window);
            var firstRow = model.Rows.Single(row => row.File == file);
            try
            {
                grid.SelectedItem = firstRow;
                Assert.IsFalse(details.Expander.IsExpanded);
                Assert.DoesNotContain(strings["HardLink"], firstRow.Details);
                var settled = Task.Delay(250);
                WpfTestHost.PumpUntil(() => settled.IsCompleted);
                Assert.AreEqual(0, Volatile.Read(ref reads));

                details.Expander.IsExpanded = true;
                WpfTestHost.PumpUntil(() => Volatile.Read(ref reads) == 1);
                var firstCheck = firstRow.LoadDetailsAsync(CancellationToken.None);
                grid.SelectedItem = model.Rows.Single(row => row.File.Path == second);
                WpfTestHost.PumpUntil(() => details.Editor.Text.Contains("HostUrl=second-mirror", StringComparison.Ordinal));
                release.Set();
                WpfTestHost.PumpUntil(() => firstCheck.IsCompleted);
                Assert.IsTrue(firstCheck.IsCompletedSuccessfully);
                Assert.AreEqual(!firstReadFails, file.IsHardLink);
                Assert.AreEqual(1, Volatile.Read(ref reads));
                Assert.AreEqual(second, details.Path.Text);
                Assert.DoesNotContain(strings["HardLink"], details.Editor.Text);

                grid.SelectedItem = firstRow;
                WpfTestHost.PumpUntil(() => details.Editor.Text.Contains(strings["HardLink"], StringComparison.Ordinal));
                details.Expander.IsExpanded = false;
                details.Expander.IsExpanded = true;
                WpfTestHost.PumpUntil(() => details.Editor.Text.Contains("HostUrl=mirror", StringComparison.Ordinal));
                Assert.AreEqual(firstReadFails ? 2 : 1, Volatile.Read(ref reads));
            }
            finally { release.Set(); }
        }));

    private sealed class DetailFacts(Func<string, FileStamp> readMetadata) : IFileFacts
    {
        public FileStamp ReadMetadata(string path) => readMetadata(path);
        public IEnumerable<ListedEntry> ListDirectory(string directory) => throw new NotSupportedException();
        public FileStamp Read(FileStream file) => throw new NotSupportedException();
        public IReadOnlyList<NamedStream> Streams(FileStream file) => throw new NotSupportedException();
    }

    [TestMethod]
    public Task DamagedSettingsRecoveryShowsTheLocationOfThePreservedFile() => WpfTestHost.RunAsync((app, strings) =>
    {
        var store = Store;
        store.Save(new Preferences());
        File.WriteAllText(Path.Combine(_settingsFolder, "settings.json.undo"), "{");
        var window = ShowResults(new ResultsViewModel(), new ThemeService(app), store.Load(), store: store);
        var notice = (TextBlock)window.FindName("SettingsRecoveryText");
        Assert.IsTrue(notice.IsVisible);
        Assert.IsNotNull(store.DamagedBackupPath);
        Assert.AreEqual(strings.Format("DamagedSettingsBackup", store.DamagedBackupPath), notice.Text);
        Assert.IsTrue(File.Exists(store.DamagedBackupPath));
    });

    [TestMethod]
    public Task SelectedFileDetailsSurviveFocusChangesAndFollowTheVisibleSelection() => WpfTestHost.RunAsync((app, strings) =>
    {
        strings.SetCulture("de");
        var date = new DateTime(2026, 2, 3, 17, 42, 0, DateTimeKind.Utc);
        var first = FileAt("archive.dat", 10);
        first.Stamp = new(new FileKey(1, Guid.Empty), 123, date, 0, 1);
        var model = new ResultsViewModel();
        model.Replace([first, FileAt("backup.dat", 1)]);
        var window = ShowResults(model, new ThemeService(app));
        var grid = ExpandResults(window);
        var details = new SelectedFileDetailsChecks(window);
        var row = model.Rows[0];
        details.CheckSelectionAndCopy(grid, row, model.Rows[1], first.Path, row.Details);
        Assert.AreEqual(0, model.MarkedCount);

        grid.SelectedItem = row;
        var modifiedColumn = grid.Columns.Single(c => Equals(c.Header, strings["Modified"]));
        grid.ScrollIntoView(row, modifiedColumn);
        window.UpdateLayout();
        var expectedTime = $"{date.ToString("d", strings.Culture)} 17:42:00 UTC";
        var modifiedCell = VisualChildren<DataGridCell>(grid).Single(cell => cell.Column == modifiedColumn && cell.DataContext == row);
        Assert.AreEqual(expectedTime, ((TextBlock)modifiedCell.Content).Text);
        Assert.Contains(expectedTime, details.Editor.Text);

        grid.SelectedItem = model.Rows[1];
        Assert.AreEqual("backup.dat", details.Path.Text);
        Assert.AreEqual("", model.Rows[1].ModifiedText);
        model.Filter("no matches", ResultKind.AllFiles, SignatureFilter.All);
        window.UpdateLayout();
        Assert.AreEqual("", details.Editor.Text);
        Assert.AreEqual("", details.Path.Text);
    });

    [TestMethod]
    public Task FileHashesAreFormattedOnlyWhenTheViewNeedsThem() => WpfTestHost.RunAsync((_, _) =>
    {
        var source = new DigestSearchChecks.CountingChecksums();
        var file = FileAt("match.bin", 1);
        file.Hashes = source;
        var model = new ResultsViewModel();
        model.SetHashFormat(HashFormat.Base64);
        model.Replace([file]);
        var row = model.Rows.Single();

        DigestSearchChecks.CheckDeferredFormatting(source, model.SetHashFormat, Matches, () => row.Sha256, () => row.Details);

        bool Matches(string query)
        {
            model.SearchText = query;
            WpfTestHost.PumpUntil(() => !model.IsFiltering);
            return model.VisibleCount == 1;
        }
    });

    [TestMethod]
    public Task RowDetailsFollowDisplayChangesAndCleanupResults() => WpfTestHost.RunAsync((_, strings) =>
    {
        var file = FileAt("keep.dat", 10);
        var copy = FileAt("copy.dat", 1);
        file.Hashes = new Dictionary<ChecksumAlgorithm, string> { [ChecksumAlgorithm.SHA256] = "FBFF" };
        file.Catalogs = CatalogBadgeChecks.MixedLookup();
        file.Diagnostic = "scan diagnostic";
        var certificate = new CertificateInfo("Publisher", "", "", "", "", "00FE", default, default, "");
        file.Embedded = new(SignatureStatus.Valid, RevocationMode.OfflineCache)
        {
            Signatures = [new(0, SignatureStatus.Valid, certificate, null, null, "SHA256", SignatureTimestamp.NotPresent)]
        };

        var model = new ResultsViewModel();
        model.Replace([file, copy]);
        var row = model.Rows[0];
        var initial = row.Details;
        Assert.Contains("SHA256  FBFF", initial);
        Assert.Contains("Publisher · 00FE", initial);
        Assert.Contains("first.cat", initial);
        Assert.Contains(strings["Streams_Identical"], initial);
        row.Marked = true;
        Assert.AreSame(initial, row.Details);

        model.SetHashFormat(HashFormat.Base64Url);
        Assert.Contains("SHA256  -_8", row.Details);
        Assert.Contains("Publisher · AP4", row.Details);

        strings.SetCulture("de");
        var germanDetails = row.Details;
        Assert.Contains($"{strings["Folder"]} · search (10)", germanDetails);
        model.Relocalize();
        Assert.AreEqual(germanDetails, row.Details);

        model.RemoveMoved([new(copy, true, null), new(file, false, "recycle error")]);
        var remaining = model.Rows.Single().Details;
        Assert.Contains(strings["Streams_Unmatched"], remaining);
        Assert.Contains("scan diagnostic", remaining);
        Assert.Contains("recycle error", remaining);
    });

    [TestMethod]
    public Task SinglesKeepTheirDetailsOnHashFormatChangesAndCountIndividuallyForManualRemoval() => WpfTestHost.RunAsync((_, _) =>
    {
        var first = new FoundFile("single-a", new("root", 10));
        var second = new FoundFile("single-b", first.Root);
        var model = new ResultsViewModel();
        model.Replace([first, second, FileAt("keeper", 10), FileAt("copy", 1)]);

        var row = model.Rows[0];
        var details = row.Details;
        model.SetHashFormat(HashFormat.Base64);
        Assert.AreSame(details, row.Details);

        row.Marked = true;
        model.Rows[3].Marked = true;
        model.Filter("single", ResultKind.Singles, SignatureFilter.All);
        var (filtered, all) = model.CreateCleanupPlans();
        Assert.IsEmpty(filtered.Items);
        Assert.HasCount(1, all.Items);
        Assert.HasCount(2, model.Manual());
        Assert.AreEqual(1, model.LastCopiesSelected());

        model.Rows[1].Marked = true;
        model.Rows[2].Marked = true;
        Assert.AreEqual(3, model.LastCopiesSelected());
    });

    [TestMethod]
    public Task BusyDarkGridKeepsItsSurfaceAndOnlyLocksMarkingAndFileActions() => WpfTestHost.RunAsync((app, strings) =>
    {
        var theme = new ThemeService(app);
        theme.Apply(AppTheme.Dark);
        var model = new ResultsViewModel();
        model.Replace([FileAt("keep.dat", 10)]);
        model.Rows[0].Marked = true;
        var window = ShowResults(model, theme);
        var grid = ExpandResults(window);
        var check = VisualChildren<CheckBox>(grid).Single();
        var recycle = (Button)window.FindName("RecycleButton");
        var clear = (Button)window.FindName("ClearMarksButton");
        var surface = VisualChildren<Border>(grid).First(border => border.TemplatedParent == grid);
        var normalColor = ((SolidColorBrush)surface.Background).Color;
        var line = window.FindResource("LineBrush");
        Assert.AreSame(line, ((Border)window.FindName("ResultsFrame")).BorderBrush);
        Assert.AreSame(line, ((Border)window.FindName("MenuFrame")).BorderBrush);
        Assert.IsTrue(recycle.IsEnabled && check.IsEnabled && clear.IsEnabled);

        var cancel = (Button)window.FindName("CancelButton");
        var options = (Button)window.FindName("OptionsButton");
        Assert.IsTrue(options.IsEnabled && options.Command.CanExecute(null));
        var header = new SelectedFileDetailsChecks(window).Path;
        var meter = (ProgressBar)window.FindName("Meter");
        Assert.AreEqual(Visibility.Collapsed, meter.Visibility);
        Assert.AreEqual(TaskbarItemProgressState.None, window.TaskbarItemInfo.ProgressState);
        var status = (TextBlock)window.FindName("Status");
        var strip = (DockPanel)status.Parent;
        double StatusOffset() => status.TranslatePoint(new Point(), strip).X;
        Assert.AreEqual(0d, meter.DesiredSize.Width);
        Assert.AreEqual(0d, StatusOffset());

        (Visibility Visibility, double Width) activeMeter = default;
        (bool GridEnabled, bool CanMark, bool CanRecycle, bool CanCancel, Color Background, string? Path) busy = default;
        (bool Enabled, bool CanExecute, double Opacity) busyOptions = default;
        (bool Enabled, bool CanExecute) busyClear = default;
        (TaskbarItemProgressState Start, TaskbarItemProgressState Counting, double Fraction) taskbar = default;
        var job = window.RunJobAsync(_ =>
        {
            grid.SelectedItem = model.Rows[0];
            window.UpdateLayout();
            activeMeter = (meter.Visibility, meter.DesiredSize.Width);
            busyOptions = (options.IsEnabled, options.Command.CanExecute(null), options.Opacity);
            busyClear = (clear.IsEnabled, clear.Command.CanExecute(null));
            clear.Command.Execute(null);
            busy = (grid.IsEnabled, check.IsEnabled, recycle.IsEnabled, cancel.IsEnabled, ((SolidColorBrush)surface.Background).Color, header.Text);
            var startingState = window.TaskbarItemInfo.ProgressState;
            meter.Maximum = 8;
            meter.Value = 3;
            meter.IsIndeterminate = false;
            taskbar = (startingState, window.TaskbarItemInfo.ProgressState, window.TaskbarItemInfo.ProgressValue);
            return Task.CompletedTask;
        });

        Assert.AreEqual(Visibility.Visible, activeMeter.Visibility);
        Assert.AreEqual((TaskbarItemProgressState.Indeterminate, TaskbarItemProgressState.Normal, 0.375), taskbar);
        Assert.AreEqual(TaskbarItemProgressState.None, window.TaskbarItemInfo.ProgressState);
        Assert.IsGreaterThan(0d, activeMeter.Width);
        window.UpdateLayout();
        Assert.AreEqual(0d, StatusOffset());
        Assert.AreEqual(Visibility.Collapsed, meter.Visibility);
        Assert.IsFalse(busyOptions.Enabled || busyOptions.CanExecute);
        Assert.IsLessThan(1.0, busyOptions.Opacity);
        Assert.IsTrue(busy.GridEnabled && busy.CanCancel);
        Assert.IsFalse(busy.CanMark || busy.CanRecycle);
        Assert.IsFalse(busyClear.Enabled || busyClear.CanExecute);
        Assert.AreEqual(normalColor, busy.Background);
        Assert.AreEqual("keep.dat", busy.Path);
        Assert.IsTrue(job.IsCompletedSuccessfully && recycle.IsEnabled && check.IsEnabled && clear.IsEnabled);
        Assert.IsTrue(options.IsEnabled && options.Command.CanExecute(null));
        Assert.AreEqual(1.0, options.Opacity);
        Assert.AreEqual(1, model.MarkedCount);

        var visibleWhileCancelling = false;
        var cancelledJob = window.RunJobAsync(token =>
        {
            window.CancelCommand.Execute(null);
            visibleWhileCancelling = token.IsCancellationRequested && meter.Visibility == Visibility.Visible;
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        });

        Assert.IsTrue(visibleWhileCancelling);
        Assert.IsTrue(cancelledJob.IsCompletedSuccessfully);
        Assert.AreEqual(Visibility.Collapsed, meter.Visibility);
        Assert.AreEqual(TaskbarItemProgressState.None, window.TaskbarItemInfo.ProgressState);
    });

    private MainWindow ShowResults(ResultsViewModel model, IThemeService theme, Preferences? preferences = null,
        IFileShellService? shell = null, IRecycleBin? recycleBin = null, Func<string[], Task>? openInFileScope = null,
        IDuplicateScanner? scanner = null, SettingsStore? store = null)
    {
        var window = new MainWindow(model, scanner ?? new DuplicateScanner(), new CleanupService(recycleBin ?? new RecordingRecycleBin()),
            preferences ?? new Preferences(), store ?? Store, theme, shell ?? new FileShellService(), _settingsFolder, openInFileScope);
        window.Show();
        return window;
    }

    private static DataGrid ExpandResults(MainWindow window)
    {
        var grid = (DataGrid)window.FindName("Files");
        window.UpdateLayout();
        foreach (var group in VisualChildren<Expander>(grid).ToArray()) group.IsExpanded = true;
        window.UpdateLayout();
        return grid;
    }

    [TestMethod]
    public Task SizeOptionsValidateAndRestoreIndependentUnits() => WpfTestHost.RunAsync((app, strings) =>
    {
        strings.SetCulture("de");
        var legacy = JsonSerializer.Deserialize<Preferences>("{}")!;
        var dialog = new OptionsWindow(legacy);
        var minimum = (TextBox)dialog.FindName("MinimumSize");
        var maximum = (TextBox)dialog.FindName("MaximumSize");
        var footer = new OptionsFooterChecks(dialog);
        Assert.AreEqual(Visibility.Collapsed, footer.Error.Visibility);
        Assert.AreEqual("", minimum.Text);
        Assert.AreEqual("", maximum.Text);
        Assert.AreEqual(default, legacy.Search.SizeRange);

        string? invalidNumber = null;
        string? reversedRange = null;
        Preferences? afterInvalidRange = null;
        dialog.ContentRendered += (_, _) =>
        {
            try
            {
                ((ComboBox)dialog.FindName("MinimumUnit")).SelectedValue = FileSizeUnit.Kilobytes;
                ((ComboBox)dialog.FindName("MaximumUnit")).SelectedValue = FileSizeUnit.Megabytes;
                minimum.Text = "200";
                maximum.Text = "x";
                footer.SaveAndWait();
                invalidNumber = footer.Error.Text;

                maximum.Text = "0,1";
                footer.SaveAndWait();
                reversedRange = footer.Error.Text;
                afterInvalidRange = dialog.Result;

                maximum.Text = "1,5";
                footer.SaveAndWait();
            }
            finally { if (dialog.IsVisible) dialog.Close(); }
        };

        Assert.IsTrue(dialog.ShowDialog());
        Assert.AreEqual(strings["BadSize"], invalidNumber);
        Assert.AreEqual(strings["ReversedSizes"], reversedRange);
        Assert.AreSame(legacy, afterInvalidRange);

        var saved = JsonSerializer.Deserialize<Preferences>(JsonSerializer.Serialize(dialog.Result))!;
        Assert.AreEqual(new FileSizeRange(200_000, 1_500_000), saved.Search.SizeRange);
        var reopened = new OptionsWindow(saved);
        Assert.AreEqual("200", ((TextBox)reopened.FindName("MinimumSize")).Text);
        Assert.AreEqual("1,5", ((TextBox)reopened.FindName("MaximumSize")).Text);
        Assert.AreEqual(FileSizeUnit.Kilobytes, ((ComboBox)reopened.FindName("MinimumUnit")).SelectedValue);
        Assert.AreEqual(FileSizeUnit.Megabytes, ((ComboBox)reopened.FindName("MaximumUnit")).SelectedValue);
        reopened.Close();
    });

    [TestMethod]
    public Task OptionsKeepTheDraftAfterAWriteErrorForRetryOrCancel() => WpfTestHost.RunAsync((app, strings) =>
    {
        var initial = new Preferences { Language = "en", Theme = AppTheme.Light };
        Store.Save(initial);
        var theme = new ThemeService(app);
        var window = ShowResults(new ResultsViewModel(), theme, initial);

        CheckWriteFailure(retry: false);
        CheckWriteFailure(retry: true);

        void CheckWriteFailure(bool retry)
        {
            InOptions(window, dialog =>
            {
                var header = OptionsHeaderChecks.From(dialog);
                var footer = new OptionsFooterChecks(dialog);

                // An open reader on Windows allows reading the settings but blocks replacement.
                using (File.OpenRead(Path.Combine(_settingsFolder, "settings.json")))
                {
                    header.ThemeSelector.SelectedValue = AppTheme.Dark;
                    footer.SaveAndWait();

                    Assert.IsTrue(dialog.IsVisible && footer.Error.IsVisible);
                    Assert.AreEqual(AppTheme.Dark, theme.CurrentTheme);
                    Assert.AreEqual(AppTheme.Light, Store.Load().Theme);
                    Assert.AreEqual(AppTheme.Light, dialog.Result.Theme);
                    Assert.IsEmpty(Directory.EnumerateFiles(_settingsFolder, "*.tmp"));

                    if (retry) dialog.Width = dialog.MinWidth;
                    foreach (var language in strings.Languages)
                    {
                        header.LanguageSelector.SelectedValue = language.CultureName;
                        dialog.UpdateLayout();
                        StringAssert.StartsWith(footer.Error.Text, strings["SettingsSaveError"]);
                        footer.CheckLayout(strings);
                    }

                    if (!retry) footer.Cancel.Command.Execute(null);
                }

                if (retry) footer.SaveAndWait();
            });

            var expected = retry ? AppTheme.Dark : AppTheme.Light;
            Assert.AreEqual(expected, Store.Load().Theme);
            Assert.AreEqual(expected, theme.CurrentTheme);
        }
    });

    [TestMethod]
    public Task HashFilterFindsCanonicalHexAndTheDisplayedEncoding() => WpfTestHost.RunAsync((_, _) =>
    {
        var file = FileAt("match.bin", 1);
        file.Hashes = new Dictionary<ChecksumAlgorithm, string> { [ChecksumAlgorithm.SHA256] = DigestSearchChecks.Hex };
        var model = new ResultsViewModel();
        model.Replace([file, FileAt("unhashed.bin", 0)]);
        var row = model.Rows[0];

        DigestSearchChecks.CheckFileHash(model.SetHashFormat, query =>
        {
            model.Filter(query, ResultKind.AllFiles, SignatureFilter.All);
            Assert.IsFalse(model.View.Contains(model.Rows[1]));
            return model.View.Contains(row);
        });

        model.Filter("-pBQUDe", ResultKind.AllFiles, SignatureFilter.All);
        Assert.IsTrue(model.View.Contains(row));
        model.SetHashFormat(HashFormat.HexUpper);
        Assert.IsFalse(model.View.Contains(row), "Changing the format refreshes an active filter.");
    });

    [TestMethod]
    public Task AppearanceUpdatesExistingResultsAndSaveKeepsTheChosenDisplay() => WpfTestHost.RunAsync((app, strings) =>
    {
        var theme = new ThemeService(app);
        var file = FileAt("keep.dat", 1);
        file.Hashes = new Dictionary<ChecksumAlgorithm, string> { [ChecksumAlgorithm.SHA256] = "FBFF" };
        var model = new ResultsViewModel();
        model.Replace([file]);
        var window = ShowResults(model, theme);
        var row = model.Rows.Single();
        row.Marked = true;
        var path = ((DataGrid)window.FindName("Files")).Columns.Last();
        Assert.IsTrue(path.Width.IsAuto);

        void ChooseAppearance(OptionsWindow dialog)
        {
            var header = OptionsHeaderChecks.From(dialog);
            header.LanguageSelector.SelectedValue = "de";
            header.ThemeSelector.SelectedValue = AppTheme.Dark;
            header.HashFormatSelector.SelectedValue = HashFormat.Base64Url;
            dialog.ColumnEditor.PathAutoWidthCheckBox.IsChecked = false;

            Assert.AreEqual(strings["OptionsTitle"], dialog.Title);
            Assert.AreEqual(AppTheme.Dark, theme.CurrentTheme);
            Assert.AreEqual("-_8", row.Sha256);
            StringAssert.Contains(row.Details, "-_8");
            Assert.AreEqual(320, path.Width.Value, 0.01);
            Assert.AreEqual(600.0, path.MaxWidth);

            path.Width = new DataGridLength(435);
            header.LanguageSelector.SelectedValue = "en";
            header.LanguageSelector.SelectedValue = "de";
            Assert.AreEqual(435, path.Width.Value, 0.01, "A language preview preserves a manually resized path column.");
        }

        InOptions(window, dialog =>
        {
            OptionsHeaderChecks.CheckLayout(dialog, (TabItem)dialog.FindName("SearchTab"));

            ((ComboBox)dialog.FindName("MinimumUnit")).SelectedValue = FileSizeUnit.Kilobytes;
            var minimum = (TextBox)dialog.FindName("MinimumSize");
            minimum.Text = "1.5";
            ChooseAppearance(dialog);
            Assert.AreEqual("1,5", minimum.Text);
        });
        Assert.AreEqual("en", strings.Culture.Name);
        Assert.AreEqual(AppTheme.Light, theme.CurrentTheme);
        Assert.AreEqual("FBFF", row.Sha256);
        Assert.IsTrue(path.Width.IsAuto);
        Assert.IsTrue(double.IsPositiveInfinity(path.MaxWidth));

        InOptions(window, dialog =>
        {
            ChooseAppearance(dialog);
            new OptionsFooterChecks(dialog).Save.Command.Execute(null);
        });
        var saved = Store.Load();
        Assert.AreEqual(("de", AppTheme.Dark, HashFormat.Base64Url, false),
            (saved.Language, saved.Theme, saved.HashFormat, saved.PathAutoWidth));
        Assert.IsNull(saved.SizeRange.MinimumBytes);
        Assert.AreSame(row, model.Rows.Single());
        Assert.IsTrue(row.Marked);
        Assert.AreEqual("FBFF", file.Hashes[ChecksumAlgorithm.SHA256]);
        model.Filter("-_8", ResultKind.AllFiles, SignatureFilter.All);
        Assert.HasCount(1, model.View.Cast<ResultRow>().ToArray());
    });

    [TestMethod]
    public Task MainAndOptionsRestoreIndependentNormalSizesAndMaximizedState() => WpfTestHost.RunAsync((app, _) =>
    {
        var theme = new ThemeService(app);
        var window = ShowResults(new ResultsViewModel(), theme);
        var area = SystemParameters.WorkArea;
        var mainWidth = Math.Min(area.Width, 840);
        var optionsWidth = Math.Min(area.Width, 680);
        var mainHeight = Math.Min(area.Height, 630);
        var optionsHeight = Math.Min(area.Height, 650);
        window.Width = mainWidth;
        window.Height = mainHeight;

        InOptions(window, dialog =>
        {
            dialog.Width = optionsWidth;
            dialog.Height = optionsHeight;
            DrainLayout();
            dialog.WindowState = WindowState.Maximized;
            DrainLayout();
        });
        window.WindowState = WindowState.Maximized;
        DrainLayout();
        window.WindowState = WindowState.Minimized;
        DrainLayout();
        window.Close();
        WpfTestHost.PumpUntil(() => !window.IsVisible);

        var saved = Store.Load();
        Assert.IsNotNull(saved.MainWindow);
        Assert.IsNotNull(saved.OptionsWindow);
        Assert.IsTrue(saved.MainWindow.Maximized && saved.OptionsWindow.Maximized);
        var reopened = ShowResults(new ResultsViewModel(), theme, saved);
        Assert.AreEqual(WindowState.Maximized, reopened.WindowState);
        reopened.WindowState = WindowState.Normal;
        DrainLayout();
        Assert.AreEqual(mainWidth, reopened.Width, 2);
        Assert.AreEqual(mainHeight, reopened.Height, 2);

        InOptions(reopened, dialog =>
        {
            Assert.AreEqual(WindowState.Maximized, dialog.WindowState);
            dialog.WindowState = WindowState.Normal;
            DrainLayout();
            Assert.AreEqual(optionsWidth, dialog.Width, 2);
            Assert.AreEqual(optionsHeight, dialog.Height, 2);
        });
    });

    [TestMethod]
    public Task DesignerResolvesProductTextsAndSharedStylesWithoutApplicationStartup() => WpfTestHost.RunAsync((_, strings) =>
    {
        strings.SetCulture("de");
        var label = new TextBlock();
        DesignerProperties.SetIsInDesignMode(label, true);
        var target = new DesignTarget(label);
        var resources = new ResourceDictionary
        {
            Source = new Uri("/DuplicateFinder.App;component/Properties/DesignTimeResources.xaml", UriKind.Relative)
        };
        Assert.IsInstanceOfType<Style>(resources["AppWindowStyle"]);
        Assert.IsInstanceOfType<Style>(resources["DefaultDataGridRowStyle"]);
        Assert.IsInstanceOfType<SolidColorBrush>(resources["LineBrush"]);

        strings.UseApplicationResources(typeof(LocalizationService).Assembly);
        try
        {
            Assert.AreEqual("Ordner durchsuchen", new App.Localization.LocExtension("Scan").ProvideValue(target));
            Assert.AreEqual(strings["Signature_NotChecked"], new App.Localization.LocExtension("Signature_NotChecked").ProvideValue(target));
        }
        finally { strings.UseApplicationResources(typeof(MainWindow).Assembly); }
    });

    private sealed class DesignTarget(TextBlock element) : IServiceProvider, IProvideValueTarget
    {
        public object TargetObject => element;
        public object TargetProperty => TextBlock.TextProperty;
        public object? GetService(Type serviceType) => serviceType == typeof(IProvideValueTarget) ? this : null;
    }

    private static void DrainLayout() => WpfTestHost.DrainLayout();

    private static void InOptions(MainWindow owner, Action<OptionsWindow> inspect)
    {
        Assert.IsTrue(owner.OptionsCommand.CanExecute(null));
        Exception? error = null;
        var handled = false;
        var operation = owner.Dispatcher.InvokeAsync(() =>
        {
            var dialog = Application.Current.Windows.OfType<OptionsWindow>().Single(w => w.Owner == owner);
            handled = true;
            try { inspect(dialog); }
            catch (Exception ex) { error = ex; }
            finally { if (dialog.IsVisible) dialog.Close(); }
        }, DispatcherPriority.ApplicationIdle);

        owner.OptionsCommand.Execute(null);
        WpfTestHost.PumpUntil(() => owner.OptionsCommand.CanExecute(null));
        if (!handled) operation.Abort();
        Assert.IsTrue(handled, "The options command must open an owned modal window.");
        if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
    }
}
