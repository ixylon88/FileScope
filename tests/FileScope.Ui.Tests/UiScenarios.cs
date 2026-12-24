using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;
using System.Windows.Shell;
using FileScope.App.Behaviors;
using FileScope.App.Presentation;
using System.Windows.Threading;
using FileScope.App;
using FileScope.App.Services;
using FileScope.App.ViewModels;
using FileScope.Core.Abstractions;
using FileScope.Core.Models;
using FileScope.Core.Files;
using FileScope.Core.Export;

using static FileScope.Ui.Tests.FileMenuChecks;
using static FileScope.Ui.Tests.VisualTreeQueries;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    private static void CheckCancelledBatchCanBeRetried(LocalizationService strings)
    {
        var first = Path.Combine(Path.GetTempPath(), "FileScope-a.bin");
        var second = Path.Combine(Path.GetTempPath(), "FileScope-b.bin");

        var cancelled = new BlockingAnalysis();
        using var cancelVm = CreateMainViewModel(cancelled, new EmptyPicker(), strings, CreateOptions(strings));
        cancelVm.DropFilesCommand.Execute(new[] { first, second });
        PumpUntil(() => cancelled.Started.Task.IsCompleted);
        cancelVm.CancelCommand.Execute(null);
        cancelled.Release.TrySetResult();
        PumpUntil(() => !cancelVm.IsBusy);
        Assert.IsTrue(cancelVm.Rows.Count == 2, "cancel keeps rows");
        Assert.IsTrue(cancelVm.Rows.Any(r => r.State == RowStatus.Cancelled), "unprocessed rows are marked cancelled");
        Assert.IsTrue(cancelVm.ReanalyseCommand.CanExecute(null), "cancelled batch can be retried");
    }

    private static void CheckCancellationDiscardsLateProgress(LocalizationService strings)
    {
        var first = Path.Combine(Path.GetTempPath(), "FileScope-a.bin");
        var second = Path.Combine(Path.GetTempPath(), "FileScope-b.bin");

        var blocked = new BlockingAnalysis();
        using var busyVm = CreateMainViewModel(blocked, new EmptyPicker(), strings, CreateOptions(strings));
        busyVm.InspectCatalogs = true;
        busyVm.OnlineRevocation = false;
        busyVm.DropFilesCommand.Execute(new[] { first });
        PumpUntil(() => blocked.Started.Task.IsCompleted);
        Assert.IsTrue(busyVm.IsBusy && !busyVm.DropFilesCommand.CanExecute(new[] { second }),
            "concurrent drop is disabled during a batch");
        Assert.IsTrue(!busyVm.ClearCommand.CanExecute(null), "clear is disabled during analysis");
        busyVm.SetSelectedRows(busyVm.Rows);
        Assert.IsFalse(busyVm.OpenFileCommand.CanExecute(null) || busyVm.OpenWithCommand.CanExecute(null)
            || busyVm.CopyFilePathCommand.CanExecute(null) || busyVm.CopyFolderPathCommand.CanExecute(null));
        busyVm.ClearCommand.Execute(null);
        Assert.IsTrue(busyVm.IsBusy && busyVm.Rows.Count == 1 && !blocked.Token.IsCancellationRequested,
            "disabled clear neither removes rows nor cancels analysis");
        blocked.Progress!.Report(new(AnalysisStage.CheckingCatalogs, 1, 1));
        PumpUntil(() => busyVm.ShowWaitIndicator);
        Assert.Contains(strings["CheckingCatalogs"], busyVm.StatusText);
        busyVm.CancelCommand.Execute(null);
        Assert.IsTrue(blocked.Token.IsCancellationRequested, "cancel requests cancellation");
        Assert.IsTrue(busyVm.IsBusy && busyVm.ShowWaitIndicator && !busyVm.ClearCommand.CanExecute(null),
            "clear stays disabled while cancellation waits for a non-interruptible strategy");
        blocked.Release.TrySetResult();
        PumpUntil(() => !busyVm.IsBusy);
        Assert.IsTrue(!busyVm.ShowWaitIndicator && busyVm.Rows.Count == 1 && busyVm.Rows[0].State == RowStatus.Cancelled
            && busyVm.ClearCommand.CanExecute(null), "cancelled analysis keeps rows and enables clear");
        busyVm.ClearCommand.Execute(null);
        Assert.IsTrue(busyVm.Rows.Count == 0 && busyVm.ShowEmptyState, "clear empties the grid after cancellation finishes");
        blocked.Progress.Report(new AnalysisProgress(AnalysisStage.CheckingSignature, 1, 1));
        DrainDispatcher();
        Assert.IsTrue(busyVm.Rows.Count == 0 && busyVm.Progress == 0 && busyVm.CurrentFile.Length == 0 && !busyVm.ShowWaitIndicator,
            "late progress cannot restore cleared state");
    }

    private static void CheckMainWindowAnalysisAndFilters(LocalizationService strings)
    {
        var service = new ImmediateAnalysis();
        using var vm = CreateMainViewModel(service, new EmptyPicker(), strings, CreateOptions(strings));
        var window = new MainWindow(vm);
        // Initialize and lay out real XAML, without opening a visible window.
        window.Measure(new Size(1440, 900));
        window.Arrange(new Rect(0, 0, 1440, 900));
        DrainDispatcher();
        Assert.IsTrue(vm.Rows.Count == 0 && vm.ShowEmptyState, "initial empty state");
        foreach (var language in vm.Options.Languages)
        {
            vm.Options.SelectedLanguage = language;
            DrainDispatcher();
            Assert.IsTrue(window.Title == strings["WindowTitle"] && !window.Title.StartsWith('['),
                $"XAML resource binding / {language.CultureName}");
            Assert.IsTrue(vm.Options.HashFormats.All(option => !option.Label.StartsWith('[')),
                $"hash format labels / {language.CultureName}");
        }
        vm.Options.SelectedLanguage = vm.Options.Languages.Single(l => l.CultureName == "en");
        var first = Path.Combine(Path.GetTempPath(), "FileScope-a.bin");
        var second = Path.Combine(Path.GetTempPath(), "FileScope-b.bin");
        vm.DropFilesCommand.Execute(new[] { first, first, second });
        PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 2);
        Assert.IsTrue(vm.Rows.All(r => r.State == RowStatus.Completed), "drop command processes all unique paths");
        Assert.IsTrue(vm.Rows.All(r => r.SHA256 == HashValue(ChecksumAlgorithm.SHA256)), "results reach the grid model");
        Assert.IsTrue(vm.Rows.All(r => r.MD5.Length == 0), "unselected hashes remain empty");
        CheckPresentation(window, vm, service);
        FilterByText(vm, HashValue(ChecksumAlgorithm.SHA256).ToLowerInvariant());
        Assert.IsTrue(vm.RowsView.Count == 2, "case-insensitive checksum search");
        FilterByText(vm, "does-not-exist");
        Assert.IsTrue(vm.RowsView.Count == 0 && vm.ShowNoMatches, "no-match filter state");
        vm.ResetFiltersCommand.Execute(null);
        vm.SignatureFilterOption = vm.SignatureFilters.Single(x => x.Value == SignatureFilter.Valid);
        Assert.IsTrue(vm.RowsView.Count == 0, "signature filter excludes unsigned files");
        vm.SignatureFilterOption = vm.SignatureFilters.Single(option =>
            option.Value.Group is { IsCatalog: false, Status: SignatureStatus.NoEmbeddedSignature });
        Assert.IsTrue(vm.RowsView.Count == 2, "signature filter matches unsigned files");
        vm.ResetFiltersCommand.Execute(null);
        vm.StateFilter = vm.StateFilters.Single(x => x.Value == RowStatus.Completed);
        Assert.IsTrue(vm.RowsView.Count == 2, "analysis-state filter");
        vm.Options.SelectedLanguage = vm.Options.Languages.Single(x => x.CultureName == "de");
        Assert.IsTrue(vm.Rows[0].StateText == "Fertig", "existing row status changes language");
        Assert.IsTrue(vm.Rows[0].SignatureText == "3 | " + strings["Signature_NoEmbeddedSignature"], "existing signature changes language and retains its code");
        vm.Options.SelectedLanguage = vm.Options.Languages.Single(x => x.CultureName == "zh-Hans");
        Assert.IsTrue(vm.Rows[0].StateText == "已完成", "Chinese satellite resource is loaded");
        vm.ChecksumOptions.Single(x => x.Algorithm == ChecksumAlgorithm.SHA512).IsSelected = true;
        vm.ReanalyseCommand.Execute(null);
        PumpUntil(() => !vm.IsBusy && vm.Rows.All(r => r.SHA512 == HashValue(ChecksumAlgorithm.SHA512)));
        Assert.IsTrue(service.LastOptions!.Algorithms.Contains(ChecksumAlgorithm.SHA512), "reanalysis uses new options");
        vm.ClearCommand.Execute(null);
        Assert.IsTrue(vm.Rows.Count == 0 && vm.RowsView.Count == 0 && vm.SearchText.Length == 0,
            "clear removes results and resets filters");
    }

    private static void CheckCollapsibleMenu(LocalizationService strings)
    {
        strings.SetCulture("en");
        var source = Path.Combine(Path.GetTempPath(), "menu-open.bin");
        var analysis = new ImmediateAnalysis();
        using var vm = CreateMainViewModel(analysis, new TestPicker { Files = [source] }, strings, CreateOptions(strings));
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };

        try
        {
            window.Show();
            DrainDispatcher();
            var menu = (Expander)window.FindName("MenuExpander");
            var input = (TextBox)window.FindName("IntakeFilterBox");
            var files = (StackPanel)window.FindName("FileCommandsPanel");
            var options = (Button)window.FindName("OptionsButton");
            var grid = (DataGrid)window.FindName("ResultsGrid");
            var peer = new ExpanderAutomationPeer(menu);
            var expandCollapse = (IExpandCollapseProvider)peer.GetPattern(PatternInterface.ExpandCollapse);
            Assert.IsTrue(menu.IsExpanded && input.IsVisible && options.IsVisible,
                "the menu starts expanded and the separate options button remains visible");

            vm.IntakePattern = @"\.bin$";
            var expandedGridHeight = grid.ActualHeight;
            expandCollapse.Collapse();
            PumpUntil(() => !input.IsVisible && grid.ActualHeight > expandedGridHeight + 20);
            Assert.IsTrue(!menu.IsExpanded && options.IsVisible && grid.IsVisible,
                "collapsing the real expander frees table space without hiding options or results");

            var openShortcut = window.InputBindings.OfType<KeyBinding>().Single(binding =>
                binding.Key == Key.O && binding.Modifiers == ModifierKeys.Control);
            Assert.IsTrue(openShortcut.Command.CanExecute(openShortcut.CommandParameter),
                "the window's Ctrl+O binding stays enabled while the menu is collapsed");
            openShortcut.Command.Execute(openShortcut.CommandParameter);
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(!vm.HasError && vm.Rows.Count == 1 && analysis.Calls == 1 && !menu.IsExpanded,
                "opening files through the window shortcut works without expanding the menu");

            var dropped = Path.Combine(Path.GetTempPath(), "menu-drop.bin");
            FileDropBehavior.GetCommand(window)!.Execute(new[] { dropped });
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(!vm.HasError && vm.Rows.Count == 2 && analysis.Calls == 2 && !menu.IsExpanded,
                "the window's drop command remains connected while the menu is collapsed");

            expandCollapse.Expand();
            PumpUntil(() => input.IsVisible);
            Assert.IsTrue(input.Text == @"\.bin$" && vm.Rows.Count == 2,
                "expanding again preserves the intake filter and analysed rows");

            // TextBox measurement must not make this unbounded horizontal stack
            // grow by thousands of pixels when a long pattern is entered.
            vm.IntakePattern = new string('a', 2048);
            foreach (var culture in new[] { "de", "en", "zh-Hans" })
            {
                strings.SetCulture(culture);
                DrainDispatcher();
                Assert.IsTrue(files.ActualWidth > 0 && files.ActualWidth < window.ActualWidth
                    && input.ActualWidth <= files.ActualWidth,
                    "long regex text stays within a bounded file group / " + culture);
                Assert.IsTrue(((TextBlock)menu.Header).Text == strings["MenuTitle"] && peer.GetName() == strings["MenuTitle"],
                    "the menu caption and accessible name follow the current language / " + culture);
            }
        }
        finally
        {
            window.Close();
            strings.SetCulture("en");
        }
    }

    private static void CheckShortcutsDialog(Application app, LocalizationService strings)
    {
        strings.SetCulture("en");
        var themes = new ThemeService(app);
        var store = new MemoryPreferences();
        using var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings,
            new OptionsViewModel(strings, store, themes));
        var main = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
        var defaults = ShortcutsWindow.Create();
        var shortcuts = ShortcutsWindow.Create(height: 560);
        Assert.AreEqual(defaults.Width, shortcuts.Width);
        Assert.AreEqual(Math.Min(560, SystemParameters.WorkArea.Height), shortcuts.Height);
        defaults.Close();

        shortcuts.ShowActivated = false;
        var errors = new StringWriter();
        using var listener = new TextWriterTraceListener(errors);
        var bindingSource = PresentationTraceSources.DataBindingSource;
        var previousLevel = bindingSource.Switch.Level;
        bindingSource.Switch.Level = SourceLevels.Error;
        bindingSource.Listeners.Add(listener);
        try
        {
            main.Show();
            shortcuts.Owner = main;
            DrainDispatcher();
            var button = (Button)main.FindName("ShortcutsButton");
            var keys = main.InputBindings.OfType<KeyBinding>().ToArray();
            var help = keys.Single(binding => binding.Key == Key.F1);
            Assert.IsTrue(help.Modifiers == ModifierKeys.None && ReferenceEquals(help.Command, ApplicationCommands.Help)
                && ReferenceEquals(button.Command, help.Command) && button.IsEnabled,
                "the shortcuts button and F1 use the same enabled help command");
            Assert.IsTrue(keys.Any(binding => binding.Key == Key.O && binding.Modifiers == ModifierKeys.Control && ReferenceEquals(binding.Command, vm.BrowseCommand))
                && keys.Any(binding => binding.Key == Key.L && binding.Modifiers == ModifierKeys.Control && ReferenceEquals(binding.Command, vm.ClearCommand))
                && keys.Any(binding => binding.Key == Key.Escape && ReferenceEquals(binding.Command, vm.CancelCommand)),
                "the cheat sheet's file, clear and cancel actions match the actual application key bindings");

            var opened = false;
            void CloseNextModal()
            {
                app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    var dialog = app.Windows.OfType<ShortcutsDialog>().SingleOrDefault(window => window.IsVisible);
                    if (dialog == null) return;
                    opened = ReferenceEquals(dialog.Owner, main) && ComponentDispatcher.IsThreadModal && !dialog.ShowInTaskbar;
                    ((Button)dialog.FindName("CloseShortcutsButton")).Command.Execute(null);
                }));
            }
            CloseNextModal();
            var peer = new ButtonAutomationPeer(button);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            PumpUntil(() => opened && !app.Windows.OfType<ShortcutsDialog>().Any(window => window.IsVisible));
            Assert.IsTrue(opened, "invoking the real shortcuts button opens an owned modal dialog and Close returns");
            ShortcutDialogChecks.CheckF1(main);

            var saves = store.SaveCount;
            shortcuts.Show();
            DrainDispatcher();
            var close = (Button)shortcuts.FindName("CloseShortcutsButton");
            Assert.IsTrue(!shortcuts.ShowInTaskbar && shortcuts.ResizeMode == ResizeMode.CanResizeWithGrip);
            foreach (var language in strings.Languages)
            {
                strings.SetCulture(language.CultureName);
                DrainDispatcher();
                MenuButtonChecks.Check(main, strings);
                ShortcutDialogChecks.Check(shortcuts, strings, ["Open", "Clear"], "ContextMenu");
                Assert.AreEqual(strings["ShortcutsTitle"], System.Windows.Automation.AutomationProperties.GetName(button));
            }
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                themes.Apply(theme);
                DrainDispatcher();
                var expected = theme == AppTheme.Dark ? Color.FromRgb(0xB1, 0xB1, 0xBA) : Color.FromRgb(0x59, 0x65, 0x79);
                Assert.IsTrue(((SolidColorBrush)((TextBlock)shortcuts.FindName("ShortcutsHintText")).Foreground).Color == expected,
                    "the existing shortcut window follows the current palette / " + theme);
            }
            shortcuts.Width = shortcuts.MinWidth;
            shortcuts.Height = shortcuts.MinHeight;
            DrainDispatcher();
            shortcuts.UpdateLayout();
            var scroll = (ScrollViewer)shortcuts.FindName("ShortcutsScrollViewer");
            Assert.IsTrue(scroll.ScrollableHeight > 0 && scroll.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled && close.IsVisible,
                "a small shortcut window scrolls its list while keeping Close outside the scrolling area");
            Assert.IsTrue(store.SaveCount == saves, "viewing and translating the cheat sheet does not write preferences");
            Assert.IsTrue(errors.ToString().Length == 0, "shortcuts, themes and translations produce no WPF binding errors: " + errors);
            close.Command.Execute(null);
            Assert.IsTrue(!shortcuts.IsVisible, "the shortcut Close button also closes a modeless test window");
        }
        finally
        {
            shortcuts.Close();
            main.Close();
            themes.Apply(AppTheme.Light);
            strings.SetCulture("en");
            bindingSource.Listeners.Remove(listener);
            bindingSource.Switch.Level = previousLevel;
        }
    }

    private static void CheckPathPresentation(LocalizationService strings)
    {
        strings.SetCulture("en");
        var store = new MemoryPreferences();
        var options = new OptionsViewModel(strings, store, new RecordingThemeService());
        using var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, options);
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
        var settings = new OptionsWindow(options) { ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            // WPF requires the owner to have been shown before assigning Owner.
            settings.Owner = window;
            settings.Show();
            var root = Path.Combine(Path.GetTempPath(), "FileScope-path-ui");
            var firstPath = Path.Combine(root, new string('a', 100), new string('b', 100), "first.exe");
            vm.DropFilesCommand.Execute(new[] { firstPath, Path.Combine(root, "second.exe") });
            PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 2);
            var grid = (DataGrid)window.FindName("ResultsGrid");
            var pathColumn = grid.Columns.Single(column => ColumnLayoutBehavior.GetId(column) == "Path");
            var nameColumn = grid.Columns.Single(column => ColumnLayoutBehavior.GetId(column) == "Name");
            var checkBox = settings.ColumnEditor.PathAutoWidthCheckBox;
            var details = new SelectedFileDetailsChecks(window);
            DrainDispatcher();
            Assert.IsTrue(pathColumn == grid.Columns[^1] && pathColumn.DisplayIndex == grid.Columns.Count - 1
                && checkBox.IsChecked == true && pathColumn.Width.IsAuto && double.IsPositiveInfinity(pathColumn.MaxWidth),
                "path is the final default column with automatic content width enabled");
            details.CheckSelectionAndCopy(grid, vm.Rows[0], vm.Rows[1], firstPath, vm.Rows[0].Details);
            Assert.IsTrue(details.Label.Text.EndsWith(':') && vm.SingleSelectedRow is null
                && !vm.ShowFilePropertiesCommand.CanExecute(null) && !vm.ShowInExplorerCommand.CanExecute(null),
                "clearing selection also disables the single-file shell actions");

            grid.SelectedItem = vm.Rows[0];
            var relocated = Path.Combine(root, "unsigned", "first.exe");
            vm.Rows[0].Relocate(relocated);
            DrainDispatcher();
            Assert.IsTrue(details.Path.Text == relocated && details.Editor.Text.Contains(relocated), "relocation immediately updates the selected file's header and details");
            nameColumn.Width = new DataGridLength(300);
            checkBox.IsChecked = false;
            DrainDispatcher();
            Assert.IsTrue(!options.PathAutoWidth && store.Saved.PathAutoWidth && pathColumn.Width.IsAbsolute
                && pathColumn.Width.Value == 320 && pathColumn.MaxWidth == 600 && nameColumn.Width.Value == 300,
                "the real checkbox previews bounded path sizing without resetting another column's manual width");
            pathColumn.Width = new DataGridLength(400);
            foreach (var culture in new[] { "de", "en", "zh-Hans" })
            {
                strings.SetCulture(culture);
                options.FitColumnsCommand.Execute(null);
                DrainDispatcher();
                Assert.IsTrue(pathColumn.Width.IsAbsolute && pathColumn.Width.Value == 400 && checkBox.Content.ToString() == strings["PathAutoWidth"]
                    && details.Label.Text == strings["DetailsTitle"],
                    "language and global fit preserve the opted-out path width and translate the new UI / " + culture);
            }
            options.SelectedColumn = options.Columns.Single(column => column.Id == "Path");
            options.MoveFirstCommand.Execute(null);
            DrainDispatcher();
            Assert.IsTrue(pathColumn.DisplayIndex == 0 && pathColumn.Width.Value == 400 && pathColumn.MaxWidth == 600,
                "moving the path to the frozen front keeps its bounded manual width");
            checkBox.IsChecked = true;
            DrainDispatcher();
            Assert.IsTrue(options.PathAutoWidth && store.Saved.PathAutoWidth && pathColumn.Width.IsAuto
                && double.IsPositiveInfinity(pathColumn.MaxWidth) && pathColumn.DisplayIndex == 0,
                "re-enabling automatic path width preserves the chosen column position");
            options.ResetOrderCommand.Execute(null);
            DrainDispatcher();
            Assert.IsTrue(pathColumn.DisplayIndex == grid.Columns.Count - 1 && options.Columns[^1].Id == "Path",
                "resetting a saved custom order returns the path to the end");
            vm.ClearCommand.Execute(null);
            DrainDispatcher();
            Assert.IsTrue(details.Path.Text.Length == 0 && details.Editor.Text.Length == 0, "Clear removes the previously selected path and details");
        }
        finally { settings.Close(); window.Close(); strings.SetCulture("en"); }
    }

    private static void CheckFileMoves(Application app, LocalizationService strings)
    {
        strings.SetCulture("en");
        var uiThread = Environment.CurrentManagedThreadId;
        var analysis = new ImmediateAnalysis();
        var mover = new RecordingFileMover();
        var reports = new RecordingMoveReports();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        mover.OnMove = (paths, folder, token) =>
        {
            entered.Set();
            // A filesystem call already in progress may return only after the user has cancelled.
            if (!release.Wait(TimeSpan.FromSeconds(10), CancellationToken.None)) throw new TimeoutException("Test move was not released.");
            return paths.Select((path, index) => new FileMoveResult(path,
                Path.Combine(Path.GetDirectoryName(path)!, folder, Path.GetFileName(path)),
                index == 0 ? FileMoveOutcome.Moved : token.IsCancellationRequested ? FileMoveOutcome.Cancelled : FileMoveOutcome.TargetExists)).ToArray();
        };
        using var vm = CreateMainViewModel(analysis, new EmptyPicker(), strings, CreateOptions(strings), fileMover: mover, moveReports: reports);
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
        var previousMain = app.MainWindow;
        app.MainWindow = window;
        var themes = new ThemeService(app);
        ContextMenu? menu = null;
        ReportDialog? reportWindow = null;
        var errors = new StringWriter();
        using var listener = new TextWriterTraceListener(errors);
        var bindingSource = PresentationTraceSources.DataBindingSource;
        var previousLevel = bindingSource.Switch.Level;
        bindingSource.Switch.Level = SourceLevels.Error;
        bindingSource.Listeners.Add(listener);
        try
        {
            window.Show();
            var directory = Path.Combine(Path.GetTempPath(), "FileScope-move-ui-" + Guid.NewGuid().ToString("N"));
            var paths = new[] { Path.Combine(directory, "first.exe"), Path.Combine(directory, "second.exe"), Path.Combine(directory, "third.exe") };
            vm.DropFilesCommand.Execute(paths);
            PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 3);
            var first = vm.Rows[0];
            var second = vm.Rows[1];
            var third = vm.Rows[2];
            var grid = (DataGrid)window.FindName("ResultsGrid");
            grid.UnselectAll();
            grid.SelectedItems.Add(first);
            grid.SelectedItems.Add(second);
            grid.ScrollIntoView(first);
            window.UpdateLayout();
            DrainDispatcher();
            var container = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(first);
            menu = container.ContextMenu;
            menu.PlacementTarget = container;
            menu.IsOpen = true;
            DrainDispatcher();
            var moveItem = MenuFor(menu, vm.MoveSelectedCommand);
            Assert.IsTrue(vm.CanMoveSelected && moveItem.Visibility == Visibility.Visible && moveItem.IsEnabled
                && ReferenceEquals(moveItem.Command, vm.MoveSelectedCommand) && ReferenceEquals(menu.DataContext, vm),
                "real grid multi-selection enables the row menu's move command for identical signature results");
            Assert.IsTrue(!vm.ShowFilePropertiesCommand.CanExecute(null) && !vm.ShowInExplorerCommand.CanExecute(null),
                "single-file shell actions are disabled for a move group with multiple selected rows");
            Assert.IsTrue(ReferenceEquals(menu.Items[0], moveItem) && menu.Items[1] is Separator { Visibility: Visibility.Visible },
                "the move action is first and separated from shell actions");
            third.Complete(third.Result! with { Signature = new SignatureResult(SignatureStatus.Revoked, RevocationMode.OfflineCache) });
            grid.SelectedItems.Add(third);
            DrainDispatcher();
            Assert.IsTrue(!vm.CanMoveSelected && moveItem.Visibility == Visibility.Collapsed
                && ((Separator)menu.Items[1]).Visibility == Visibility.Collapsed,
                "mixed signatures hide both the move action and its separator");
            vm.MoveSelectedCommand.Execute(null);
            Assert.IsTrue(mover.Sources.Length == 0, "a hidden move action also refuses programmatic execution");
            third.Reset();
            DrainDispatcher();
            Assert.IsTrue(!vm.CanMoveSelected && moveItem.Visibility == Visibility.Collapsed,
                "an unanalysed selected row also hides the move menu item");
            grid.SelectedItems.Remove(third);
            strings.SetCulture("de");
            DrainDispatcher();
            Assert.IsTrue(vm.CanMoveSelected && moveItem.IsEnabled && moveItem.Command.CanExecute(moveItem.CommandParameter)
                && moveItem.Header.ToString() == strings.Format("MoveSelectedMenu", "ohnesig"),
                "a live move menu remains enabled after language refresh and row recycling");
            CheckAppearance(menu, themes.CurrentTheme);
            var image = Assert.IsInstanceOfType<Image>(moveItem.Icon);
            var drawing = Assert.IsInstanceOfType<DrawingGroup>(Assert.IsInstanceOfType<DrawingImage>(image.Source).Drawing);
            var folders = drawing.Children.OfType<ImageDrawing>().ToArray();
            var arrow = drawing.Children.OfType<GeometryDrawing>().Single().Bounds;
            Assert.HasCount(2, folders);
            Assert.IsTrue(folders[0].Bounds.Left < arrow.Left && arrow.Right < folders[1].Bounds.Right
                && arrow.Left <= folders[0].Bounds.Right && arrow.Right >= folders[1].Bounds.Left);
            var hash = first.SHA256;
            InvokeMenuItem(moveItem);
            PumpUntil(() => entered.IsSet);
            Assert.IsTrue(vm.IsBusy && vm.ShowWaitIndicator && !vm.CanMoveSelected
                && !vm.ClearCommand.CanExecute(null) && vm.StatusText.StartsWith(strings["MovingFiles"], StringComparison.Ordinal),
                "moving runs as a cancellable background job and disables conflicting commands");
            menu.IsOpen = false;
            release.Set();
            PumpUntil(() => !vm.IsBusy && reports.Results != null);
            var destination = Path.Combine(directory, "ohnesig", "first.exe");
            Assert.IsTrue(mover.Sources.SequenceEqual(paths.Take(2)) && mover.Folder == "ohnesig"
                && mover.Listed!.SetEquals(paths) && mover.ThreadId != uiThread && reports.ThreadId == uiThread,
                "move inputs are captured on the UI thread, files move on a worker, and the report returns to the UI");
            Assert.IsTrue(first.FullPath == destination && first.Result!.FullPath == destination && first.SHA256 == hash
                && second.FullPath == paths[1] && reports.Results!.Select(result => result.Outcome).SequenceEqual([FileMoveOutcome.Moved, FileMoveOutcome.TargetExists]),
                "only successfully moved rows get new paths and all outcomes reach the report");
            var calls = analysis.Calls;
            vm.DropFilesCommand.Execute(new[] { destination });
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(vm.Rows.Count == 3 && analysis.Calls == calls, "a moved destination stays protected by intake deduplication");
            vm.DropFilesCommand.Execute(new[] { paths[0] });
            PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 4);
            Assert.IsTrue(vm.Rows.Count == 4 && analysis.Calls == calls + 1, "a successfully moved source path becomes available for a new file");

            // A separate batch proves cancellation retains a completed move and the remaining rows.
            entered.Reset();
            release.Reset();
            grid.UnselectAll();
            grid.SelectedItems.Add(second);
            grid.SelectedItems.Add(vm.Rows[3]);
            vm.MoveSelectedCommand.Execute(null);
            PumpUntil(() => entered.IsSet);
            vm.CancelCommand.Execute(null);
            Assert.IsTrue(vm.IsBusy && !vm.CancelCommand.CanExecute(null), "the window accepted cancellation while the file operation was blocked");
            release.Set();
            PumpUntil(() => !vm.IsBusy && reports.Results!.Any(result => result.Outcome == FileMoveOutcome.Cancelled));
            Assert.IsTrue(second.FullPath == Path.Combine(directory, "ohnesig", "second.exe") && vm.Rows[3].FullPath == paths[0]
                && reports.Results!.Select(result => result.Outcome).SequenceEqual([FileMoveOutcome.Moved, FileMoveOutcome.Cancelled]),
                "cancellation keeps successful move paths and reports each unattempted file");
            var reportResults = reports.Results!;
            var modalOpened = false;
            app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                var dialog = app.Windows.OfType<ReportDialog>().SingleOrDefault(candidate => candidate.IsVisible);
                if (dialog == null) return;
                modalOpened = ReferenceEquals(dialog.Owner, window) && ComponentDispatcher.IsThreadModal && !dialog.ShowInTaskbar;
                ((Button)dialog.FindName("CloseButton")).Command.Execute(null);
            }));
            var showReport = new FileMoveReportService().ShowAsync(reportResults);
            PumpUntil(() => showReport.IsCompleted);
            showReport.GetAwaiter().GetResult();
            Assert.IsTrue(modalOpened && !app.Windows.OfType<ReportDialog>().Any(candidate => candidate.IsVisible),
                "the real move report service opens an owned modal window and its Close button returns");
            reportWindow = FileMoveReportService.CreateDialog(reportResults);
            reportWindow.Owner = window;
            reportWindow.ShowActivated = false;
            reportWindow.Show();
            var reportText = (TextBox)reportWindow.FindName("ReportText");
            Assert.IsTrue(reportText.IsReadOnly && reportText.HorizontalScrollBarVisibility == ScrollBarVisibility.Auto
                && reportText.VerticalScrollBarVisibility == ScrollBarVisibility.Auto && reportWindow.ResizeMode == ResizeMode.CanResize,
                "the move report is resizable with selectable read-only text and both scrollbars");
            reportText.Select(1, 4);
            Assert.AreEqual(reportText.Text.Substring(1, 4), reportText.SelectedText);
            Assert.IsFalse(reportWindow.ConfirmCommand.CanExecute(null));
            Assert.AreEqual(Visibility.Collapsed, ((Button)reportWindow.FindName("ConfirmButton")).Visibility);
            Assert.AreEqual(Math.Min(960, SystemParameters.WorkArea.Width), reportWindow.Width);
            Assert.AreEqual(Math.Min(640, SystemParameters.WorkArea.Height), reportWindow.Height);

            foreach (var culture in new[] { "de", "en", "zh-Hans" })
            {
                strings.SetCulture(culture);
                DrainDispatcher();
                Assert.IsTrue(reportWindow.Title == strings["MoveReportTitle"] && reportText.Text == FileMoveReport.Format(reportResults, strings)
                    && ((TextBlock)reportWindow.FindName("SummaryText")).Text == FileMoveReport.Summary(reportResults, strings)
                    && ((Button)reportWindow.FindName("CloseButton")).Content.ToString() == strings["Close"],
                    "the existing move report updates title, counts, details and Close together / " + culture);
            }
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                themes.Apply(theme);
                DrainDispatcher();
                Assert.IsTrue(((SolidColorBrush)((TextBlock)reportWindow.FindName("SummaryText")).Foreground).Color
                        == ((SolidColorBrush)app.FindResource("MutedBrush")).Color,
                    "the existing move report follows the current palette / " + theme);
            }
            Assert.IsTrue(errors.ToString().Length == 0, "move menu and report have no WPF binding errors: " + errors);
        }
        finally
        {
            release.Set();
            if (menu != null) menu.IsOpen = false;
            reportWindow?.Close();
            window.Close();
            app.MainWindow = previousMain;
            themes.Apply(AppTheme.Light);
            strings.SetCulture("en");
            bindingSource.Listeners.Remove(listener);
            bindingSource.Switch.Level = previousLevel;
        }
    }

    private static void CheckFileContextMenu(Application app, LocalizationService strings)
    {
        var directory = Path.Combine(Path.GetTempPath(), "FileScope-shell-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(directory, "nested"));
        var firstPath = Path.Combine(directory, "first.txt");
        var secondPath = Path.Combine(directory, "nested", "second, 中文 & #.txt");
        File.WriteAllText(firstPath, "abc");
        File.WriteAllText(secondPath, "abc");
        strings.SetCulture("en");
        var shell = new RecordingFileShell();
        var themes = new ThemeService(app);
        using var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings,
            CreateOptions(strings), fileShell: shell);
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
        ContextMenu? menu = null;
        try
        {
            window.Show();
            vm.BrowseCommand.Execute(new[] { firstPath, secondPath });
            PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 2);
            var first = vm.Rows[0];
            var second = vm.Rows[1];
            var grid = (DataGrid)window.FindName("ResultsGrid");
            var errorText = (TextBlock)window.FindName("FileActionErrorText");
            var status = vm.StatusText;
            var summary = vm.LastRunSummary;
            Assert.IsTrue(grid.ContextMenu == null, "empty grid space and column headers have no file context menu");
            Assert.IsFalse(vm.OpenFileCommand.CanExecute(null) || vm.OpenWithCommand.CanExecute(null)
                || vm.CopyFolderPathCommand.CanExecute(null) || vm.CopyFilePathCommand.CanExecute(null));
            Assert.IsTrue(!vm.ShowFilePropertiesCommand.CanExecute(null) && !vm.ShowInExplorerCommand.CanExecute("wrong type"),
                "file commands are disabled without a selected file");
            vm.ShowFilePropertiesCommand.Execute(null);
            vm.ShowInExplorerCommand.Execute(null);
            Assert.IsTrue(shell.Requests.Count == 0, "an empty selection never calls the shell service");

            vm.SelectedRow = first;
            menu = OpenMenu(second);
            var properties = MenuFor(menu, vm.ShowFilePropertiesCommand);
            var explorer = MenuFor(menu, vm.ShowInExplorerCommand);
            CheckExplorerIcon(explorer);
            Assert.HasCount(8, menu.Items);
            CheckOpenAndCopy(menu, shell, grid, first, secondPath, firstPath, errorText);
            Assert.IsTrue(ReferenceEquals(vm.SingleSelectedRow, second) && ReferenceEquals(menu.DataContext, vm)
                && properties.CommandParameter is null && explorer.CommandParameter is null,
                "shell commands target the single selected file without retaining a row container");
            InvokeMenuItem(properties);
            PumpUntil(() => shell.Requests.Count == 1);
            Assert.IsTrue(shell.Requests[0] == ("properties", secondPath), "Properties receives the exact nested Unicode file path");

            menu = OpenMenu(second);
            InvokeMenuItem(MenuFor(menu, vm.ShowInExplorerCommand));
            PumpUntil(() => shell.Requests.Count == 2);
            Assert.IsTrue(shell.Requests[1] == ("explorer", secondPath), "Explorer receives the file itself, including spaces, commas and Unicode");
            Assert.IsTrue(vm.StatusText == status && ReferenceEquals(vm.LastRunSummary, summary) && !vm.HasFileActionError,
                "successful shell actions preserve analysis status and run statistics");

            grid.SelectedItems.Add(first);
            menu = OpenMenu(first, preserveSelection: true);
            Assert.IsTrue(!MenuFor(menu, vm.ShowFilePropertiesCommand).IsEnabled && !MenuFor(menu, vm.ShowInExplorerCommand).IsEnabled,
                "both shell menu items are disabled while multiple files are marked");
            vm.ShowFilePropertiesCommand.Execute(null);
            vm.ShowInExplorerCommand.Execute(null);
            Assert.IsTrue(shell.Requests.Count == 2, "multi-selection cannot invoke either shell action programmatically");
            menu = OpenMenu(first);
            InvokeMenuItem(MenuFor(menu, vm.ShowInExplorerCommand));
            PumpUntil(() => shell.Requests.Count == 3);
            Assert.IsTrue(shell.Requests[2] == ("explorer", firstPath), "selecting one different file re-enables Explorer with that file's path");

            menu = OpenMenu(second);
            shell.Succeed = false;
            vm.ShowFilePropertiesCommand.Execute(null);
            DrainDispatcher();
            Assert.IsTrue(vm.HasFileActionError && errorText.IsVisible && errorText.Text.Contains(secondPath, StringComparison.Ordinal),
                "a failed Properties request displays a separate visible error with the file path");
            Assert.IsTrue(vm.StatusText == status && ReferenceEquals(vm.LastRunSummary, summary) && vm.LastError.Length == 0,
                "shell failures do not replace the analysis result, timing or analysis error");
            foreach (var culture in new[] { "de", "en", "zh-Hans" })
            {
                strings.SetCulture(culture);
                menu = OpenMenu(second);
                Assert.AreEqual(strings["FileOpenMenu"], MenuFor(menu, vm.OpenFileCommand).Header);
                Assert.AreEqual(strings["FileOpenWithMenu"], MenuFor(menu, vm.OpenWithCommand).Header);
                Assert.AreEqual(strings["CopyFolderPathMenu"], MenuFor(menu, vm.CopyFolderPathCommand).Header);
                Assert.AreEqual(strings["CopyFilePathMenu"], MenuFor(menu, vm.CopyFilePathCommand).Header);
                Assert.IsTrue((string)MenuFor(menu, vm.ShowFilePropertiesCommand).Header == strings["FilePropertiesMenu"]
                    && (string)MenuFor(menu, vm.ShowInExplorerCommand).Header == strings["ShowInExplorerMenu"],
                    "both context menu labels follow the selected language / " + culture);
                Assert.IsTrue(errorText.Text == strings.Format("FilePropertiesError", secondPath),
                    "an existing shell error follows the selected language / " + culture);
                menu.IsOpen = false;
            }

            vm.ShowInExplorerCommand.Execute(null);
            DrainDispatcher();
            Assert.IsTrue(errorText.Text == strings.Format("FileExplorerError", secondPath), "Explorer failures use their own localized explanation");
            shell.Succeed = true;
            vm.ShowInExplorerCommand.Execute(null);
            DrainDispatcher();
            Assert.IsTrue(!vm.HasFileActionError && errorText.Visibility == Visibility.Collapsed, "a successful retry clears the shell error");

            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                themes.Apply(theme);
                menu = OpenMenu(second);
                Assert.IsTrue(menu.Template != null && MenuFor(menu, vm.ShowFilePropertiesCommand).Template != null
                    && ReferenceEquals(vm.SingleSelectedRow, second)
                    && MenuFor(menu, vm.ShowInExplorerCommand).IsEnabled && HasNativeTheme(app, theme),
                    "native context menu templates and row commands remain usable after a theme switch / " + theme);
                CheckHighlight(MenuFor(menu, vm.ShowFilePropertiesCommand), MenuFor(menu, vm.ShowInExplorerCommand));
                CheckAppearance(menu, theme);
                menu.IsOpen = false;
            }

            shell.ExplorerCompletion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var explorerFinished = false;
            vm.ShowInExplorerCommand.CanExecuteChanged += (_, _) =>
            {
                if (shell.ExplorerCompletion.Task.IsCompleted) explorerFinished = true;
            };
            vm.ShowInExplorerCommand.Execute(null);
            Assert.IsTrue(!vm.ShowInExplorerCommand.CanExecute(first) && vm.ClearCommand.CanExecute(null),
                "pending Explorer requests prevent duplicate launches without blocking the rest of the window");
            vm.ClearCommand.Execute(null);
            shell.ExplorerCompletion.SetResult(false);
            PumpUntil(() => explorerFinished);
            Assert.IsTrue(vm.Rows.Count == 0 && !vm.HasFileActionError && vm.StatusText == strings["Cleared"],
                "an Explorer completion after Clear cannot restore stale errors or rows");
            Assert.IsTrue(!vm.ShowFilePropertiesCommand.CanExecute(second) && !vm.ShowInExplorerCommand.CanExecute(second),
                "commands reject a former row after Clear");

            // Exercise only the guards of the real service: no Explorer or property sheet is opened.
            File.Delete(secondPath);
            var native = new FileShellService();
            var propertiesRequest = native.TryShowPropertiesAsync(secondPath);
            PumpUntil(() => propertiesRequest.IsCompleted);
            Assert.IsFalse(propertiesRequest.GetAwaiter().GetResult(), "real Properties service rejects a file deleted since analysis");
            var missing = native.TryShowInExplorerAsync(secondPath);
            PumpUntil(() => missing.IsCompleted);
            Assert.IsTrue(!missing.GetAwaiter().GetResult(), "real Explorer service rejects a file deleted since analysis");

            ContextMenu OpenMenu(FileRowViewModel row, bool preserveSelection = false)
            {
                if (menu != null) menu.IsOpen = false;
                if (!preserveSelection)
                {
                    grid.UnselectAll();
                    grid.SelectedItems.Add(row);
                }
                grid.ScrollIntoView(row);
                window.UpdateLayout();
                DrainDispatcher();
                var container = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(row);
                var contextMenu = container.ContextMenu;
                contextMenu.PlacementTarget = container;
                contextMenu.IsOpen = true;
                DrainDispatcher();
                return contextMenu;
            }
        }
        finally
        {
            if (menu != null) menu.IsOpen = false;
            window.Close();
            themes.Apply(AppTheme.Light);
            strings.SetCulture("en");
            Directory.Delete(directory, true);
        }
    }

    private static void CheckAboutDialog(Application app, LocalizationService strings)
    {
        strings.SetCulture("en");
        var themes = new ThemeService(app);
        var store = new MemoryPreferences();
        var options = new OptionsViewModel(strings, store, themes);
        using var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, options);
        var main = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
        var links = new RecordingExternalLinks();
        var defaults = AboutWindow.Create(links);
        var about = AboutWindow.Create(links, width: 710);
        Assert.AreEqual(Math.Min(710, SystemParameters.WorkArea.Width), about.Width);
        Assert.AreEqual(defaults.Height, about.Height);
        defaults.Close();

        about.ShowActivated = false;
        var errors = new StringWriter();
        using var listener = new TextWriterTraceListener(errors);
        var bindingSource = PresentationTraceSources.DataBindingSource;
        var previousLevel = bindingSource.Switch.Level;
        bindingSource.Switch.Level = SourceLevels.Error;
        bindingSource.Listeners.Add(listener);
        try
        {
            main.Show();
            about.Owner = main;
            var opened = false;
            app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                // Close through the bound button command without following a project link.
                var dialog = app.Windows.OfType<AboutDialog>().SingleOrDefault(window => window.IsVisible);
                if (dialog == null) return;
                opened = ReferenceEquals(dialog.Owner, main) && ComponentDispatcher.IsThreadModal && !dialog.ShowInTaskbar;
                ((Button)dialog.FindName("CloseAboutButton")).Command.Execute(null);
            }));
            var button = (Button)main.FindName("AboutButton");
            var peer = new ButtonAutomationPeer(button);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            PumpUntil(() => opened && !app.Windows.OfType<AboutDialog>().Any(window => window.IsVisible));
            Assert.IsTrue(opened && !app.Windows.OfType<AboutDialog>().Any(window => window.IsVisible),
                "the real About button opens an owned modal dialog and its Close button returns to the main window");

            var saves = store.SaveCount;
            about.Show();
            DrainDispatcher();
            var assembly = typeof(FileScope.App.App).Assembly;
            var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
            Assert.IsTrue(((TextBlock)about.FindName("VersionValue")).Text == version,
                "About shows the running application version, including release/build suffixes, instead of the test host version");
            var license = (TextBox)about.FindName("LicenseText");
            Assert.IsTrue(license.IsReadOnly && license.Text.StartsWith("MIT License", StringComparison.Ordinal)
                && license.Text.Contains("Copyright (c) 2026 ixylon88", StringComparison.Ordinal)
                && license.Text.Contains("THE SOFTWARE IS PROVIDED", StringComparison.Ordinal) && links.Requests.Count == 0,
                "the full MIT license and copyright are available offline without opening a browser");
            var close = (Button)about.FindName("CloseAboutButton");
            Assert.IsTrue(close.IsCancel && close.IsDefault && !about.ShowInTaskbar,
                "About supports Escape, the default close action and no separate taskbar entry");
            var repository = (Hyperlink)about.FindName("RepositoryLink");
            var licenseLink = (Hyperlink)about.FindName("LicenseLink");
            repository.RaiseEvent(new RequestNavigateEventArgs(repository.NavigateUri, "") { RoutedEvent = Hyperlink.RequestNavigateEvent });
            Assert.IsTrue(links.Requests.Count == 1 && links.Requests[0].AbsoluteUri == "https://github.com/ixylon88/FileScope",
                "the repository hyperlink delegates the correct HTTPS target to the replaceable link service");
            licenseLink.RaiseEvent(new RequestNavigateEventArgs(licenseLink.NavigateUri, "") { RoutedEvent = Hyperlink.RequestNavigateEvent });
            Assert.IsTrue(links.Requests.Count == 2 && links.Requests[1].AbsoluteUri == "https://github.com/ixylon88/FileScope/blob/dev/LICENSE",
                "the online license hyperlink points to this repository's license");
            links.Succeed = false;
            repository.RaiseEvent(new RequestNavigateEventArgs(repository.NavigateUri, "") { RoutedEvent = Hyperlink.RequestNavigateEvent });
            var linkError = (TextBlock)about.FindName("LinkErrorText");
            Assert.IsTrue(linkError.Visibility == Visibility.Visible && linkError.Text == strings["AboutLinkError"] && about.IsVisible,
                "a failed browser launch is explained inside About without closing the dialog");
            foreach (var language in strings.Languages)
            {
                strings.SetCulture(language.CultureName);
                DrainDispatcher();
                var expectedTitle = language.CultureName switch { "de" => "Über FileScope", "zh-Hans" => "关于 FileScope", _ => "About FileScope" };
                Assert.IsTrue(about.Title == expectedTitle && string.Equals(about.Language.IetfLanguageTag, strings.Culture.IetfLanguageTag, StringComparison.OrdinalIgnoreCase)
                    && ((TextBlock)about.FindName("AboutDescription")).Text == strings["AboutDescription"]
                    && System.Windows.Automation.AutomationProperties.GetName(button) == expectedTitle,
                    "About title, description, language and accessible button name are localized / " + language.CultureName);
                var featureKeys = new[] { "AboutFeatureHashes", "AboutFeatureSignatures", "AboutFeatureMetadata", "AboutFeatureFiles", "AboutFeatureExport" };
                var features = ((ItemsControl)about.FindName("FeatureList")).Items.Cast<string>().ToArray();
                Assert.IsTrue(features.Length == featureKeys.Length && features.Zip(featureKeys).All(pair =>
                        pair.First == strings[pair.Second])
                    && ((TextBlock)about.FindName("EfficiencyText")).Text == strings["AboutEfficiency"]
                    && ((TextBlock)about.FindName("AdditionalReadsText")).Text == strings["AboutAdditionalReads"]
                    && linkError.Text == strings["AboutLinkError"],
                    "About features, read-pass qualification and browser error follow the language / " + language.CultureName);
            }
            links.Succeed = true;
            repository.RaiseEvent(new RequestNavigateEventArgs(repository.NavigateUri, "") { RoutedEvent = Hyperlink.RequestNavigateEvent });
            Assert.IsTrue(linkError.Visibility == Visibility.Collapsed, "a successful link retry clears the previous browser error");

            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                themes.Apply(theme);
                DrainDispatcher();
                about.UpdateLayout();
                var expected = theme == AppTheme.Dark ? Color.FromRgb(0xB1, 0xB1, 0xBA) : Color.FromRgb(0x59, 0x65, 0x79);
                Assert.IsTrue(((SolidColorBrush)((TextBlock)about.FindName("VersionValue")).Foreground).Color == expected
                    && ((SolidColorBrush)((TextBlock)about.FindName("AdditionalReadsText")).Foreground).Color == expected,
                    "the existing About dialog follows the application palette / " + theme);
            }
            ((Expander)about.FindName("LicenseExpander")).IsExpanded = true;
            about.Width = about.MinWidth;
            about.Height = about.MinHeight;
            DrainDispatcher();
            about.UpdateLayout();
            var scroll = (ScrollViewer)about.FindName("AboutScrollViewer");
            Assert.IsTrue(scroll.ScrollableHeight > 0 && close.IsVisible
                && close.TranslatePoint(new Point(0, close.ActualHeight), about).Y <= about.ActualHeight,
                "About content scrolls at the minimum size while Close stays in the window");
            close.Command.Execute(null);
            DrainDispatcher();
            Assert.IsTrue(!about.IsVisible && store.SaveCount == saves,
                "viewing About leaves saved preferences unchanged");

            DialogPlacementChecks.Check(main, () =>
            {
                var nextOptions = new OptionsViewModel(strings, store, themes);
                var next = new MainWindow(CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, nextOptions));
                next.Show();
                return next;
            }, () => store.Saved.AboutWindow, () => store.Saved.ShortcutsWindow);
            listener.Flush();
            Assert.IsTrue(errors.ToString().Length == 0, "About produces no WPF binding errors while opening, translating and switching themes");
        }
        finally
        {
            about.Close();
            main.Close();
            bindingSource.Listeners.Remove(listener);
            bindingSource.Switch.Level = previousLevel;
            themes.Apply(AppTheme.Light);
            strings.SetCulture("en");
        }
    }

    private sealed class RecordingExternalLinks : IExternalLinkService
    {
        public List<Uri> Requests { get; } = [];
        public bool Succeed { get; set; } = true;
        public bool TryOpen(Uri uri) { Requests.Add(uri); return Succeed; }
    }

    private static ResourceDictionary[] ThemePalettes(Application app) => app.Resources.MergedDictionaries
        .Where(dictionary => dictionary.Source?.OriginalString.EndsWith("ThemePalette.xaml", StringComparison.Ordinal) == true)
        .ToArray();

#pragma warning disable WPF0001 // Exercise the native Fluent API used by ThemeService.
    private static bool HasNativeTheme(Application app, AppTheme theme) =>
        app.ThemeMode == (theme == AppTheme.Dark ? ThemeMode.Dark : ThemeMode.Light);
    private static void SetNativeTheme(Application app, AppTheme theme) =>
        app.ThemeMode = theme == AppTheme.Dark ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001

    private static void CheckThemeService(Application app)
    {
        var controls = app.Resources.MergedDictionaries.Single(dictionary =>
            dictionary.Source?.OriginalString.EndsWith("Controls.xaml", StringComparison.Ordinal) == true);
        var converter = app.Resources["BoolToVisibility"];
        var originalPalette = ThemePalettes(app).Single();
        var originalBrush = app.FindResource("MutedBrush");
        _ = new ThemeService(app);
        Assert.IsTrue(ReferenceEquals(originalPalette, ThemePalettes(app).Single()) && ReferenceEquals(originalBrush, app.FindResource("MutedBrush")),
            "constructing with the existing matching App.xaml palette preserves its resources");
        foreach (var palette in ThemePalettes(app)) app.Resources.MergedDictionaries.Remove(palette);
        var service = new ThemeService(app);
        Assert.IsTrue(service.CurrentTheme == AppTheme.Light && HasNativeTheme(app, AppTheme.Light)
            && ThemePalettes(app).Length == 1 && ((SolidColorBrush)app.FindResource("MutedBrush")).Color == Color.FromRgb(0x59, 0x65, 0x79),
            "constructing the theme service installs a missing palette even when the native mode is unchanged");
        try
        {
            service.Apply(AppTheme.Dark);
            Assert.IsTrue(service.CurrentTheme == AppTheme.Dark && HasNativeTheme(app, AppTheme.Dark)
                && ThemePalettes(app).Length == 1 && ((SolidColorBrush)app.FindResource("MutedBrush")).Color == Color.FromRgb(0xB1, 0xB1, 0xBA),
                "applying dark changes both the custom palette and native Fluent mode");
            var palette = ThemePalettes(app).Single();
            var brush = app.FindResource("MutedBrush");
            service.Apply(AppTheme.Dark);
            Assert.IsTrue(ReferenceEquals(palette, ThemePalettes(app).Single()) && ReferenceEquals(brush, app.FindResource("MutedBrush")),
                "reapplying an initialized theme retains the existing resource objects");
            app.Resources.MergedDictionaries.Remove(palette);
            service.Apply(AppTheme.Light);
            Assert.IsTrue(service.CurrentTheme == AppTheme.Light && HasNativeTheme(app, AppTheme.Light)
                && ThemePalettes(app).Length == 1 && ((SolidColorBrush)app.FindResource("MutedBrush")).Color == Color.FromRgb(0x59, 0x65, 0x79),
                "inserting a palette also synchronizes native mode when no earlier palette exists");
            SetNativeTheme(app, AppTheme.Dark);
            service = new ThemeService(app);
            Assert.IsTrue(service.CurrentTheme == AppTheme.Dark && HasNativeTheme(app, AppTheme.Dark)
                && ThemePalettes(app).Length == 1 && ((SolidColorBrush)app.FindResource("MutedBrush")).Color == Color.FromRgb(0xB1, 0xB1, 0xBA),
                "construction repairs a palette that does not match the native application mode");
            palette = ThemePalettes(app).Single();
            var rejected = false;
            try { service.Apply((AppTheme)999); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Assert.IsTrue(rejected && service.CurrentTheme == AppTheme.Dark && HasNativeTheme(app, AppTheme.Dark)
                && ReferenceEquals(palette, ThemePalettes(app).Single()), "invalid themes leave native mode and resources intact");
            var wrongThread = Task.Run(() =>
            {
                try { service.Apply(AppTheme.Dark); return false; }
                catch (InvalidOperationException) { return true; }
            }).GetAwaiter().GetResult();
            Assert.IsTrue(wrongThread && ReferenceEquals(palette, ThemePalettes(app).Single()),
                "even an unchanged theme must be applied on the owning WPF dispatcher");
            Assert.IsTrue(app.Resources.MergedDictionaries.Contains(controls) && ReferenceEquals(converter, app.Resources["BoolToVisibility"]),
                "theme changes preserve unrelated application styles and converters");
        }
        finally { service.Apply(AppTheme.Light); }
    }

    private static void CheckThemeSwitching(Application app, LocalizationService strings)
    {
        strings.SetCulture("en");
        var themes = new ThemeService(app);
        var store = new MemoryPreferences();
        var options = new OptionsViewModel(strings, store, themes);
        var analysis = new ImmediateAnalysis();
        using var vm = CreateMainViewModel(analysis, new EmptyPicker(), strings, options);
        var main = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
        var settings = new OptionsWindow(options) { ShowActivated = false, ShowInTaskbar = false };
        var errors = new StringWriter();
        using var listener = new TextWriterTraceListener(errors);
        var bindingSource = PresentationTraceSources.DataBindingSource;
        var previousLevel = bindingSource.Switch.Level;
        bindingSource.Switch.Level = SourceLevels.Error;
        bindingSource.Listeners.Add(listener);
        try
        {
            main.Show();
            settings.Show();
            var input = Path.Combine(Path.GetTempPath(), "FileScope-theme-row.bin");
            vm.DropFilesCommand.Execute(new[] { input });
            PumpUntil(() => !vm.IsBusy);
            FilterByText(vm, Path.GetFileName(input));
            vm.SelectedRow = vm.Rows.Single();
            options.SelectedColumn = options.Columns.Single(column => column.Id == "SHA256");
            options.MoveLastCommand.Execute(null);
            main.UpdateLayout();
            settings.UpdateLayout();
            DrainDispatcher();
            var grid = (DataGrid)main.FindName("ResultsGrid");
            var statusColumn = grid.Columns.Single(column => ColumnLayoutBehavior.GetId(column) == "Status");
            OptionsHeaderChecks.CheckLayout(settings, (TabItem)settings.FindName("ExportOptionsTab"));
            var selector = OptionsHeaderChecks.From(settings).ThemeSelector;
            var columns = settings.ColumnEditor.ColumnList;
            var row = vm.Rows.Single();
            var result = row.Result;
            var digest = row.SHA256;
            var calls = analysis.Calls;
            var order = grid.Columns.OrderBy(column => column.DisplayIndex).Select(ColumnLayoutBehavior.GetId).ToArray();
            var subtitle = VisualChildren<TextBlock>(main).Single(text => text.Text == strings["Subtitle"]);
            var hint = VisualChildren<TextBlock>(settings).Single(text => text.Text == strings["HashFormatHint"]);
            Assert.IsTrue(selector.Items.Count == 2 && ReferenceEquals(selector.SelectedItem, options.SelectedTheme)
                && options.SelectedTheme.Value == AppTheme.Light, "the real theme selector reflects the initial application appearance");
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light, AppTheme.Dark })
            {
                var saves = store.SaveCount;
                selector.SelectedItem = options.Themes.Single(option => option.Value == theme);
                DrainDispatcher();
                grid.ScrollIntoView(row, statusColumn);
                columns.ScrollIntoView(options.SelectedColumn);
                main.UpdateLayout();
                settings.UpdateLayout();
                DrainDispatcher();
                var expectedMuted = theme == AppTheme.Dark ? Color.FromRgb(0xB1, 0xB1, 0xBA) : Color.FromRgb(0x59, 0x65, 0x79);
                var expectedBadge = theme == AppTheme.Dark ? Color.FromRgb(0xAD, 0xFE, 0xC8) : Color.FromRgb(0xDD, 0xEF, 0xE3);
                Assert.IsTrue(options.SelectedTheme.Value == theme && themes.CurrentTheme == theme && HasNativeTheme(app, theme)
                    && store.SaveCount == saves,
                    "selecting a theme in the real ComboBox previews it without a write / " + theme);
                Assert.IsTrue(((SolidColorBrush)subtitle.Foreground).Color == expectedMuted
                    && ((SolidColorBrush)hint.Foreground).Color == expectedMuted,
                    "existing main and options window text updates through DynamicResource / " + theme);
                // Native theme changes can rebuild DataGrid cell templates. Keep the
                // result row, but reacquire its current visual instead of inspecting
                // a detached badge whose bindings may already be disconnected.
                var statusContent = statusColumn.GetCellContent(row);
                var badge = statusContent == null ? null : VisualChildren<StatusBadge>(statusContent).SingleOrDefault();
                var actualBadge = (badge?.Content as Border)?.Background as SolidColorBrush;
                var attached = badge != null && ReferenceEquals(Window.GetWindow(badge), main);
                Assert.IsTrue(badge is { IsLoaded: true, IsVisible: true, Tone: StatusTone.Success }
                    && attached && ReferenceEquals(badge.DataContext, row) && badge.Text == row.StateText
                    && actualBadge?.Color == expectedBadge,
                    $"the displayed success badge for the existing row follows the current palette / {theme} "
                    + $"(expected: {expectedBadge}, actual: {actualBadge?.Color.ToString() ?? "missing"}, "
                    + $"tone: {badge?.Tone.ToString() ?? "missing"}, attached: {attached})");
                Assert.IsTrue(columns.ItemContainerGenerator.ContainerFromItem(options.SelectedColumn) is ListBoxItem item
                    && item.HorizontalContentAlignment == HorizontalAlignment.Left
                    && item.VerticalContentAlignment == VerticalAlignment.Center,
                    "realized options list items keep valid alignment after switching / " + theme);
                Assert.IsTrue(ThemePalettes(app).Length == 1
                    && grid.Columns.OrderBy(column => column.DisplayIndex).Select(ColumnLayoutBehavior.GetId).SequenceEqual(order)
                    && grid.FrozenColumnCount == 2 && grid.EnableRowVirtualization && grid.EnableColumnVirtualization,
                    "repeated switches retain one palette, column order and grid virtualization / " + theme);

                TabHeaderChecks.Check((TabItem)settings.FindName("ExportOptionsTab"));
            }
            Assert.IsTrue(analysis.Calls == calls && ReferenceEquals(row.Result, result) && row.SHA256 == digest
                && ReferenceEquals(vm.SelectedRow, row) && vm.SearchText == Path.GetFileName(input) && vm.RowsView.Count == 1,
                "theme changes preserve existing analysis results, selection and filters without another analysis");
            foreach (var language in options.Languages)
            {
                options.SelectedLanguage = language;
                DrainDispatcher();
                var expected = language.CultureName switch { "de" => "Dunkel", "zh-Hans" => "深色", _ => "Dark" };
                Assert.IsTrue(VisualChildren<TextBlock>(selector).Any(text => text.Text == expected)
                    && System.Windows.Automation.AutomationProperties.GetName(selector) == strings["Group_Theme"]
                    && themes.CurrentTheme == AppTheme.Dark && HasNativeTheme(app, AppTheme.Dark),
                    "the displayed theme label and accessible name follow the language / " + language.CultureName);
            }
            new OptionsFooterChecks(settings).SaveAndWait();
            Assert.IsFalse(settings.IsVisible);
            Assert.AreEqual("Dark", store.Saved.Theme);
            using var reopened = new OptionsViewModel(strings, store, new ThemeService(app));
            var restoredWindow = new OptionsWindow(reopened);
            try
            {
                restoredWindow.Measure(new Size(730, 740));
                restoredWindow.Arrange(new Rect(0, 0, 730, 740));
                DrainDispatcher();
                Assert.IsTrue(ReferenceEquals(OptionsHeaderChecks.From(restoredWindow).ThemeSelector.SelectedItem, reopened.SelectedTheme)
                    && reopened.SelectedTheme.Value == AppTheme.Dark && HasNativeTheme(app, AppTheme.Dark),
                    "a newly created options view and view model restore the saved theme");
            }
            finally { restoredWindow.Close(); }
            listener.Flush();
            Assert.IsTrue(errors.ToString().Length == 0, "theme and language switches produce no WPF binding errors in existing views");
        }
        finally
        {
            if (settings.IsVisible) settings.Close();
            main.Close();
            bindingSource.Listeners.Remove(listener);
            bindingSource.Switch.Level = previousLevel;
            themes.Apply(AppTheme.Light);
            strings.SetCulture("en");
        }
    }

    private static void CheckCheckboxPersistence(LocalizationService strings)
    {
        var store = new MemoryPreferences();
        store.Save(new UserPreferences
        {
            Analysis = new AnalysisPreferences
            {
                MD5 = true, SHA1 = true, SHA256 = false, SHA384 = true, SHA512 = false,
                InspectCertificates = false, OnlineRevocation = true, InspectFileProperties = true, InspectPeHeader = true
            }
        });
        var saves = store.SaveCount;
        using (var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, new OptionsViewModel(strings, store, new RecordingThemeService())))
        {
            Assert.IsTrue(store.SaveCount == saves, "restoring checkbox state performs no writes");
            Assert.IsTrue(vm.ChecksumOptions.Where(o => o.IsSelected).Select(o => o.Algorithm)
                .SequenceEqual(new[] { ChecksumAlgorithm.MD5, ChecksumAlgorithm.SHA1, ChecksumAlgorithm.SHA384 }),
                "main view restores each checksum independently, including disabled SHA-256");
            Assert.IsTrue(!vm.InspectCertificates && vm.OnlineRevocation && !vm.CanChooseOnlineRevocation,
                "disabled online-revocation checkbox retains its saved selection");
            Assert.IsTrue(vm.ShowMD5Column && vm.ShowSHA1Column && !vm.ShowSHA256Column && vm.ShowSHA384Column && !vm.ShowSHA512Column,
                "initial column visibility follows restored checksum choices");
            Assert.IsTrue(vm.InspectFileProperties && vm.InspectPeHeader, "new metadata checkboxes restore their saved choices");
            vm.InspectFileProperties = false;
            vm.InspectPeHeader = false;
            foreach (var option in vm.ChecksumOptions) option.IsSelected = false;
            vm.OnlineRevocation = false;
            PumpUntil(() => vm.Options.PendingWrites.IsCompleted);
            Assert.IsTrue(store.Saved.Analysis == new AnalysisPreferences { SHA256 = false, InspectCertificates = false },
                "unchecking options persists immediately before closing the window");
        }
        var analysis = new ImmediateAnalysis();
        using var reopened = CreateMainViewModel(analysis, new EmptyPicker(), strings, new OptionsViewModel(strings, store, new RecordingThemeService()));
        Assert.IsTrue(reopened.ChecksumOptions.All(o => !o.IsSelected) && !reopened.InspectCertificates && !reopened.OnlineRevocation && !reopened.InspectFileProperties && !reopened.InspectPeHeader,
            "restart preserves all nine checkboxes off");
        reopened.DropFilesCommand.Execute(new[] { Path.Combine(Path.GetTempPath(), "restored-options.bin") });
        PumpUntil(() => !reopened.IsBusy && reopened.Rows.Count == 1);
        Assert.IsTrue(analysis.LastOptions is { Algorithms.Count: 0, InspectSignature: false, RevocationMode: RevocationMode.OfflineCache,
            InspectFileProperties: false, InspectPeHeader: false },
            "analysis uses restored checkbox choices");
        foreach (var option in reopened.ChecksumOptions) option.IsSelected = true;
        reopened.InspectCertificates = true;
        reopened.OnlineRevocation = true;
        reopened.InspectFileProperties = true;
        reopened.InspectPeHeader = true;
        PumpUntil(() => reopened.Options.PendingWrites.IsCompleted);
        Assert.IsTrue(store.Saved.Analysis is { MD5: true, SHA1: true, SHA256: true, SHA384: true, SHA512: true,
            InspectCertificates: true, OnlineRevocation: true, InspectFileProperties: true, InspectPeHeader: true } && reopened.CanChooseOnlineRevocation,
            "each checksum, signature and metadata checkbox can be enabled and saved");
        reopened.ClearCommand.Execute(null);
        Assert.IsTrue(store.Saved.Analysis == reopened.Options.AnalysisPreferences && reopened.ChecksumOptions.All(o => o.IsSelected),
            "clear keeps saved analysis choices");
    }

    private static void CheckMetadataOptions(LocalizationService strings)
    {
        var store = new MemoryPreferences();
        var analysis = new ImmediateAnalysis();
        using var vm = CreateMainViewModel(analysis, new EmptyPicker(), strings, new OptionsViewModel(strings, store, new RecordingThemeService()));
        var window = new MainWindow(vm);
        try
        {
            window.Measure(new Size(1600, 900));
            window.Arrange(new Rect(0, 0, 1600, 900));
            DrainDispatcher();
            var grid = (DataGrid)window.FindName("ResultsGrid");
            var columns = grid.Columns.ToDictionary(ColumnLayoutBehavior.GetId);
            // InitializeComponent registers names before a Window is shown. Its
            // visual tree need not exist yet, even after Measure/Arrange.
            var properties = window.FindName("InspectFilePropertiesCheckBox") as CheckBox
                ?? throw new InvalidOperationException("MainWindow is missing InspectFilePropertiesCheckBox.");
            var pe = window.FindName("InspectPeHeaderCheckBox") as CheckBox
                ?? throw new InvalidOperationException("MainWindow is missing InspectPeHeaderCheckBox.");
            Assert.IsTrue(BindingOperations.GetBinding(properties, CheckBox.IsCheckedProperty)?.Path.Path == nameof(MainViewModel.InspectFileProperties)
                && BindingOperations.GetBinding(pe, CheckBox.IsCheckedProperty)?.Path.Path == nameof(MainViewModel.InspectPeHeader),
                "named metadata controls retain their real view-model bindings");
            string[] propertyColumns = ["FileDescription", "FileLanguage", "FileType", "FileVersion", "ProductName",
                "ProductVersion", "CompanyName", "OriginalFilename", "InternalName", "Copyright", "Trademarks", "Comments"];
            string[] peColumns = ["PeMachine", "PeFormat", "ManagedPlatform"];
            Assert.IsTrue(properties.IsChecked == false && pe.IsChecked == false
                && propertyColumns.Concat(peColumns).All(id => columns[id].Visibility == Visibility.Collapsed),
                "metadata controls and columns start disabled for old or missing settings");
            foreach (var (inspectProperties, inspectPe) in new[] { (true, false), (false, true), (true, true), (false, false) })
            {
                properties.IsChecked = inspectProperties;
                pe.IsChecked = inspectPe;
                DrainDispatcher();
                PumpUntil(() => vm.Options.PendingWrites.IsCompleted);
                Assert.IsTrue(vm.InspectFileProperties == inspectProperties && vm.InspectPeHeader == inspectPe
                    && store.Saved.Analysis?.InspectFileProperties == inspectProperties && store.Saved.Analysis.InspectPeHeader == inspectPe,
                    "actual metadata checkbox bindings update and save independent choices");
                Assert.IsTrue(propertyColumns.All(id => columns[id].Visibility == (inspectProperties ? Visibility.Visible : Visibility.Collapsed))
                    && peColumns.All(id => columns[id].Visibility == (inspectPe ? Visibility.Visible : Visibility.Collapsed)),
                    "metadata column groups follow their own checkbox");
                var calls = analysis.Calls;
                if (vm.Rows.Count == 0)
                    vm.DropFilesCommand.Execute(new[] { Path.Combine(Path.GetTempPath(), "metadata.exe") });
                else vm.ReanalyseCommand.Execute(null);
                PumpUntil(() => analysis.Calls > calls && !vm.IsBusy);
                Assert.IsTrue(analysis.LastOptions?.InspectFileProperties == inspectProperties && analysis.LastOptions.InspectPeHeader == inspectPe
                    && (vm.Rows[0].FileDescription.Length != 0) == inspectProperties && (vm.Rows[0].PeMachine.Length != 0) == inspectPe,
                    "drop/reanalysis uses selected metadata flags and publishes the returned values");
            }
        }
        finally { window.Close(); }
    }

    private static void CheckFolderAndExport(LocalizationService strings)
    {
        strings.SetCulture("en");
        var directory = Path.Combine(Path.GetTempPath(), "FileScope-folder-ui-" + Guid.NewGuid().ToString("N"));
        var source = Path.Combine(directory, "input");
        Directory.CreateDirectory(Path.Combine(source, "nested"));
        var first = Path.Combine(source, "one, 中文.bin");
        var second = Path.Combine(source, "nested", "two.bin");
        File.WriteAllText(first, "original one");
        File.WriteAllText(second, "original two");
        var picker = new TestPicker { Files = [first], Folder = source, Destination = Path.Combine(directory, "results.csv") };
        var analysis = new ImmediateAnalysis();
        using var vm = CreateMainViewModel(analysis, picker, strings, CreateOptions(strings));
        var window = new MainWindow(vm);
        var optionsWindow = new OptionsWindow(vm.Options);
        try
        {
            DrainDispatcher();
            Assert.IsTrue(((Button)window.FindName("AddFolderButton")).Command == vm.AddFolderCommand
                && ((Button)window.FindName("ExportButton")).Command == vm.ExportCommand,
                "new ribbon buttons are bound to folder and export commands");
            Assert.IsTrue(!vm.ExportCommand.CanExecute(null), "empty results cannot be exported");
            vm.BrowseCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 1);
            vm.AddFolderCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 2);
            Assert.IsTrue(analysis.Calls == 2 && vm.Rows.All(row => row.State == RowStatus.Completed),
                "folder command includes subfolders and analyses only new paths");
            var finished = vm.StatusText;
            var progress = vm.Progress;
            var summary = vm.LastRunSummary;
            picker.Files = [];
            vm.BrowseCommand.Execute(null);
            Assert.AreEqual(finished, vm.StatusText, "Dismissing Open preserves the previous analysis summary.");
            Assert.AreEqual(progress, vm.Progress);
            Assert.AreSame(summary, vm.LastRunSummary);
            vm.AddFolderCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(analysis.Calls == 2 && vm.Rows.Count == 2, "adding the same folder again skips all duplicates");
            vm.Options.ClearExportColumnsCommand.Execute(null);
            DrainDispatcher();
            Assert.IsTrue(!vm.ExportCommand.CanExecute(null) && !((Button)window.FindName("ExportButton")).IsEnabled,
                "zero selected fields disables the export button");
            foreach (var column in vm.Options.Columns) column.IsExportSelected = column.Id is "Name" or "SHA256";
            var list = (ListBox)optionsWindow.FindName("ExportColumnList");
            Assert.IsTrue(ReferenceEquals(list.ItemsSource, vm.Options.Columns), "CSV options use the complete ordered column collection");
            var sha = vm.Options.Columns.Single(column => column.Id == "SHA256");
            var checkbox = (CheckBox)list.ItemTemplate.LoadContent();
            checkbox.DataContext = sha;
            DrainDispatcher();
            checkbox.IsChecked = false;
            Assert.IsTrue(!sha.IsExportSelected, "real CSV checkbox template updates the saved selection");
            checkbox.IsChecked = true;
            vm.Options.SetColumnOrder(["SHA256", "Name"]);
            vm.Options.SelectedHashFormat = vm.Options.HashFormats.Single(format => format.Value == HashFormat.Base64);
            FilterByText(vm, "no-row-matches");
            Assert.IsTrue(vm.RowsView.Count == 0 && vm.ExportCommand.CanExecute(null), "filters never disable export of loaded rows");
            vm.ExportCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            var csv = File.ReadAllText(picker.Destination!);
            var digest = Convert.ToBase64String(Convert.FromHexString(HashValue(ChecksumAlgorithm.SHA256)));
            Assert.IsTrue(csv.StartsWith("\"SHA-256\";\"File name\"\r\n", StringComparison.Ordinal)
                && csv.Contains($"\"{digest}\";\"one, 中文.bin\"") && csv.Contains($"\"{digest}\";\"two.bin\"")
                && analysis.Calls == 2, "CSV saves every loaded row with selected fields/order/format without reanalysis");
            var separator = (ComboBox)optionsWindow.FindName("CsvDelimiterSelector");
            separator.SelectedItem = vm.Options.CsvDelimiters.Single(option => option.Value == CsvDelimiter.Comma);
            DrainDispatcher();
            vm.ExportCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(vm.Options.SelectedCsvDelimiter.Value == CsvDelimiter.Comma
                && File.ReadAllText(picker.Destination!).StartsWith("\"SHA-256\",\"File name\"\r\n", StringComparison.Ordinal)
                && analysis.Calls == 2, "real delimiter selector changes exported separators without reanalysis");
            picker.Destination = Path.Combine(directory, "results.JSON");
            vm.ExportCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            using (var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(picker.Destination)))
            {
                Assert.IsTrue(json.RootElement.GetArrayLength() == 2
                    && json.RootElement.EnumerateArray().All(row => row.GetProperty("SHA256").GetString() == digest
                        && row.EnumerateObject().Select(property => property.Name).SequenceEqual(["SHA256", "Name"]))
                    && analysis.Calls == 2,
                    "JSON command uses extension, selected stable IDs and all rows without reanalysis");
            }
            picker.Destination = Path.Combine(directory, "results.txt");
            File.WriteAllText(picker.Destination, "keep existing");
            vm.ExportCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(vm.HasError && File.ReadAllText(picker.Destination) == "keep existing",
                "unsupported export extension reports an error without overwriting a file");
            var error = vm.LastError;
            vm.BrowseCommand.Execute(null);
            Assert.AreEqual(error, vm.LastError, "Dismissing Open preserves the displayed diagnostic.");
            picker.Destination = first;
            vm.ExportCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(vm.HasError && File.ReadAllText(first) == "original one", "export cannot overwrite an analyzed source file");
            picker.Destination = null;
            vm.ExportCommand.Execute(null);
            Assert.IsTrue(!vm.IsBusy && vm.Rows.Count == 2, "cancelling Save As leaves results unchanged");
            picker.Folder = null;
            vm.AddFolderCommand.Execute(null);
            Assert.IsTrue(!vm.IsBusy && vm.Rows.Count == 2, "cancelling the folder picker leaves results unchanged");
            picker.Folder = Path.Combine(directory, "missing");
            vm.AddFolderCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(vm.HasError && vm.AddFolderCommand.CanExecute(null), "folder errors are displayed and release the busy state");
        }
        finally { optionsWindow.Close(); window.Close(); Directory.Delete(directory, recursive: true); }
    }

    private static void CheckDroppedFolders(LocalizationService strings, string directory)
    {
        var firstRoot = Path.Combine(directory, "first");
        var nested = Path.Combine(firstRoot, "nested");
        var secondRoot = Path.Combine(directory, "second");
        var empty = Path.Combine(directory, "empty");
        Directory.CreateDirectory(nested);
        Directory.CreateDirectory(secondRoot);
        Directory.CreateDirectory(empty);
        var existing = Path.Combine(directory, "existing.bin");
        var direct = Path.Combine(directory, "direct.bin");
        var first = Path.Combine(firstRoot, "one.bin");
        var second = Path.Combine(nested, "two.bin");
        var third = Path.Combine(secondRoot, "three.bin");
        foreach (var path in new[] { existing, direct, first, second, third }) File.WriteAllText(path, "sample");
        try
        {
            var scanner = new RecordingFolderScanner();
            var confirmation = new TestConfirmation();
            var analysis = new ImmediateAnalysis();
            var picker = new TestPicker { Files = [existing] };
            using var vm = CreateMainViewModel(analysis, picker, strings, CreateOptions(strings), scanner,
                confirmation: confirmation);
            vm.BrowseCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            var existingRow = vm.Rows.Single();
            confirmation.OnConfirm = () => Assert.IsTrue(scanner.Roots.Count == 0 && analysis.Calls == 1
                && vm.Rows.Single() == existingRow, "folder confirmation precedes all scan, row and analysis work");
            vm.DropFilesCommand.Execute(new[] { firstRoot, direct });
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(confirmation.Calls == 1 && !vm.IsBusy && scanner.Roots.Count == 0
                && vm.Rows.Single() == existingRow && analysis.Calls == 1,
                "declining a mixed drop leaves existing rows untouched and adds neither files nor folders");
            confirmation.OnConfirm = null;
            vm.DropFilesCommand.Execute(new[] { direct });
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(confirmation.Calls == 1 && analysis.Calls == 2 && vm.Rows.Count == 2,
                "file-only drops do not require confirmation");

            confirmation.Answer = true;
            vm.DropFilesCommand.Execute(new[] { firstRoot, firstRoot + Path.DirectorySeparatorChar, nested,
                secondRoot, first, direct });
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(confirmation.Calls == 2 && scanner.Roots.Count == 3
                && scanner.Roots.ToHashSet().SetEquals([firstRoot, nested, secondRoot]),
                "one confirmation covers all normalized distinct folder roots");
            Assert.IsTrue(vm.Rows.Select(row => row.FullPath).ToHashSet().SetEquals([existing, direct, first, second, third])
                && analysis.Calls == 5 && vm.Rows.All(row => row.State == RowStatus.Completed) && !vm.HasError,
                "mixed and overlapping drops recurse, deduplicate paths and create no directory error rows");
            vm.DropFilesCommand.Execute(new[] { empty });
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(vm.Rows.Count == 5 && analysis.Calls == 5 && vm.StatusText == strings["FolderEmpty"],
                "an empty dropped folder adds no rows and reports an empty result");

            var remaining = Path.Combine(directory, "remaining.bin");
            File.WriteAllText(remaining, "remaining");
            confirmation.OnConfirm = () => Directory.Delete(empty);
            vm.DropFilesCommand.Execute(new[] { empty, firstRoot, remaining });
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(vm.HasError && vm.LastError.Contains(empty, StringComparison.Ordinal)
                && vm.Rows.Count == 6 && analysis.Calls == 6 && vm.Rows.Any(row => row.FullPath == remaining),
                "a root lost after confirmation is reported without discarding other roots or directly dropped files");

            var blocked = new BlockingFolderScanner(observeCancellation: false);
            var cancelledAnalysis = new ImmediateAnalysis();
            using var cancelled = CreateMainViewModel(cancelledAnalysis, picker, strings, CreateOptions(strings), blocked,
                confirmation: new TestConfirmation { Answer = true });
            cancelled.BrowseCommand.Execute(null);
            PumpUntil(() => !cancelled.IsBusy);
            var retainedRow = cancelled.Rows.Single();
            cancelled.DropFilesCommand.Execute(new[] { firstRoot, direct });
            try
            {
                PumpUntil(() => blocked.Started.Task.IsCompleted);
                Assert.IsTrue(cancelled.IsBusy && cancelled.CancelCommand.CanExecute(null)
                    && !cancelled.ClearCommand.CanExecute(null) && !cancelled.DropFilesCommand.CanExecute(new[] { third }),
                    "a confirmed folder drop participates in the busy and cancellation workflow");
                cancelled.CancelCommand.Execute(null);
            }
            finally { blocked.Release.TrySetResult(); }
            PumpUntil(() => !cancelled.IsBusy);
            Assert.IsTrue(cancelled.Rows.Single() == retainedRow && cancelledAnalysis.Calls == 1 && !cancelled.HasError,
                "scan cancellation discards the whole mixed drop even if the scanner returns late results");

            var previewRoots = Enumerable.Range(0, 6).Select(index => Path.Combine(directory, "preview-" + index)).ToArray();
            foreach (var root in previewRoots) Directory.CreateDirectory(root);
            var localizedConfirmation = new TestConfirmation();
            using var localized = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, CreateOptions(strings),
                confirmation: localizedConfirmation);
            foreach (var language in localized.Options.Languages)
            {
                localized.Options.SelectedLanguage = language;
                localized.DropFilesCommand.Execute(previewRoots);
                PumpUntil(() => !localized.IsBusy);
                Assert.IsTrue(localizedConfirmation.Title == strings["DropFoldersTitle"]
                    && !localizedConfirmation.Title.StartsWith('[')
                    && localizedConfirmation.Message.Contains(previewRoots[0], StringComparison.Ordinal)
                    && !localizedConfirmation.Message.Contains(previewRoots[5], StringComparison.Ordinal)
                    && localizedConfirmation.Message.Contains(strings.Format("DropFoldersMore", 1), StringComparison.Ordinal)
                    && !localizedConfirmation.Message.Contains("{0}", StringComparison.Ordinal)
                    && localized.Rows.Count == 0,
                    "folder confirmation is localized and bounds the path preview / " + language.CultureName);
            }
        }
        finally { strings.SetCulture("en"); }
    }

    private static void CheckFileOperationCancellation(LocalizationService strings)
    {
        var source = Path.Combine(Path.GetTempPath(), "FileScope-operation-source.bin");
        var scanner = new BlockingFolderScanner();
        var picker = new TestPicker { Files = [source], Folder = Path.GetTempPath() };
        var analysis = new ImmediateAnalysis();
        using (var vm = CreateMainViewModel(analysis, picker, strings, CreateOptions(strings), scanner))
        {
            var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show();
                var total = (ProgressBar)window.FindName("OperationProgress");
                var wait = (ProgressBar)window.FindName("OperationWaitIndicator");
                vm.BrowseCommand.Execute(null);
                PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 1);
                var existingRow = vm.Rows[0];
                vm.AddFolderCommand.Execute(null);
                PumpUntil(() => scanner.Started.Task.IsCompleted);
                Assert.AreEqual(Visibility.Hidden, total.Visibility);
                Assert.AreEqual(Visibility.Visible, wait.Visibility);
                Assert.IsTrue(wait.IsIndeterminate);
                Assert.AreEqual(TaskbarItemProgressState.Indeterminate, window.TaskbarItemInfo.ProgressState);
                Assert.IsTrue(vm.IsBusy && vm.ShowWaitIndicator && vm.CancelCommand.CanExecute(null)
                    && !vm.ExportCommand.CanExecute(null) && !vm.BrowseCommand.CanExecute(null)
                    && !vm.ClearCommand.CanExecute(null),
                    "folder scanning is cancellable and disables clear and concurrent file operations");
                vm.ClearCommand.Execute(null);
                Assert.IsTrue(vm.IsBusy && vm.Rows.Count == 1 && ReferenceEquals(vm.Rows[0], existingRow)
                    && vm.CancelCommand.CanExecute(null), "disabled clear leaves the scan and existing rows unchanged");
                vm.CancelCommand.Execute(null);
                Assert.IsTrue(vm.IsBusy && !vm.ClearCommand.CanExecute(null), "clear waits for scan cancellation to finish");
                scanner.Release.TrySetResult();
                PumpUntil(() => !vm.IsBusy);
                Assert.AreEqual(Visibility.Hidden, total.Visibility);
                Assert.AreEqual(Visibility.Collapsed, wait.Visibility);
                Assert.IsFalse(wait.IsIndeterminate);
                Assert.AreEqual(TaskbarItemProgressState.None, window.TaskbarItemInfo.ProgressState);
                Assert.IsTrue(vm.Rows.Count == 1 && ReferenceEquals(vm.Rows[0], existingRow)
                    && existingRow.State == RowStatus.Completed && analysis.Calls == 1
                    && !vm.ShowWaitIndicator && !vm.HasError && vm.ClearCommand.CanExecute(null),
                    "cancelled scan adds no results, keeps the existing row and enables clear");
                vm.ClearCommand.Execute(null);
                Assert.IsTrue(vm.Rows.Count == 0 && vm.ShowEmptyState && !vm.ClearCommand.CanExecute(null),
                    "clear after scan cancellation removes existing rows");
            }
            finally { scanner.Release.TrySetResult(); window.Close(); }
        }
        var exporter = new BlockingExporter();
        var exportPicker = new TestPicker { Files = [source], Destination = Path.Combine(Path.GetTempPath(), "FileScope-operation.csv") };
        using (var vm = CreateMainViewModel(new ImmediateAnalysis(), exportPicker, strings, CreateOptions(strings), exporter: exporter))
        {
            vm.BrowseCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 1);
            vm.ExportCommand.Execute(null);
            PumpUntil(() => exporter.Started.Task.IsCompleted);
            Assert.IsTrue(vm.IsBusy && vm.CancelCommand.CanExecute(null) && !vm.AddFolderCommand.CanExecute(null)
                && !vm.ClearCommand.CanExecute(null),
                "CSV writing participates in the same busy/cancel workflow");
            vm.ClearCommand.Execute(null);
            Assert.IsTrue(vm.IsBusy && vm.Rows.Count == 1 && vm.CancelCommand.CanExecute(null),
                "disabled clear neither removes rows nor cancels export");
            vm.CancelCommand.Execute(null);
            exporter.Release.TrySetResult();
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(vm.Rows.Count == 1 && !vm.HasError && vm.ExportCommand.CanExecute(null),
                "cancelled export retains all results and can be retried");
        }
        var intakeAnalysis = new ImmediateAnalysis();
        using var intake = CreateMainViewModel(intakeAnalysis, new EmptyPicker(), strings, CreateOptions(strings));
        FileRowViewModel[] preparedRows = [];
        DispatcherOperation? cancel = null;
        intake.Rows.CollectionChanged += (_, _) => cancel ??= Dispatcher.CurrentDispatcher.InvokeAsync(() =>
        {
            Assert.IsTrue(intake.IsBusy && intake.Rows.Count is > 0 and < 300, "large intake yields while preparing rows");
            preparedRows = intake.Rows.ToArray();
            Assert.IsTrue(!intake.ClearCommand.CanExecute(null) && intake.CancelCommand.CanExecute(null),
                "chunked intake enables cancel and disables clear");
            intake.ClearCommand.Execute(null);
            CollectionAssert.AreEqual(preparedRows, intake.Rows.ToArray());
            intake.CancelCommand.Execute(null);
        }, DispatcherPriority.Input);
        intake.DropFilesCommand.Execute(Enumerable.Range(0, 300).Select(index => source + index).ToArray());
        PumpUntil(() => cancel?.Task.IsCompleted == true);
        cancel!.Task.GetAwaiter().GetResult();
        PumpUntil(() => !intake.IsBusy);
        Assert.IsTrue(intake.Rows.SequenceEqual(preparedRows) && intake.Rows.All(row => row.State == RowStatus.Cancelled)
            && intakeAnalysis.Calls == 0 && !intake.HasError && intake.ClearCommand.CanExecute(null),
            "cancelled intake keeps prepared rows, adds no further rows and starts no analysis");
        intake.ClearCommand.Execute(null);
        Assert.IsTrue(intake.Rows.Count == 0 && !intake.HasError, "clear after intake cancellation leaves no queued rows");
    }

    private sealed class BlockingFolderScanner(bool observeCancellation = true) : IFolderScanner
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public FolderScanResult Scan(string folderPath, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            Release.Task.GetAwaiter().GetResult();
            if (observeCancellation) cancellationToken.ThrowIfCancellationRequested();
            return new FolderScanResult([Path.Combine(folderPath, "new.bin")], [], 0);
        }
    }

    private sealed class BlockingExporter : IResultExporter
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task ExportAsync(string path, ResultExportTable table, ResultExportOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            await Release.Task;
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private static void CheckFileIntake(LocalizationService strings)
    {
        var picker = new TestPicker();
        using var vm = CreateMainViewModel(new ImmediateAnalysis(), picker, strings, CreateOptions(strings));
        var first = Path.Combine(Path.GetTempPath(), "FileScope-intake-a.bin");
        var second = Path.Combine(Path.GetTempPath(), "FileScope-intake-b.bin");
        var third = Path.Combine(Path.GetTempPath(), "FileScope-intake-c.bin");
        var fourth = Path.Combine(Path.GetTempPath(), "FileScope-intake-d.bin");
        var observedAdds = 0;
        NotifyCollectionChangedEventHandler readView = (sender, change) =>
        {
            // Model a bound control reading the view synchronously when an item
            // arrives. These public reads must remain valid during notifications.
            _ = vm.RowsView.Count;
            _ = vm.RowsView.CurrentPosition;
            if (change.Action == NotifyCollectionChangedAction.Add) observedAdds++;
        };
        var viewNotifications = (INotifyCollectionChanged)vm.RowsView;
        viewNotifications.CollectionChanged += readView;
        try
        {
            void AwaitFinished(int count)
            {
                PumpUntil(() => vm.HasError || (!vm.IsBusy && !vm.IsFiltering && vm.Rows.Count == count
                    && vm.Rows.All(r => r.State == RowStatus.Completed)));
                Assert.IsTrue(!vm.HasError, "file intake completes without a view error: " + vm.LastError);
            }

            vm.DropFilesCommand.Execute(new[] { first });
            AwaitFinished(1);
            Assert.IsTrue(vm.RowsView.Count == 1 && observedAdds == 1,
                "single-file drop publishes a readable view");

            vm.DropFilesCommand.Execute(new[] { first, second, second });
            AwaitFinished(2);
            Assert.IsTrue(vm.RowsView.Count == 2 && observedAdds == 2,
                "multi-file drop skips repeated paths without losing new files");

            vm.RowsView.MoveCurrentTo(vm.Rows[0]);
            FilterByText(vm, "FileScope-intake");
            vm.RowsView.SortDescriptions.Add(new SortDescription(
                nameof(FileRowViewModel.FileName), ListSortDirection.Descending));
            picker.Files = [second, third];
            vm.BrowseCommand.Execute(null);
            AwaitFinished(3);
            Assert.IsTrue(vm.RowsView.Count == 3
                && ((FileRowViewModel)vm.RowsView.GetItemAt(0)).FullPath == third,
                "file picker adds files to a filtered, sorted view");

            FilterByText(vm, "no-file-matches-this-filter");
            vm.DropFilesCommand.Execute(new[] { fourth });
            AwaitFinished(4);
            Assert.IsTrue(vm.RowsView.Count == 0 && vm.Rows.Single(r => r.FullPath == fourth).SHA256 == HashValue(ChecksumAlgorithm.SHA256),
                "files hidden by the current filter are still analysed");
            vm.ResetFiltersCommand.Execute(null);
            Assert.IsTrue(vm.RowsView.Count == 4, "resetting filters reveals all processed files");

            vm.ClearCommand.Execute(null);
            vm.DropFilesCommand.Execute(new[] { first });
            AwaitFinished(1);
            Assert.IsTrue(vm.RowsView.Count == 1, "the same file can be dropped again after clear");
        }
        finally { viewNotifications.CollectionChanged -= readView; }
    }

    private static void CheckCatalogIntake(LocalizationService strings)
    {
        var directory = Directory.CreateTempSubdirectory("FileScope-catalog-intake-");
        try
        {
            var missing = Path.Combine(directory.FullName, "missing.CAT");
            var backup = Path.Combine(directory.FullName, "backup.cat.bak");
            var member = Path.Combine(directory.FullName, "member.bin");
            File.WriteAllText(member, "sample");

            var picker = new TestPicker { Files = [missing, backup, member] };
            var store = new MemoryPreferences();
            var service = new FileScope.Core.Services.FileAnalysisService(
                new FileScope.Core.Checksums.StreamChecksumService(new FileScope.Core.Checksums.ChecksumStrategyFactory()),
                new FileScope.Core.Signatures.WindowsAuthenticodeInspector());
            using var vm = CreateMainViewModel(service, picker, strings, new OptionsViewModel(strings, store, new RecordingThemeService()));
            var window = new MainWindow(vm);
            window.Show();
            var check = (CheckBox)window.FindName("InspectCatalogsCheckBox");
            Assert.IsFalse(vm.InspectCatalogs);
            vm.InspectCertificates = false;
            check.IsChecked = true;
            PumpUntil(() => vm.Options.PendingWrites.IsCompleted);
            Assert.IsTrue(vm.CanChooseOnlineRevocation && store.Saved.Analysis!.InspectCatalogs);

            vm.IntakePattern = @"\.bin$";
            vm.BrowseCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 1 && vm.Rows[0].State == RowStatus.Completed);
            var row = vm.Rows.Single();
            Assert.AreEqual(member, row.FullPath);
            Assert.AreEqual(SignatureStatus.NotChecked, row.SignatureState);
            StringAssert.Contains(row.CatalogDetails, missing);
            Assert.DoesNotContain(backup, row.CatalogDetails);
            vm.ClearCommand.Execute(null);
            picker.Files = [member];
            vm.BrowseCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 1 && vm.Rows[0].State == RowStatus.Completed);
            Assert.IsTrue(vm.Rows[0].Result!.Catalogs!.IndexComplete);
            Assert.IsFalse(vm.Rows[0].CatalogDetails.Contains(missing));

            vm.ClearCommand.Execute(null);
            picker.Files = [missing];
            vm.BrowseCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy && vm.ClearCommand.CanExecute(null));
            Assert.IsEmpty(vm.Rows);
            vm.ClearCommand.Execute(null);
            Assert.IsFalse(vm.ClearCommand.CanExecute(null));
            window.Close();
        }
        finally { directory.Delete(true); }
    }

    private static void CheckIntakeFilter(LocalizationService strings)
    {
        strings.SetCulture("en");
        var root = Path.Combine(Path.GetTempPath(), "FileScope-filter-" + Guid.NewGuid().ToString("N"));
        var nested = Path.Combine(root, "excluded.txt");
        Directory.CreateDirectory(nested);
        var child = Path.Combine(nested, "child.DLL");
        File.WriteAllText(child, "fixture");
        File.WriteAllText(Path.Combine(nested, "notes.txt"), "fixture");

        var picker = new TestPicker { Folder = root };
        var analysis = new ImmediateAnalysis();
        var scanner = new RecordingFolderScanner();
        var confirmation = new TestConfirmation { Answer = true };
        using var vm = CreateMainViewModel(analysis, picker, strings, CreateOptions(strings),
            scanner: scanner, confirmation: confirmation);
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };

        try
        {
            window.Show();
            var input = (TextBox)window.FindName("IntakeFilterBox");
            var error = (TextBlock)window.FindName("IntakeFilterErrorText");
            input.SetCurrentValue(TextBox.TextProperty, @"\.exe$");
            DrainDispatcher();
            Assert.IsTrue(vm.IntakePattern == @"\.exe$" && input.IsEnabled && !vm.HasIntakeFilterError,
                "real intake textbox updates its regex immediately");

            var first = Path.Combine(root, "setup.EXE");
            var excluded = Path.Combine(root, "readme.txt");
            picker.Files = [first, excluded];
            vm.BrowseCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(!vm.HasError && vm.Rows.Select(row => row.FullPath).SequenceEqual([first]) && analysis.Calls == 1,
                "file picker excludes nonmatching names before creating rows or analysing them");
            Assert.IsTrue(vm.StatusText.Contains(strings.Format("IntakeExcludedSummary", 1), StringComparison.Ordinal),
                "completed intake reports its excluded candidate count");

            vm.SearchText = "no-visible-result";
            vm.ResetFiltersCommand.Execute(null);
            Assert.IsTrue(vm.IntakePattern == @"\.exe$" && vm.RowsView.Count == 1,
                "resetting result filters leaves the independent intake pattern intact");
            vm.IntakePattern = @"\.dll$";
            Assert.IsTrue(vm.Rows.Count == 1 && vm.Rows[0].FullPath == first && analysis.Calls == 1,
                "editing the intake pattern neither removes nor reanalyses existing rows");

            vm.IntakePattern = "";
            vm.DropFilesCommand.Execute(new[] { excluded });
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(vm.Rows.Count == 2 && vm.Rows.Any(row => row.FullPath == excluded) && analysis.Calls == 2,
                "an excluded path can later be admitted without being mistaken for a duplicate");

            vm.IntakePattern = @"\.dll$";
            vm.ClearCommand.Execute(null);
            Assert.IsTrue(vm.Rows.Count == 0 && vm.IntakePattern == @"\.dll$",
                "clearing results retains the chosen intake pattern for the next batch");
            var beforeFolder = analysis.Calls;
            vm.AddFolderCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(!vm.HasError && vm.Rows.Select(row => row.FullPath).SequenceEqual([child])
                && analysis.Calls == beforeFolder + 1 && scanner.Roots.SequenceEqual([root]),
                "recursive folder intake matches filenames without pruning nonmatching folder names");

            vm.ReanalyseCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(analysis.Calls == beforeFolder + 2
                && !vm.StatusText.Contains(strings.Format("IntakeExcludedSummary", 1), StringComparison.Ordinal),
                "reanalysis does not repeat the previous intake exclusion count");

            var direct = Path.Combine(root, "direct.dll");
            var beforeDrop = analysis.Calls;
            var notes = Path.Combine(nested, "notes.txt");
            foreach (var folders in new[] { new[] { root, nested }, new[] { nested, root } })
            {
                scanner.Directories.Clear();
                vm.DropFilesCommand.Execute(new[] { folders[0], folders[1], direct, excluded, notes, Path.Combine(nested, ".", "notes.txt") });
                PumpUntil(() => !vm.IsBusy);
                CollectionAssert.AreEquivalent(new[] { root, nested }, scanner.Directories);
                Assert.IsTrue(!vm.HasError && vm.Rows.Select(row => row.FullPath).ToHashSet().SetEquals([child, direct])
                    && analysis.Calls == beforeDrop + 1,
                    "each directory is listed once, independent of the selection order");
                Assert.Contains(strings.Format("IntakeExcludedSummary", 2), vm.StatusText,
                    "a file excluded both directly and through a folder counts once");
            }

            vm.IntakePattern = @"\.exe$";
            var existing = vm.Rows.ToArray();
            var calls = analysis.Calls;
            vm.AddFolderCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(vm.Rows.SequenceEqual(existing) && analysis.Calls == calls && !vm.HasError
                && vm.StatusText.StartsWith(strings["IntakeNoMatches"], StringComparison.Ordinal)
                && vm.StatusText.Contains(strings.Format("IntakeExcludedSummary", 2), StringComparison.Ordinal),
                "an entirely excluded folder preserves existing rows and reports no new files");

            vm.IntakePattern = "[";
            DrainDispatcher();
            Assert.IsTrue(vm.HasIntakeFilterError && !vm.CanAddFiles && !vm.BrowseCommand.CanExecute(null)
                && !vm.AddFolderCommand.CanExecute(null) && !vm.DropFilesCommand.CanExecute(new[] { first })
                && vm.ReanalyseCommand.CanExecute(null) && vm.ExportCommand.CanExecute(null),
                "invalid intake regex blocks all addition commands while existing results remain usable");
            var scans = scanner.Roots.Count;
            vm.BrowseCommand.Execute(null);
            vm.AddFolderCommand.Execute(null);
            vm.DropFilesCommand.Execute(new[] { first });
            DrainDispatcher();
            Assert.IsTrue(vm.Rows.SequenceEqual(existing) && analysis.Calls == calls && scanner.Roots.Count == scans,
                "disabled intake commands never silently bypass an invalid regex");

            foreach (var culture in new[] { "de", "zh-Hans", "en" })
            {
                strings.SetCulture(culture);
                DrainDispatcher();
                Assert.IsTrue(error.Visibility == Visibility.Visible && error.Text == strings["IntakeRegexInvalid"]
                    && !string.IsNullOrWhiteSpace(error.ToolTip as string),
                    "existing intake error updates its localized text and retains parse details / " + culture);
            }

            vm.IntakePattern = "";
            DrainDispatcher();
            Assert.IsTrue(!vm.HasIntakeFilterError && error.Visibility == Visibility.Collapsed && vm.CanAddFiles,
                "clearing the invalid pattern removes its error and enables intake again");

            vm.IntakePattern = "^(a+)+$";
            picker.Files = ["a", new string('a', 512) + "!"];
            vm.BrowseCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(vm.Rows.SequenceEqual(existing) && analysis.Calls == calls && !vm.HasError
                && vm.HasIntakeFilterError && vm.IntakeFilterError == strings["IntakeRegexTimeout"]
                && vm.StatusText.StartsWith(strings["IntakeFilterStopped"], StringComparison.Ordinal) && !vm.CanAddFiles,
                "regex timeout stops intake without publishing an earlier match or analysing new files");

            vm.ReanalyseCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(vm.Rows.SequenceEqual(existing) && analysis.Calls == calls + existing.Length && !vm.HasError,
                "an intake regex error does not prevent reanalysis of existing files");
            vm.IntakePattern = "";
            Assert.IsTrue(vm.CanAddFiles && !vm.HasIntakeFilterError,
                "editing a timed-out pattern allows the next intake to proceed");
        }
        finally
        {
            window.Close();
            strings.SetCulture("en");
            Directory.Delete(root, true);
        }
    }

    private static void CheckIntakeFilterDuringScan(LocalizationService strings)
    {
        var scanner = new BlockingFolderScanner();
        var analysis = new ImmediateAnalysis();
        var root = Path.Combine(Path.GetTempPath(), "FileScope-filter-scan");
        using var vm = CreateMainViewModel(analysis, new TestPicker { Folder = root }, strings,
            CreateOptions(strings), scanner: scanner);
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };

        try
        {
            window.Show();
            vm.IntakePattern = @"\.bin$";
            vm.AddFolderCommand.Execute(null);
            PumpUntil(() => scanner.Started.Task.IsCompleted);
            vm.IntakePattern = @"\.exe$";
            Assert.IsTrue(!((TextBox)window.FindName("IntakeFilterBox")).IsEnabled && vm.IntakePattern == @"\.bin$",
                "folder discovery disables the intake field and ignores programmatic filter changes");

            scanner.Release.TrySetResult();
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(vm.Rows.Count == 1 && vm.Rows[0].FileName == "new.bin" && analysis.Calls == 1 && !vm.HasError,
                "discovered filenames use the immutable pattern selected before folder scanning");
        }
        finally
        {
            scanner.Release.TrySetResult();
            window.Close();
        }

        var cancelledScanner = new BlockingFolderScanner(observeCancellation: false);
        using var cancelled = CreateMainViewModel(new ImmediateAnalysis(), new TestPicker { Folder = root }, strings,
            CreateOptions(strings), scanner: cancelledScanner);
        cancelled.IntakePattern = @"\.bin$";
        cancelled.BrowseCommand.Execute(new[] { Path.Combine(root, "old.bin") });
        PumpUntil(() => cancelled.IsIdle);
        var oldRow = cancelled.Rows.Single();
        cancelled.ClearBeforeOpeningFolder = true;
        cancelled.AddFolderCommand.Execute(null);
        PumpUntil(() => cancelledScanner.Started.Task.IsCompleted);
        cancelled.CancelCommand.Execute(null);
        cancelledScanner.Release.TrySetResult();
        PumpUntil(() => !cancelled.IsBusy);
        Assert.AreSame(oldRow, cancelled.Rows.Single());
        Assert.IsTrue(cancelled.CanAddFiles && !cancelled.HasIntakeFilterError && !cancelled.HasError,
            "cancelling a filtered scan discards late filenames and leaves the filter reusable");
    }

    private static void CheckBufferedProgress(LocalizationService strings)
    {
        strings.SetCulture("en");
        var releaseSecondFile = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var analysis = new ControlledProgressAnalysis(releaseSecondFile.Task);
        using var vm = CreateMainViewModel(analysis, new EmptyPicker(), strings, CreateOptions(strings));
        vm.OnlineRevocation = true;
        vm.InspectCatalogs = true;
        vm.SignatureFilterOption = vm.SignatureFilters.Single(option =>
            option.Value.Group is { IsCatalog: false, Status: SignatureStatus.NoEmbeddedSignature });
        vm.RowsView.SortDescriptions.Add(new SortDescription(nameof(FileRowViewModel.FileName), ListSortDirection.Ascending));
        var window = new MainWindow(vm) { Width = 1080, ShowActivated = false, ShowInTaskbar = false };
        var wrongThread = false;
        var notifications = 0;
        var ownerThread = Environment.CurrentManagedThreadId;
        vm.PropertyChanged += (_, args) =>
        {
            wrongThread |= Environment.CurrentManagedThreadId != ownerThread;
            if (args.PropertyName == nameof(MainViewModel.Progress)) notifications++;
        };
        try
        {
            window.Show();
            var grid = (DataGrid)window.FindName("ResultsGrid");
            var filters = (Grid)window.FindName("FiltersPanel");
            var meter = (ProgressBar)window.FindName("OperationProgress");
            var wait = (ProgressBar)window.FindName("OperationWaitIndicator");
            var statusText = (TextBlock)window.FindName("OperationStatusText");
            var currentFile = (TextBlock)window.FindName("OperationFileText");
            window.UpdateLayout();
            Assert.AreEqual(Visibility.Hidden, meter.Visibility);
            Assert.AreEqual(Visibility.Collapsed, wait.Visibility);
            Assert.AreEqual(0d, wait.DesiredSize.Width);
            Assert.AreEqual(TaskbarItemProgressState.None, window.TaskbarItemInfo.ProgressState);
            var idleHeight = meter.DesiredSize.Height;
            Assert.IsGreaterThan(0.0, idleHeight, "The idle progress row reserves its height.");

            var longName = "buffer-b" + new string('x', 200) + ".bin";
            vm.DropFilesCommand.Execute(new[] { Path.Combine(Path.GetTempPath(), longName), Path.Combine(Path.GetTempPath(), "buffer-a.bin") });
            PumpUntil(() => analysis.Started.Task.IsCompleted && vm.Rows[0].State == RowStatus.Running);
            window.UpdateLayout();
            Assert.AreEqual(Visibility.Visible, meter.Visibility);
            Assert.IsFalse(meter.IsIndeterminate);
            Assert.AreEqual(Visibility.Collapsed, wait.Visibility);
            Assert.AreEqual(idleHeight, meter.DesiredSize.Height);
            Assert.IsTrue(!filters.IsEnabled && !grid.CanUserSortColumns && !vm.ResetFiltersCommand.CanExecute(null),
                "filter controls and sorting pause during analysis");
            Assert.IsTrue(vm.StatusText.Contains(strings["OpeningFile"], StringComparison.Ordinal),
                "status identifies file opening before any checksum or inspection begins");
            var resets = 0;
            ((INotifyCollectionChanged)vm.RowsView).CollectionChanged += (_, args) =>
            {
                if (args.Action == NotifyCollectionChangedAction.Reset) resets++;
            };
            vm.SearchText = "ignored while busy";
            vm.StateFilter = vm.StateFilters.Single(option => option.Value == RowStatus.Failed);
            Assert.IsTrue(vm.SearchText.Length == 0 && vm.StateFilter.Value == null, "programmatic filter changes cannot force mid-batch refreshes");
            for (var i = 1; i <= 20000; i++) analysis.Progress!.Report(new AnalysisProgress(AnalysisStage.Reading, i, 40000));
            PumpUntil(() => vm.Progress > 0 && vm.Rows[0].Stage == AnalysisStage.Reading);
            Assert.AreEqual(Visibility.Collapsed, wait.Visibility);
            Assert.AreEqual(TaskbarItemProgressState.Normal, window.TaskbarItemInfo.ProgressState);
            Assert.AreEqual(vm.Progress / 100, window.TaskbarItemInfo.ProgressValue, 0.00001);
            Assert.IsTrue(notifications < 100 && !wrongThread && analysis.WorkerThread != ownerThread,
                "progress bursts coalesce into UI-thread updates while analysis runs off the dispatcher");
            Assert.IsTrue(vm.StatusText.Contains(strings["Reading"], StringComparison.Ordinal) && resets == 0,
                "checksum progress updates without repeatedly rebuilding the active filtered view");
            analysis.Progress!.Report(new AnalysisProgress(AnalysisStage.ReadingMetadata, 40000, 40000));
            PumpUntil(() => vm.Rows[0].Stage == AnalysisStage.ReadingMetadata);
            Assert.IsTrue(vm.StatusText.Contains(strings["ReadingMetadata"], StringComparison.Ordinal), "file properties have their own visible phase");
            analysis.Progress.Report(new AnalysisProgress(AnalysisStage.ReadingPeHeader, 40000, 40000));
            PumpUntil(() => vm.Rows[0].Stage == AnalysisStage.ReadingPeHeader);
            Assert.IsTrue(vm.StatusText.Contains(strings["ReadingPeHeader"], StringComparison.Ordinal), "EXE headers have their own visible phase");
            Assert.AreEqual(Visibility.Collapsed, wait.Visibility);
            var beforeTrust = meter.Value;
            Assert.AreEqual(47.5d, beforeTrust, "The first of two files has reached the existing 95 % inspection milestone.");
            foreach (var stage in new[] { AnalysisStage.CheckingSignature, AnalysisStage.CheckingCatalogs })
            {
                analysis.Progress.Report(new AnalysisProgress(stage, 40000, 40000));
                PumpUntil(() => vm.Rows[0].Stage == stage);
                window.UpdateLayout();
                Assert.AreEqual(Visibility.Visible, wait.Visibility);
                Assert.IsTrue(wait.IsIndeterminate);
                Assert.AreEqual(115d, wait.ActualWidth);
                Assert.AreEqual(8d, wait.ActualHeight);
                var endOfText = statusText.TranslatePoint(new Point(statusText.ActualWidth, 0), window).X;
                var left = wait.TranslatePoint(new Point(), window).X;
                Assert.AreEqual(8d, left - endOfText, 1d, "The activity indicator immediately follows the status text.");
                Assert.IsTrue(currentFile.TranslatePoint(new Point(), window).X >= left + wait.ActualWidth);
                Assert.IsGreaterThan(0d, currentFile.ActualWidth);
                Assert.AreEqual(Visibility.Visible, meter.Visibility);
                Assert.IsFalse(meter.IsIndeterminate);
                Assert.AreEqual(beforeTrust, meter.Value);
                Assert.AreEqual(TaskbarItemProgressState.Normal, window.TaskbarItemInfo.ProgressState);
                Assert.AreEqual(beforeTrust / 100, window.TaskbarItemInfo.ProgressValue, 0.00001);
                var expected = strings[stage == AnalysisStage.CheckingSignature ? "CheckingSignatureOnline" : "CheckingCatalogsOnline"];
                Assert.Contains(expected, vm.StatusText);
                Assert.AreEqual(expected, vm.Rows[0].StateText);
            }
            analysis.Release.SetResult();
            PumpUntil(() => vm.Rows[1].State == RowStatus.Running);
            Assert.AreEqual(AnalysisStage.OpeningFile, vm.Rows[1].Stage);
            Assert.AreEqual(Visibility.Collapsed, wait.Visibility);
            Assert.IsFalse(wait.IsIndeterminate);
            Assert.AreEqual(50d, meter.Value);
            Assert.AreEqual(TaskbarItemProgressState.Normal, window.TaskbarItemInfo.ProgressState);
            Assert.AreEqual(0.5d, window.TaskbarItemInfo.ProgressValue);
            releaseSecondFile.SetResult();
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(vm.Rows.All(row => row.State == RowStatus.Completed) && vm.Progress == 100 && vm.CurrentFile.Length == 0,
                "batch completion flushes all results and final progress immediately");
            Assert.AreEqual(TaskbarItemProgressState.None, window.TaskbarItemInfo.ProgressState);
            Assert.AreEqual(1, resets, "Completion refreshes the filtered view once.");
            Assert.AreEqual(2, vm.RowsView.Count);
            Assert.AreSame(vm.Rows[1], vm.RowsView.GetItemAt(0), "The existing file-name sort resumes.");
            Assert.IsTrue(filters.IsEnabled && grid.CanUserSortColumns, "Completion restores the filter and sort controls.");
            var status = vm.StatusText;
            analysis.Progress.Report(new AnalysisProgress(AnalysisStage.CheckingCatalogs, 40000, 40000));
            DrainDispatcher();
            Assert.AreEqual(Visibility.Hidden, meter.Visibility);
            Assert.AreEqual(Visibility.Collapsed, wait.Visibility);
            Assert.IsFalse(wait.IsIndeterminate);
            Assert.IsTrue(vm.Progress == 100 && vm.StatusText == status && !vm.ShowWaitIndicator,
                "late reports cannot revive a finished batch or its indeterminate indicator");
        }
        finally { analysis.Release.TrySetResult(); releaseSecondFile.TrySetResult(); window.Close(); }
    }

    private sealed class ControlledProgressAnalysis(Task? releaseSecondFile = null) : IFileAnalysisService
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IProgress<AnalysisProgress>? Progress { get; private set; }
        public int WorkerThread { get; private set; }
        public async Task<FileAnalysisResult> AnalyzeAsync(string path, AnalysisOptions options,
            IProgress<AnalysisProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            if (Progress == null)
            {
                Progress = progress;
                WorkerThread = Environment.CurrentManagedThreadId;
                Started.SetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            else if (releaseSecondFile is not null)
            {
                await releaseSecondFile.WaitAsync(cancellationToken);
            }
            return Result(path, options);
        }
    }

    private static void CheckRunSummaries(LocalizationService strings)
    {
        using var vm = CreateMainViewModel(new DiagnosticAnalysis(), new EmptyPicker(), strings, CreateOptions(strings));
        var root = Path.Combine(Path.GetTempPath(), "FileScope-summary-" + Guid.NewGuid().ToString("N"));
        string Input(string name) => Path.Combine(root, name + ".bin");
        Assert.IsTrue(vm.LastRunSummary is null, "no run summary is shown before analysis");
        vm.DropFilesCommand.Execute(new[] { Input("clean"), Input("properties"), Input("failed") });
        PumpUntil(() => !vm.IsBusy);
        Assert.IsTrue(vm.LastRunSummary is { ProcessedFiles: 3, TotalBytes: 6, UnknownSizeFiles: 1 }
            && vm.LastRunSummary.Elapsed >= TimeSpan.Zero, "finished runs count their results and known sizes, including metadata warnings");
        Assert.IsTrue(vm.StatusText.StartsWith(strings.Format("CompletedSummary", 3, 3, 0), StringComparison.Ordinal)
            && vm.StatusText.Contains(" · " + vm.LastRunSummary!.Format(strings), StringComparison.Ordinal)
            && vm.StatusText.EndsWith(" · " + strings.Format("DiagnosticSummary", 2), StringComparison.Ordinal),
            "completion status combines file count, duration, byte total and diagnostic details");
        vm.DropFilesCommand.Execute(new[] { Input("clean"), Input("another") });
        PumpUntil(() => !vm.IsBusy);
        Assert.IsTrue(vm.LastRunSummary is { ProcessedFiles: 1, TotalBytes: 3, UnknownSizeFiles: 0 } && vm.Rows.Count == 4,
            "a later batch counts only newly analyzed files and excludes duplicate paths");
        FilterByText(vm, Input("clean"));
        vm.ReanalyseCommand.Execute(null);
        PumpUntil(() => !vm.IsBusy);
        Assert.IsTrue(vm.LastRunSummary is { ProcessedFiles: 4, TotalBytes: 9, UnknownSizeFiles: 1 },
            "reanalysis summarizes all loaded rows, ignores the view filter and resets earlier totals");
        var previous = vm.LastRunSummary;
        vm.DropFilesCommand.Execute(new[] { Input("clean") });
        PumpUntil(() => !vm.IsBusy);
        Assert.IsTrue(ReferenceEquals(vm.LastRunSummary, previous) && vm.StatusText.StartsWith(strings.Format("DuplicatesSkipped", 4, 4, 1), StringComparison.Ordinal),
            "a duplicate-only intake does not manufacture another analysis run");
        vm.ClearCommand.Execute(null);
        Assert.IsTrue(vm.LastRunSummary is null && vm.StatusText == strings["Cleared"], "clear removes the previous run summary");

        var analysis = new SummaryCancellationAnalysis();
        using var cancelled = CreateMainViewModel(analysis, new EmptyPicker(), strings, CreateOptions(strings));
        cancelled.DropFilesCommand.Execute(new[] { Input("first"), Input("blocked"), Input("not-started") });
        try
        {
            PumpUntil(() => analysis.Started.Task.IsCompleted);
            Assert.IsTrue(cancelled.LastRunSummary is null && cancelled.IsBusy, "running analysis has no finalized summary");
            cancelled.CancelCommand.Execute(null);
        }
        finally { analysis.Release.TrySetResult(); }
        PumpUntil(() => !cancelled.IsBusy);
        Assert.IsTrue(cancelled.LastRunSummary is { ProcessedFiles: 1, TotalBytes: 3, UnknownSizeFiles: 0 }
            && cancelled.Rows.Count(row => row.State == RowStatus.Cancelled) == 2,
            "cancellation summarizes completed results and excludes unfinished files and their bytes");
        Assert.IsTrue(cancelled.StatusText.StartsWith(strings.Format("CancelledSummary", 1, 3, 0), StringComparison.Ordinal)
            && cancelled.StatusText.Contains(" · " + cancelled.LastRunSummary!.Format(strings), StringComparison.Ordinal),
            "cancelled status also reports elapsed time and the partial byte total");
    }

    private static void CheckDiagnostics(LocalizationService strings)
    {
        var analysis = new DiagnosticAnalysis();
        using var vm = CreateMainViewModel(analysis, new EmptyPicker(), strings, CreateOptions(strings));
        var window = new MainWindow(vm);
        try
        {
            window.Measure(new Size(1080, 680));
            window.Arrange(new Rect(0, 0, 1080, 680));
            DrainDispatcher();
            var grid = (DataGrid)window.FindName("ResultsGrid");
            var columns = grid.Columns.ToDictionary(ColumnLayoutBehavior.GetId);
            var diagnostic = columns["Diagnostic"];
            var status = (TextBlock)window.FindName("OperationStatusText");
            Assert.IsTrue(diagnostic.DisplayIndex == columns["Status"].DisplayIndex + 1,
                "default diagnostic position follows analysis status in the real grid");
            Assert.IsTrue(!vm.ShowDiagnosticColumn && vm.DiagnosticRowCount == 0 && diagnostic.Visibility == Visibility.Collapsed,
                "an empty table has no diagnostic column or count");
            var directory = Path.Combine(Path.GetTempPath(), "FileScope-diagnostics-" + Guid.NewGuid().ToString("N"));
            string Input(string name) => Path.Combine(directory, name + ".bin");
            vm.DropFilesCommand.Execute(new[] { Input("clean") });
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(!vm.ShowDiagnosticColumn && diagnostic.Visibility == Visibility.Collapsed
                && vm.StatusText.StartsWith(strings.Format("CompletedSummary", 1, 1, 0), StringComparison.Ordinal),
                "completed results without diagnostics keep the column hidden and show completion status");

            vm.DropFilesCommand.Execute(new[] { Input("properties"), Input("header"), Input("failed"), Input("multi") });
            PumpUntil(() => !vm.IsBusy);
            var metadataRow = vm.Rows.Single(row => row.FullPath == Input("properties"));
            Assert.IsTrue(vm.DiagnosticRowCount == 3 && vm.ShowDiagnosticColumn && diagnostic.Visibility == Visibility.Visible
                && metadataRow.State == RowStatus.Completed,
                "optional metadata diagnostics and file failures reveal the column and count affected rows");
            Assert.IsTrue(vm.StatusText.StartsWith(strings.Format("CompletedSummary", 4, 4, 0), StringComparison.Ordinal)
                && vm.StatusText.EndsWith(" · " + strings.Format("DiagnosticSummary", 3), StringComparison.Ordinal)
                && status.Text == vm.StatusText && status.TextWrapping == TextWrapping.Wrap
                && status.TextTrimming == TextTrimming.None,
                "the bound completion status appends diagnostic details and wraps instead of truncating them");

            var multi = vm.Rows.Single(row => row.HasMultipleSignatures);
            multi.SelectedSignature = multi.Signatures[1];
            DrainDispatcher();
            Assert.IsTrue(vm.DiagnosticRowCount == 4 && multi.Diagnostic.Contains("secondary signature detail", StringComparison.Ordinal),
                "selecting a signature with diagnostic details updates the row count");
            multi.SelectedSignature = multi.Signatures[0];
            DrainDispatcher();
            Assert.IsTrue(vm.DiagnosticRowCount == 3, "selecting a clean signature removes only that row from the diagnostic count");
            FilterByText(vm, Input("clean"));
            DrainDispatcher();
            Assert.IsTrue(vm.RowsView.Count == 1 && vm.DiagnosticRowCount == 3 && diagnostic.Visibility == Visibility.Visible,
                "filtering diagnostic rows out does not hide their column or status hint");
            vm.ResetFiltersCommand.Execute(null);
            vm.InspectCertificates = false;
            DrainDispatcher();
            Assert.IsTrue(diagnostic.Visibility == Visibility.Visible, "diagnostic visibility is independent of enabled analysis options");
            vm.InspectCertificates = true;

            foreach (var language in vm.Options.Languages)
            {
                vm.Options.SelectedLanguage = language;
                DrainDispatcher();
                Assert.IsTrue(status.Text == vm.StatusText && status.Text.EndsWith(" · " + strings.Format("DiagnosticSummary", 3), StringComparison.Ordinal)
                    && !status.Text.Contains("[DiagnosticSummary]", StringComparison.Ordinal),
                    "diagnostic status follows the selected language / " + language.CultureName);
            }
            vm.Options.SelectedColumn = vm.Options.Columns.Single(column => column.Id == "Diagnostic");
            vm.Options.MoveLastCommand.Execute(null);
            DrainDispatcher();
            var selectedPosition = diagnostic.DisplayIndex;
            Assert.IsTrue(selectedPosition == grid.Columns.Count - 1, "diagnostics can still be moved to a custom position");
            analysis.IncludeDiagnostics = false;
            vm.ReanalyseCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(vm.DiagnosticRowCount == 0 && !vm.ShowDiagnosticColumn && diagnostic.Visibility == Visibility.Collapsed
                && vm.StatusText.StartsWith(strings.Format("CompletedSummary", 5, 5, 0), StringComparison.Ordinal),
                "a clean reanalysis removes stale diagnostics, hides the column and removes the status hint");
            analysis.IncludeDiagnostics = true;
            vm.ReanalyseCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(vm.DiagnosticRowCount == 3 && diagnostic.Visibility == Visibility.Visible
                && diagnostic.DisplayIndex == selectedPosition,
                "new diagnostics restore visibility without overwriting a custom column position");
            vm.Options.ResetOrderCommand.Execute(null);
            DrainDispatcher();
            Assert.IsTrue(diagnostic.DisplayIndex == columns["Status"].DisplayIndex + 1,
                "reset restores the new default diagnostic position");
            vm.ClearCommand.Execute(null);
            DrainDispatcher();
            Assert.IsTrue(vm.DiagnosticRowCount == 0 && diagnostic.Visibility == Visibility.Collapsed
                && vm.StatusText == strings["Cleared"], "clear removes both diagnostics and the status hint");
            metadataRow.Complete(Result(metadataRow.FullPath, new AnalysisOptions([ChecksumAlgorithm.SHA256], false)) with
            {
                Properties = new(null, "late metadata diagnostic")
            });
            Assert.IsTrue(vm.DiagnosticRowCount == 0, "cleared rows no longer contribute diagnostic notifications");
            vm.DropFilesCommand.Execute(new[] { Input("failed") });
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(vm.DiagnosticRowCount == 1 && diagnostic.Visibility == Visibility.Visible,
                "a new failed row after clear makes diagnostics visible again");
        }
        finally { window.Close(); strings.SetCulture("en"); }
    }

    private static void CheckMultipleSignatures(LocalizationService strings)
    {
        var analysis = new MultipleSignatureAnalysis();
        using var vm = CreateMainViewModel(analysis, new EmptyPicker(), strings, CreateOptions(strings));
        var window = new MainWindow(vm);
        try
        {
            window.Measure(new Size(1440, 900));
            window.Arrange(new Rect(0, 0, 1440, 900));
            DrainDispatcher();
            var grid = (DataGrid)window.FindName("ResultsGrid");
            var column = (DataGridTemplateColumn)grid.Columns.Single(c => ColumnLayoutBehavior.GetId(c) == "SignatureChoice");
            vm.DropFilesCommand.Execute(new[] { Path.Combine(Path.GetTempPath(), "single.exe") });
            PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 1);
            Assert.IsTrue(!vm.ShowSignatureSelectorColumn && column.Visibility == Visibility.Collapsed,
                "selector column stays hidden for single signatures");
            vm.DropFilesCommand.Execute(new[] { Path.Combine(Path.GetTempPath(), "multi.exe") });
            PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 2);
            Assert.IsTrue(vm.ShowSignatureSelectorColumn && column.Visibility == Visibility.Visible,
                "one multiply signed file reveals the bound selector column");
            var row = vm.Rows.Single(r => r.HasMultipleSignatures);
            var calls = analysis.Calls;
            // Instantiate the real cell template even when this column is scrolled out.
            var combo = (ComboBox)column.CellTemplate.LoadContent();
            combo.DataContext = row;
            DrainDispatcher();
            Assert.IsTrue(combo.Items.Count == 2 && combo.SelectedItem == row.Signatures[0] && combo.IsEnabled,
                "real dropdown binds the signature list and primary selection");
            vm.SignatureFilterOption = vm.SignatureFilters.Single(f => f.Value == SignatureFilter.Valid);
            combo.SelectedItem = row.Signatures[1];
            DrainDispatcher();
            Assert.IsTrue(row.SelectedSignature == row.Signatures[1] && row.Publisher == "Second publisher"
                && row.SignatureState == SignatureStatus.Untrusted && analysis.Calls == calls,
                "dropdown changes selected metadata without reanalysis");
            Assert.IsTrue(vm.RowsView.Count == 1 && vm.ShowSignatureSelectorColumn,
                "selection refreshes the signature filter; a hidden multi-signature row keeps the column available");
            vm.SignatureFilterOption = vm.SignatureFilters.Single(f => f.Value == SignatureFilter.ExceptValid);
            Assert.IsTrue(vm.RowsView.Count == 1 && vm.RowsView.Contains(row), "except-valid includes the selected untrusted signature");
            combo.SelectedItem = row.Signatures[0];
            DrainDispatcher();
            Assert.IsTrue(vm.RowsView.Count == 0, "selecting a valid signature removes the row from except-valid");
            combo.SelectedItem = row.Signatures[1];
            DrainDispatcher();
            Assert.IsTrue(vm.RowsView.Count == 1 && analysis.Calls == calls, "selecting a warning restores the row without reanalysis");
            vm.ResetFiltersCommand.Execute(null);
            FilterByText(vm, "Second publisher");
            Assert.IsTrue(vm.RowsView.Count == 1, "search sees the selected certificate");
            combo.SelectedItem = row.Signatures[0];
            PumpUntil(() => !vm.IsFiltering);
            Assert.IsTrue(vm.RowsView.Count == 0, "search refreshes after dropdown selection");
            vm.ResetFiltersCommand.Execute(null);
            combo.DataContext = vm.Rows.Single(r => !r.HasMultipleSignatures);
            DrainDispatcher();
            Assert.IsTrue(!combo.IsEnabled && combo.Items.Count == 1, "single-signature rows have a disabled single choice");
            foreach (var enabled in new[] { false, true })
            {
                vm.InspectCertificates = enabled;
                DrainDispatcher();
                Assert.IsTrue(column.Visibility == (enabled ? Visibility.Visible : Visibility.Collapsed),
                    "signature selector also follows the inspection checkbox");
            }
            analysis.Multiple = false;
            vm.ReanalyseCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            Assert.IsTrue(!vm.ShowSignatureSelectorColumn && column.Visibility == Visibility.Collapsed,
                "reanalysis drops obsolete multiple-signature state");
            vm.ClearCommand.Execute(null);
            Assert.IsTrue(!vm.ShowSignatureSelectorColumn && vm.Rows.Count == 0, "clear hides the selector again");
        }
        finally { window.Close(); }
    }

    private static void CheckExceptValidFilter(LocalizationService strings)
    {
        using var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, CreateOptions(strings));
        foreach (var status in Enum.GetValues<SignatureStatus>())
        {
            var row = new FileRowViewModel(Path.Combine(Path.GetTempPath(), status + ".exe"), strings);
            row.Complete(new FileAnalysisResult(row.FullPath, 0, null, new Dictionary<ChecksumAlgorithm, string>(),
                new SignatureResult(status, RevocationMode.OfflineCache)));
            vm.Rows.Add(row);
        }
        vm.SignatureFilterOption = vm.SignatureFilters.Single(filter => filter.Value == SignatureFilter.ExceptValid);
        Assert.IsTrue(vm.RowsView.Count == Enum.GetValues<SignatureStatus>().Length - 1
            && vm.RowsView.Cast<FileRowViewModel>().All(row => row.SignatureState != SignatureStatus.Valid),
            "except-valid excludes only valid and includes unsigned, unchecked, unsupported and failed signatures");
        FilterByText(vm, nameof(SignatureStatus.CheckFailed));
        Assert.IsTrue(vm.RowsView.Count == 1, "except-valid combines with text search");
        FilterByText(vm, "");
        vm.SignatureFilterOption = vm.SignatureFilters.Single(filter => filter.Value == SignatureFilter.Attention);
        Assert.IsTrue(vm.RowsView.Count == Enum.GetValues<SignatureStatus>().Length - 3,
            "existing attention filter continues to omit unsigned and unchecked files");
    }

    private static void CheckWindowPersistence(LocalizationService strings)
    {
        foreach (var maximize in new[] { false, true })
        {
            var store = new MemoryPreferences();
            var options = new OptionsViewModel(strings, store, new RecordingThemeService());
            using var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, options);
            var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
            var closed = false;
            var area = SystemParameters.WorkArea;
            Assert.IsTrue(Math.Abs(window.Left + window.Width / 2 - (area.Left + area.Width / 2)) < 1
                && Math.Abs(window.Top + window.Height / 2 - (area.Top + area.Height / 2)) < 1,
                "normal window starts centered on the primary work area");
            try
            {
                window.Show();
                DrainDispatcher();
                var width = Math.Min(1234, area.Width);
                var height = Math.Min(789, area.Height);
                window.Width = width;
                window.Height = height;
                DrainDispatcher();
                if (maximize) window.WindowState = WindowState.Maximized;
                DrainDispatcher();
                window.WindowState = WindowState.Minimized;
                DrainDispatcher();
                window.Close();
                PumpUntil(() => !window.IsVisible);
                closed = true;
                Assert.IsTrue(store.Saved.Window is { } saved && saved.Maximized == maximize
                    && Math.Abs(saved.Width - width) < 2 && Math.Abs(saved.Height - height) < 2,
                    "closing minimized preserves normal bounds and last non-minimized state / " + maximize);
                using var nextVm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings,
                    new OptionsViewModel(strings, store, new RecordingThemeService()));
                var next = new MainWindow(nextVm);
                try
                {
                    Assert.IsTrue(next.WindowState == (maximize ? WindowState.Maximized : WindowState.Normal)
                        && Math.Abs(next.Width - width) < 2 && Math.Abs(next.Height - height) < 2,
                        "next window restores saved dimensions and maximized state / " + maximize);
                }
                finally { next.Close(); }
            }
            finally { if (!closed) window.Close(); }
        }
    }

    private static void CheckOptionsWindowPersistence(LocalizationService strings)
    {
        foreach (var maximize in new[] { false, true })
        foreach (var minimize in new[] { false, true })
        {
            var store = new MemoryPreferences();
            using var options = new OptionsViewModel(strings, store, new RecordingThemeService());
            var main = new WindowPreferences(1200, 800, false);
            options.SaveWindowPreferences(main);
            var window = new OptionsWindow(options) { ShowActivated = false };
            var closed = false;
            var area = SystemParameters.WorkArea;
            var width = Math.Min(900, area.Width);
            var height = Math.Min(850, area.Height);
            try
            {
                window.Show();
                DrainDispatcher();
                window.Width = width;
                window.Height = height;
                DrainDispatcher();
                if (maximize) window.WindowState = WindowState.Maximized;
                DrainDispatcher();
                if (minimize) window.WindowState = WindowState.Minimized;
                DrainDispatcher();
                window.Close();
                PumpUntil(() => options.PendingWrites.IsCompleted);
                closed = true;
                Assert.IsTrue(store.Saved.OptionsWindow is { } saved && saved.Maximized == maximize
                    && Math.Abs(saved.Width - width) < 2 && Math.Abs(saved.Height - height) < 2
                    && store.Saved.Window == main,
                    "options close preserves normal dimensions and independent state / " + maximize + "/" + minimize);
                using var reopened = new OptionsViewModel(strings, store, new RecordingThemeService());
                // WPF requires activation when the initial window state is maximized.
                var next = new OptionsWindow(reopened);
                try
                {
                    Assert.IsTrue(next.WindowState == (maximize ? WindowState.Maximized : WindowState.Normal)
                        && Math.Abs(next.Width - width) < 2 && Math.Abs(next.Height - height) < 2
                        && next.WindowStartupLocation == WindowStartupLocation.CenterOwner,
                        "reopened options restore size/state and keep CenterOwner / " + maximize + "/" + minimize);
                    next.Show();
                    DrainDispatcher();
                    next.WindowState = WindowState.Normal;
                    DrainDispatcher();
                    Assert.IsTrue(Math.Abs(next.ActualWidth - width) < 2 && Math.Abs(next.ActualHeight - height) < 2,
                        "restoring maximized options recovers the saved normal size");
                }
                finally { next.Close(); }
            }
            finally { if (!closed) window.Close(); }
        }
    }

    private static void CheckCancelOptions(Application app, LocalizationService strings)
    {
        var store = new MemoryPreferences();
        var themes = new RecordingThemeService();
        var options = new OptionsViewModel(strings, store, themes);
        using var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, options);
        var main = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };

        try
        {
            main.Show();
            DrainDispatcher();
            var grid = (DataGrid)main.FindName("ResultsGrid");
            var column = grid.Columns.Single(value => ColumnLayoutBehavior.GetId(value) == "Name");
            column.Width = new DataGridLength(274);
            var peer = new ButtonAutomationPeer((Button)main.FindName("OptionsButton"));
            var invoke = (IInvokeProvider)peer.GetPattern(PatternInterface.Invoke);

            foreach (var useCancelButton in new[] { true, false })
            {
                var closed = false;
                var previewApplied = false;
                app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    var dialog = app.Windows.OfType<OptionsWindow>().SingleOrDefault(window => window.IsVisible);
                    if (dialog == null) return;
                    try
                    {
                        var selector = OptionsHeaderChecks.From(dialog).ThemeSelector;
                        selector.SelectedItem = options.Themes.Single(theme => theme.Value == AppTheme.Dark);
                        options.FitColumnsCommand.Execute(null);
                        DrainDispatcher();
                        previewApplied = themes.CurrentTheme == AppTheme.Dark && column.Width.IsAuto;
                        if (useCancelButton) new OptionsFooterChecks(dialog).Cancel.Command.Execute(null);
                    }
                    finally
                    {
                        if (dialog.IsVisible) dialog.Close();
                        closed = true;
                    }
                }));

                invoke.Invoke();
                PumpUntil(() => closed);
                Assert.IsTrue(previewApplied);
                Assert.AreEqual(AppTheme.Light, themes.CurrentTheme);
                Assert.IsTrue(column.Width.IsAbsolute);
                Assert.AreEqual(274d, column.Width.Value);
                Assert.AreEqual("Light", store.Saved.Theme);
            }
        }
        finally { main.Close(); }
    }

    private static void CheckOptionsFooter(LocalizationService strings)
    {
        var store = new MemoryPreferences();
        using var options = new OptionsViewModel(strings, store, new RecordingThemeService());

        foreach (var minimum in new[] { false, true })
        foreach (var culture in strings.Languages)
        {
            strings.SetCulture(culture.CultureName);
            var window = new OptionsWindow(options) { ShowActivated = false };
            if (minimum) { window.Width = window.MinWidth; window.Height = window.MinHeight; }
            try
            {
                window.Show();
                var footer = new OptionsFooterChecks(window);
                Assert.AreEqual(Visibility.Collapsed, footer.Error.Visibility);

                options.PathAutoWidth = !options.PathAutoWidth;
                store.FailSave = true;
                footer.SaveAndWait();
                DrainDispatcher();
                window.UpdateLayout();

                Assert.IsTrue(window.IsVisible && footer.Error.IsVisible);
                Assert.AreEqual(strings["SettingsSaveError"], footer.Error.Text);
                footer.CheckLayout(strings);

                store.FailSave = false;
                footer.SaveAndWait();
                Assert.IsFalse(window.IsVisible || options.HasSettingsError);
                Assert.AreEqual(options.PathAutoWidth, store.Saved.PathAutoWidth);
            }
            finally
            {
                store.FailSave = false;
                if (window.IsVisible) window.Close();
            }
        }
    }

    private static void CheckInitialFrozenColumns(LocalizationService strings, int frozenCount)
    {
        using var options = CreateOptions(strings);
        // Reproduce XAML construction: set the count on an empty grid, then
        // add columns and attach the view model before any layout pass.
        var grid = new DataGrid { AutoGenerateColumns = false, FrozenColumnCount = frozenCount };
        foreach (var id in new[] { "Name", "Status", "Path" })
        {
            var column = new DataGridTextColumn();
            ColumnLayoutBehavior.SetId(column, id);
            grid.Columns.Add(column);
        }

        void CheckFrozen(string[] order, string stage)
        {
            var displayed = grid.Columns.OrderBy(column => column.DisplayIndex).ToArray();
            Assert.IsTrue(grid.FrozenColumnCount == frozenCount
                && displayed.Select(ColumnLayoutBehavior.GetId).SequenceEqual(order)
                && displayed.Select(column => column.IsFrozen)
                    .SequenceEqual(Enumerable.Range(0, order.Length).Select(index => index < frozenCount)),
                $"column ordering preserves the requested frozen prefix / {stage} / {frozenCount}");
        }

        try
        {
            ColumnLayoutBehavior.SetOptions(grid, options);
            CheckFrozen(["Name", "Status", "Path"], "before first measure");

            options.SetColumnOrder(["Path", "Name", "Status"]);
            CheckFrozen(["Path", "Name", "Status"], "move across frozen boundary");

            options.ResetOrderCommand.Execute(null);
            CheckFrozen(["Name", "Status", "Path"], "reset order");
        }
        finally { ColumnLayoutBehavior.SetOptions(grid, null); }
    }

    private static void CheckHorizontalScrolling(LocalizationService strings)
    {
        using var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, CreateOptions(strings));
        foreach (var option in vm.ChecksumOptions) option.IsSelected = true;
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
        var trace = PresentationTraceSources.DataBindingSource;
        var previousLevel = trace.Switch.Level;
        using var messages = new StringWriter();
        using var listener = new TextWriterTraceListener(messages);
        trace.Switch.Level = SourceLevels.Error;
        trace.Listeners.Add(listener);
        try
        {
            // Showing the window exercises the production Loaded handler and the
            // actual Fluent template, including its collapsed select-all button.
            window.Show();
            DrainDispatcher();
            var grid = (DataGrid)window.FindName("ResultsGrid");
            var viewer = (ScrollViewer)grid.Template.FindName("DG_ScrollViewer", grid);
            var button = VisualChildren<Button>(grid).Single(b =>
                b.Command == DataGrid.SelectAllCommand && ReferenceEquals(b.TemplatedParent, viewer));
            var binding = BindingOperations.GetBinding(button, FrameworkElement.WidthProperty)!;
            Assert.IsTrue(binding.Converter is not null && ReferenceEquals(binding.Source, grid)
                && binding.Mode == BindingMode.OneWay && binding.Path.Path == nameof(DataGrid.CellsPanelHorizontalOffset),
                "native select-all width uses a one-way nonnegative offset binding");
            Assert.IsTrue(button.Visibility == Visibility.Collapsed, "hidden row headers still have a safely bound corner button");
            var expression = BindingOperations.GetBindingExpression(button, FrameworkElement.WidthProperty);
            DataGridScrollFix.Apply(grid);
            Assert.IsTrue(ReferenceEquals(expression, BindingOperations.GetBindingExpression(button, FrameworkElement.WidthProperty)),
                "repeated initialization leaves the existing corrected binding intact");

            // Feed reported values through a real Width binding: a converter
            // unit call alone would not catch WPF rejecting its result.
            var source = new OffsetProbe();
            var probe = new Button();
            probe.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(OffsetProbe.Value))
            { Source = source, Mode = BindingMode.OneWay, Converter = binding.Converter });
            foreach (var value in new[] { -0.324324324324607, -0.007112375532415172, -4.547473508864641E-13,
                -100d, 0d, 42.75, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            {
                source.Value = value;
                DrainDispatcher();
                var expected = double.IsFinite(value) && value > 0 ? value : 0;
                Assert.IsTrue(probe.Width == expected
                    && !BindingOperations.GetBindingExpression(probe, FrameworkElement.WidthProperty)!.HasError,
                    "Width binding accepts normalized offset / " + value);
            }

            vm.DropFilesCommand.Execute(new[] { Path.Combine(Path.GetTempPath(), "scroll-test-a.bin"),
                Path.Combine(Path.GetTempPath(), "scroll-test-b.bin") });
            PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 2);
            var template = grid.Template;
            Assert.IsTrue(viewer.ScrollableWidth > 0, "scroll fixture has horizontal overflow");
            foreach (var offset in new[] { 0d, 0.1, 0.324324324324607, 100.75, 543.125, 10000d, 17.3, 0d })
            {
                viewer.ScrollToHorizontalOffset(offset);
                grid.UpdateLayout();
                DrainDispatcher();
                Assert.IsTrue(double.IsFinite(button.Width) && button.Width >= 0
                    && !BindingOperations.GetBindingExpression(button, FrameworkElement.WidthProperty)!.HasError,
                    "native corner width stays valid after horizontal scrolling / " + offset);
            }
            // Keep failures separate: the former combined assertion hid which
            // layout setting had changed on the affected Windows installation.
            Assert.IsTrue(ReferenceEquals(template, grid.Template), "scroll fix preserves the native template");
            Assert.IsTrue(grid.FrozenColumnCount == 2,
                $"scroll fix preserves frozen columns (expected 2; actual {grid.FrozenColumnCount})");
            Assert.IsTrue(grid.EnableRowVirtualization, "scroll fix preserves row virtualization");
            Assert.IsTrue(grid.EnableColumnVirtualization, "scroll fix preserves column virtualization");

            var nonAutoColumns = grid.Columns.Where(column => !column.Width.IsAuto)
                .Select(column => $"{ColumnLayoutBehavior.GetId(column)}={column.Width.UnitType}/{column.Width.Value}")
                .ToArray();
            Assert.IsTrue(nonAutoColumns.Length == 0,
                "scroll fix preserves automatic widths (PathAutoWidth=" + vm.Options.PathAutoWidth
                + "; non-auto columns: " + (nonAutoColumns.Length == 0 ? "none" : string.Join(", ", nonAutoColumns)) + ")");
            trace.Flush();
            Assert.IsTrue(!messages.ToString().Contains(nameof(DataGrid.CellsPanelHorizontalOffset), StringComparison.Ordinal),
                "horizontal scrolling produces no CellsPanelHorizontalOffset binding errors");
        }
        finally
        {
            trace.Listeners.Remove(listener);
            trace.Switch.Level = previousLevel;
            window.Close();
        }
    }

    private static void CheckTemplateCellBindings(LocalizationService strings)
    {
        using var vm = CreateMainViewModel(new MultipleSignatureAnalysis(), new EmptyPicker(), strings, CreateOptions(strings));
        vm.InspectCertificates = true;
        vm.InspectCatalogs = true;
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
        var trace = PresentationTraceSources.DataBindingSource;
        var previousLevel = trace.Switch.Level;
        using var messages = new StringWriter();
        using var listener = new TextWriterTraceListener(messages);
        trace.Switch.Level = SourceLevels.Error;
        trace.Listeners.Add(listener);
        try
        {
            window.Show();
            var root = Path.Combine(Path.GetTempPath(), "FileScope-template-bindings");
            vm.DropFilesCommand.Execute(new[] { Path.Combine(root, "multi.exe"), Path.Combine(root, "single.exe") });
            PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 2);
            var grid = (DataGrid)window.FindName("ResultsGrid");
            var first = vm.Rows.Single(row => row.FileName == "multi.exe");
            var second = vm.Rows.Single(row => row.FileName == "single.exe");
            var columns = grid.Columns.OfType<DataGridTemplateColumn>().ToArray();
            Assert.IsTrue(columns.Length == 5 && columns.All(column => column is CellBoundTemplateColumn),
                "all five production template columns use cell-bound presenters");

            // Call the framework's generation hook without attaching its result.
            // This deliberately separates creation from attachment; a regular
            // rendered-cell test would hide the missing-parent binding failure.
            var generate = typeof(CellBoundTemplateColumn).GetMethod("GenerateElement", BindingFlags.Instance | BindingFlags.NonPublic)!;
            foreach (var column in columns)
            {
                var id = ColumnLayoutBehavior.GetId(column);
                var cell = new DataGridCell { DataContext = first };
                var presenter = (ContentPresenter)generate.Invoke(column, new object[] { cell, first })!;
                DrainDispatcher();
                var binding = BindingOperations.GetBindingExpression(presenter, ContentPresenter.ContentProperty)!;
                Assert.IsTrue(VisualTreeHelper.GetParent(presenter) is null && ReferenceEquals(presenter.Content, first) && !binding.HasError,
                    "an unattached template presenter resolves its row without a parent / " + id);
                cell.DataContext = second;
                DrainDispatcher();
                Assert.IsTrue(ReferenceEquals(presenter.Content, second) && !binding.HasError,
                    "the same presenter follows a recycled cell's new row / " + id);
                cell.DataContext = null;
                DrainDispatcher();
                var cleared = presenter.Content is null && !binding.HasError;
                cell.DataContext = first;
                DrainDispatcher();
                Assert.IsTrue(cleared && ReferenceEquals(presenter.Content, first) && !binding.HasError,
                    "a null cell context clears the presenter and later recovers / " + id);
                Assert.IsTrue(DisplaysRow(column, first), "the realized template displays the correct row / " + id);
                BindingOperations.ClearBinding(presenter, ContentPresenter.ContentProperty);
            }

            var editing = typeof(CellBoundTemplateColumn).GetMethod("GenerateEditingElement", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var editingCell = new DataGridCell { DataContext = first };
            var editingPresenter = (ContentPresenter)editing.Invoke(columns[0], new object[] { editingCell, first })!;
            DrainDispatcher();
            Assert.IsTrue(ReferenceEquals(editingPresenter.Content, first)
                && ReferenceEquals(editingPresenter.ContentTemplate, columns[0].CellTemplate),
                "editing generation preserves the base column's fallback to the display template");
            BindingOperations.ClearBinding(editingPresenter, ContentPresenter.ContentProperty);

            FilterByText(vm, "no-matching-template-row");
            DrainDispatcher();
            Assert.IsTrue(grid.Items.Count == 0, "filtering can detach all template cells");
            vm.InspectCertificates = false;
            DrainDispatcher();
            FilterByText(vm, "");
            vm.InspectCertificates = true;
            DrainDispatcher();
            Assert.IsTrue(columns.All(column => DisplaysRow(column, second)) && columns.All(column => DisplaysRow(column, first)),
                "restored rows and signature columns display the right data after filtering and visibility changes");
            window.Close();
            DrainDispatcher();
            trace.Flush();
            Assert.IsTrue(messages.ToString().Length == 0,
                "template creation, row reuse, filtering and window closure produce no binding errors: " + messages);

            bool DisplaysRow(DataGridTemplateColumn column, FileRowViewModel row)
            {
                grid.ScrollIntoView(row, column);
                grid.UpdateLayout();
                DrainDispatcher();
                if (column.GetCellContent(row) is not ContentPresenter content || !ReferenceEquals(content.Content, row)) return false;
                return ColumnLayoutBehavior.GetId(column) switch
                {
                    "Name" => VisualChildren<TextBlock>(content).Any(text => text.Text == row.FileName)
                        && Equals(VisualChildren<SearchIndicator>(content).Single().Hit, row.MatchHint),
                    "Status" => VisualChildren<StatusBadge>(content).Any(badge =>
                        ReferenceEquals(badge.DataContext, row) && badge.Text == row.StateText),
                    "Signature" => VisualChildren<StatusBadge>(content).Any(badge =>
                        ReferenceEquals(badge.DataContext, row) && badge.Text == row.SignatureText),
                    "Catalog" => VisualChildren<StatusBadge>(content).Select(badge => new SignatureBadgeItem(badge.Text, badge.Tone))
                        .SequenceEqual(row.CatalogBadges),
                    "SignatureChoice" => VisualChildren<ComboBox>(content).Any(box =>
                        ReferenceEquals(box.ItemsSource, row.Signatures) && ReferenceEquals(box.SelectedItem, row.SelectedSignature)),
                    _ => false
                };
            }
        }
        finally
        {
            window.Close();
            trace.Listeners.Remove(listener);
            trace.Switch.Level = previousLevel;
        }
    }

    private static void CheckScrollBarSizing()
    {
        var viewer = new ScrollViewer
        {
            Content = new Border { Width = 1200, Height = 1200 },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
            VerticalScrollBarVisibility = ScrollBarVisibility.Visible
        };
        var window = new Window { Content = viewer, Width = 420, Height = 300, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            DrainDispatcher();
            var vertical = (ScrollBar)viewer.Template.FindName("PART_VerticalScrollBar", viewer);
            var horizontal = (ScrollBar)viewer.Template.FindName("PART_HorizontalScrollBar", viewer);
            var verticalBounds = vertical.TransformToAncestor(viewer).TransformBounds(new Rect(vertical.RenderSize));
            var horizontalBounds = horizontal.TransformToAncestor(viewer).TransformBounds(new Rect(horizontal.RenderSize));
            Assert.IsTrue(verticalBounds.Width >= 24 && horizontalBounds.Height >= 24,
                "real scrollbars reserve at least 24 DIPs of rendered width/height");
            foreach (var bar in new[] { vertical, horizontal })
            {
                var track = (Track)bar.Template.FindName("PART_Track", bar);
                var thumb = track.Thumb;
                var bounds = thumb.TransformToAncestor(viewer).TransformBounds(new Rect(thumb.RenderSize));
                var thickness = bar.Orientation == Orientation.Vertical ? bounds.Width : bounds.Height;
                Assert.IsTrue(thickness >= 8, "native thumb has a doubled visible and clickable cross-section / " + bar.Orientation);
                var point = thumb.TranslatePoint(new Point(thumb.ActualWidth / 2, thumb.ActualHeight / 2), viewer);
                var hit = viewer.InputHitTest(point) as DependencyObject;
                while (hit is not null and not Thumb) { hit = VisualTreeHelper.GetParent(hit); }
                Assert.IsTrue(ReferenceEquals(hit, thumb),
                    $"scaled thumb remains reachable by mouse hit-testing / {bar.Orientation} (hit: {hit?.GetType().Name ?? "none"})");
            }
            ScrollBar.LineDownCommand.Execute(null, vertical);
            ScrollBar.LineRightCommand.Execute(null, horizontal);
            DrainDispatcher();
            Assert.IsTrue(viewer.VerticalOffset > 0 && viewer.HorizontalOffset > 0,
                "both native scrollbars retain functional scroll commands after scaling");
        }
        finally { window.Close(); }
    }

    private sealed class OffsetProbe : DependencyObject
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
            nameof(Value), typeof(double), typeof(OffsetProbe), new PropertyMetadata(0d));
        public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    }

    private static void CheckPresentation(MainWindow window, MainViewModel vm, ImmediateAnalysis analysis)
    {
        var grid = (DataGrid)window.FindName("ResultsGrid");
        var columns = grid.Columns.ToDictionary(ColumnLayoutBehavior.GetId);
        var results = vm.Rows.Select(row => row.Result).ToArray();
        var analysisCalls = analysis.Calls;
        string[] certificateColumns = ["SigningTime", "Signature", "Publisher", "Subject", "Issuer", "Serial",
            "ValidFrom", "ValidUntil", "CertSha1", "CertSha256", "CertAlgorithm", "NativeCode"];
        foreach (var option in vm.ChecksumOptions)
        {
            var column = columns[option.Algorithm.ToString()];
            Assert.IsTrue(column.Visibility == (option.IsSelected ? Visibility.Visible : Visibility.Collapsed),
                $"initial column visibility / {option.Label}");
            foreach (var selected in new[] { true, false, true })
            {
                option.IsSelected = selected;
                DrainDispatcher();
                Assert.IsTrue(column.Visibility == (selected ? Visibility.Visible : Visibility.Collapsed),
                    $"bound column responds to checkbox / {option.Label} / {selected}");
            }
        }
        foreach (var enabled in new[] { false, true, false })
        {
            vm.InspectCertificates = enabled;
            DrainDispatcher();
            Assert.IsTrue(certificateColumns.All(path => columns[path].Visibility ==
                (enabled ? Visibility.Visible : Visibility.Collapsed)), "certificate columns toggle together");
            Assert.IsTrue(vm.CanChooseOnlineRevocation == enabled, "revocation enablement follows certificate option");
            string[] stringArray = ["Name", "Size", "Modified", "Path"];
            Assert.IsTrue(stringArray.All(path => columns[path].Visibility == Visibility.Visible), "file metadata stays visible");
            Assert.IsTrue(columns["Diagnostic"].Visibility == (vm.ShowDiagnosticColumn ? Visibility.Visible : Visibility.Collapsed),
                "diagnostic visibility depends on row content, independently of certificate options");
        }
        foreach (var option in vm.ChecksumOptions) option.IsSelected = option.Algorithm == ChecksumAlgorithm.SHA256;
        vm.InspectCertificates = true;

        void LayoutGrid()
        {
            grid.ApplyTemplate();
            grid.Measure(new Size(1280, 480));
            grid.Arrange(new Rect(0, 0, 1280, 480));
            grid.UpdateLayout();
            DrainDispatcher();
        }
        void CheckOrder() => Assert.IsTrue(grid.Columns.OrderBy(column => column.DisplayIndex).Select(ColumnLayoutBehavior.GetId)
            .SequenceEqual(vm.Options.Columns.Select(column => column.Id)), "grid follows the complete options order");
        DrainDispatcher();
        CheckOrder();
        var md5 = vm.Options.Columns.Single(column => column.Id == "MD5");
        vm.Options.SelectedColumn = md5;
        vm.Options.MoveFirstCommand.Execute(null);
        CheckOrder();
        Assert.IsTrue(columns["MD5"].DisplayIndex == 0 && columns["MD5"].Visibility == Visibility.Collapsed,
            "hidden columns can move across the frozen boundary");
        vm.ChecksumOptions.Single(option => option.Algorithm == ChecksumAlgorithm.MD5).IsSelected = true;
        DrainDispatcher();
        Assert.IsTrue(columns["MD5"].DisplayIndex == 0 && columns["MD5"].Visibility == Visibility.Visible,
            "revealed columns retain the chosen position");
        vm.Options.SetColumnOrder(vm.Options.Columns.Reverse().Select(column => column.Id));
        CheckOrder();
        vm.Options.ResetOrderCommand.Execute(null);
        CheckOrder();
        vm.ChecksumOptions.Single(option => option.Algorithm == ChecksumAlgorithm.MD5).IsSelected = false;
        var optionsWindow = new OptionsWindow(vm.Options);
        var originalLanguage = vm.Options.SelectedLanguage;
        try
        {
            DrainDispatcher();
            var languageBinding = BindingOperations.GetBinding(optionsWindow, FrameworkElement.LanguageProperty);
            Assert.IsTrue(languageBinding?.ConverterCulture is not null, "string Language binding has an explicit conversion culture");
            foreach (var language in vm.Options.Languages)
            {
                vm.Options.SelectedLanguage = language;
                DrainDispatcher();
                Assert.IsTrue(string.Equals(optionsWindow.Language.IetfLanguageTag, language.CultureName, StringComparison.OrdinalIgnoreCase),
                    $"options Language converts without using the target Language / {language.CultureName}");
                Assert.IsTrue(optionsWindow.Title == LocalizationService.Instance["OptionsTitle"],
                    $"conversion culture does not force English UI text / {language.CultureName}");
            }
            vm.Options.SelectedLanguage = originalLanguage;
            DrainDispatcher();
            var selector = OptionsHeaderChecks.From(optionsWindow).HashFormatSelector;
            selector.SelectedIndex = vm.Options.HashFormats.ToList().FindIndex(option => option.Value == HashFormat.Base64);
            DrainDispatcher();
            var expected = Convert.ToBase64String(Convert.FromHexString(HashValue(ChecksumAlgorithm.SHA256)));
            Assert.IsTrue(vm.Rows.All(row => row.SHA256 == expected && row.Details.Contains(expected)),
                "format dropdown updates existing grid values and details");
            Assert.IsTrue(analysis.Calls == analysisCalls, "switching format performs no new analysis");
            FilterByText(vm, expected);
            Assert.IsTrue(vm.RowsView.Count == 2, "formatted digests are searchable");
            selector.SelectedIndex = vm.Options.HashFormats.ToList().FindIndex(option => option.Value == HashFormat.HexUpper);
            PumpUntil(() => !vm.IsFiltering);
            Assert.IsTrue(vm.RowsView.Count == 0, "active filters refresh after a representation change");
            vm.ResetFiltersCommand.Execute(null);
            Assert.IsTrue(vm.Rows.Select(row => row.Result).Zip(results).All(pair => ReferenceEquals(pair.First, pair.Second)),
                "presentation changes preserve the original analysis results");
        }
        finally { vm.Options.SelectedLanguage = originalLanguage; optionsWindow.Close(); }
        grid.UnselectAll();
        vm.Options.FitColumnsCommand.Execute(null);
        DrainDispatcher();
        LayoutGrid();
        Assert.IsTrue(grid.AlternationCount == 0, "table keeps row striping disabled");
        Assert.IsTrue(grid.ReadLocalValue(Control.BackgroundProperty) == DependencyProperty.UnsetValue
            && grid.ReadLocalValue(Control.ForegroundProperty) == DependencyProperty.UnsetValue,
            "table uses the application theme instead of fixed light colors");
        Assert.IsTrue(grid.Columns.All(column => column.Width.IsAuto && column.MinWidth > 0
                && (ColumnLayoutBehavior.GetId(column) == "Path" ? double.IsPositiveInfinity(column.MaxWidth) : column.MaxWidth < 1000)),
            "automatic sizing bounds regular columns and lets the final path column fit its content");
        Assert.IsTrue(grid.Columns.Where(column => column.Visibility == Visibility.Visible)
            .All(column => column.ActualWidth >= column.MinWidth && column.ActualWidth <= column.MaxWidth),
            "visible columns respect minimum and maximum widths");
    }

    private sealed class RecordingThemeService(AppTheme initialTheme = AppTheme.Light) : IThemeService
    {
        public AppTheme CurrentTheme { get; private set; } = initialTheme;
        public int ApplyCount { get; private set; }
        public bool FailApply { get; set; }
        public void Apply(AppTheme theme)
        {
            if (FailApply) throw new InvalidOperationException("Test theme failure");
            CurrentTheme = theme;
            ApplyCount++;
        }
    }

    private static void DrainDispatcher() => WpfTestHost.DrainLayout();

    private static void PumpUntil(Func<bool> condition) => WpfTestHost.PumpUntil(condition);

    private sealed class EmptyPicker : IFilePickerService
    {
        public string[] PickFiles(string title, string allFilesLabel) => [];
        public string? PickFolder(string title) => null;
        public string? PickExportDestination(string title, string csvFilesLabel, string jsonFilesLabel) => null;
    }

    private static MainViewModel CreateMainViewModel(IFileAnalysisService analysis, IFilePickerService picker,
        LocalizationService strings, OptionsViewModel options, IFolderScanner? scanner = null, IResultExporter? exporter = null,
        IConfirmationService? confirmation = null, IFileShellService? fileShell = null,
        IFileMoveService? fileMover = null, IFileMoveReportService? moveReports = null, string? journalDirectory = null) =>
        new(analysis, picker, strings, options, scanner ?? new FolderScanner(),
            exporter ?? new ResultExporter([new CsvExportStrategy(), new JsonExportStrategy()]), confirmation ?? new TestConfirmation(),
            fileShell ?? new RecordingFileShell(), fileMover ?? new RecordingFileMover(), moveReports ?? new RecordingMoveReports(), journalDirectory ?? Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));

    private sealed class RecordingFileMover : IFileMoveService
    {
        public string[] Sources { get; private set; } = [];
        public string Folder { get; private set; } = "";
        public IReadOnlySet<string>? Listed { get; private set; }
        public int ThreadId { get; private set; }
        public Func<IReadOnlyList<string>, string, CancellationToken, IReadOnlyList<FileMoveResult>>? OnMove { get; set; }
        public IReadOnlyList<FileMoveResult> MoveToSubfolder(IReadOnlyList<string> sources, string folderName,
            IReadOnlySet<string> listedPaths, FileMoveVerification? verification, FileOperationJournal? journal, CancellationToken cancellationToken = default)
        {
            Sources = sources.ToArray();
            Folder = folderName;
            Listed = listedPaths;
            ThreadId = Environment.CurrentManagedThreadId;
            return OnMove?.Invoke(sources, folderName, cancellationToken)
                ?? sources.Select(path => new FileMoveResult(path, Path.Combine(Path.GetDirectoryName(path)!, folderName, Path.GetFileName(path)), FileMoveOutcome.Moved)).ToArray();
        }
    }

    private sealed class RecordingMoveReports : IFileMoveReportService
    {
        public IReadOnlyList<FileMoveResult>? Results { get; private set; }
        public int ThreadId { get; private set; }
        public Task ShowAsync(IReadOnlyList<FileMoveResult> results, FileOperationJournal? journal = null)
        {
            Results = results;
            ThreadId = Environment.CurrentManagedThreadId;
            return Task.CompletedTask;
        }
    }

    private sealed class TestConfirmation : IConfirmationService
    {
        public bool Answer { get; set; }
        public int Calls { get; private set; }
        public string Message { get; private set; } = "";
        public string Title { get; private set; } = "";
        public Action? OnConfirm { get; set; }
        public bool Confirm(string message, string title)
        {
            Calls++;
            Message = message;
            Title = title;
            OnConfirm?.Invoke();
            return Answer;
        }
    }

    private sealed class RecordingFolderScanner : IFolderScanner
    {
        public List<string> Roots { get; } = [];
        public List<string> Directories { get; } = [];
        public FolderScanResult Scan(string folderPath, CancellationToken cancellationToken = default) =>
            Scan(folderPath, null, cancellationToken);

        public FolderScanResult Scan(string folderPath, ISet<string>? completedDirectories, CancellationToken cancellationToken)
        {
            Roots.Add(folderPath);
            return new FolderScanner().Scan(folderPath, null, Directories.Add, completedDirectories, cancellationToken);
        }
    }

    private static OptionsViewModel CreateOptions(LocalizationService strings) => new(strings, new MemoryPreferences(), new RecordingThemeService());
    private sealed class MemoryPreferences : IPreferencesStore
    {
        public UserPreferences Saved { get; private set; } = new();
        public int SaveCount { get; private set; }
        public bool FailSave { get; set; }
        public UserPreferences Load() => Saved;

        public void Save(UserPreferences preferences)
        {
            if (FailSave) throw new IOException("Simulated settings write failure.");

            Saved = preferences;
            SaveCount++;
        }
    }
    private sealed class TestPicker : IFilePickerService
    {
        public string[] Files { get; set; } = [];
        public string[] PickFiles(string title, string allFilesLabel) => Files;
        public string? Folder { get; set; }
        public string? Destination { get; set; }
        public string? PickFolder(string title) => Folder;
        public string? PickExportDestination(string title, string csvFilesLabel, string jsonFilesLabel) => Destination;
    }
    private sealed class ImmediateAnalysis : IFileAnalysisService
    {
        public AnalysisOptions? LastOptions { get; private set; }
        public int Calls { get; private set; }
        public Task<FileAnalysisResult> AnalyzeAsync(string path, AnalysisOptions options,
            IProgress<AnalysisProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            LastOptions = options;
            Calls++;
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Result(path, options));
        }
    }
    private sealed class SummaryCancellationAnalysis : IFileAnalysisService
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<FileAnalysisResult> AnalyzeAsync(string path, AnalysisOptions options,
            IProgress<AnalysisProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            if (Path.GetFileNameWithoutExtension(path) == "blocked")
            {
                Started.TrySetResult();
                await Release.Task;
            }
            cancellationToken.ThrowIfCancellationRequested();
            return Result(path, options);
        }
    }

    private sealed class DiagnosticAnalysis : IFileAnalysisService
    {
        public bool IncludeDiagnostics { get; set; } = true;
        public Task<FileAnalysisResult> AnalyzeAsync(string path, AnalysisOptions options,
            IProgress<AnalysisProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = Result(path, options);
            if (IncludeDiagnostics)
            {
                result = Path.GetFileNameWithoutExtension(path) switch
                {
                    "properties" => result with { Properties = new(null, "Version read failed") },
                    "header" => result with { PeHeader = new(null, "Header read failed") },
                    "failed" => FileAnalysisResult.Failure(path, AnalysisError.ReadFailure, "File read failed"),
                    "multi" => result with
                    {
                        Signature = new(SignatureStatus.Valid, options.RevocationMode)
                        {
                            Signatures =
                            [
                                new(0, SignatureStatus.Valid, null, 0, null, "SHA-256", SignatureTimestamp.NotPresent),
                                new(1, SignatureStatus.Untrusted, null, 1, "secondary signature detail", "SHA-256", SignatureTimestamp.NotPresent)
                            ]
                        }
                    },
                    _ => result
                };
            }
            return Task.FromResult(result);
        }
    }

    private sealed class MultipleSignatureAnalysis : IFileAnalysisService
    {
        public int Calls;
        public bool Multiple = true;
        public Task<FileAnalysisResult> AnalyzeAsync(string path, AnalysisOptions options,
            IProgress<AnalysisProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Path.GetExtension(path).Equals(".bin", StringComparison.OrdinalIgnoreCase)) return Task.FromResult(Result(path, options));
            var time = new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.Zero);
            var certificate = new CertificateInfo("First publisher", "Subject", "Issuer", "01", "00FF", "00FF",
                time.AddYears(-1), time.AddYears(1), "sha256RSA");
            var entries = new List<EmbeddedSignature>
            {
                new(0, SignatureStatus.Valid, certificate, 0, null, "SHA-256", new(time, TimestampStatus.Verified))
            };
            if (Multiple && Path.GetFileName(path) == "multi.exe")
                entries.Add(new(1, SignatureStatus.Untrusted, certificate with { Publisher = "Second publisher" },
                    unchecked((int)0x800B0109), null, "SHA-1", new(time.AddDays(1), TimestampStatus.Unverified)));
            return Task.FromResult(Result(path, options) with
            {
                Signature = new(SignatureStatus.Valid, options.RevocationMode, certificate, 0)
                { Signatures = entries.AsReadOnly() }
            });
        }
    }

    private sealed class BlockingAnalysis : IFileAnalysisService
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken Token;
        public IProgress<AnalysisProgress>? Progress;
        public async Task<FileAnalysisResult> AnalyzeAsync(string path, AnalysisOptions options,
            IProgress<AnalysisProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            Token = cancellationToken;
            Progress = progress;
            Started.TrySetResult();
            // Models a synchronous OS operation that cannot observe cancellation yet.
            await Release.Task;
            cancellationToken.ThrowIfCancellationRequested();
            return Result(path, options);
        }
    }
    private static string HashValue(ChecksumAlgorithm algorithm) => Convert.ToHexString(algorithm switch
    {
        ChecksumAlgorithm.MD5 => System.Security.Cryptography.MD5.HashData("abc"u8),
        ChecksumAlgorithm.SHA1 => System.Security.Cryptography.SHA1.HashData("abc"u8),
        ChecksumAlgorithm.SHA256 => System.Security.Cryptography.SHA256.HashData("abc"u8),
        ChecksumAlgorithm.SHA384 => System.Security.Cryptography.SHA384.HashData("abc"u8),
        ChecksumAlgorithm.SHA512 => System.Security.Cryptography.SHA512.HashData("abc"u8),
        _ => throw new ArgumentOutOfRangeException(nameof(algorithm))
    });
    private static FileAnalysisResult Result(string path, AnalysisOptions options) => new(
        path, 3, DateTimeOffset.UtcNow,
        options.Algorithms.ToDictionary(a => a, HashValue),
        new SignatureResult(SignatureStatus.NoEmbeddedSignature, options.RevocationMode))
    {
        Properties = options.InspectFileProperties ? new(new FilePropertiesInfo { FileDescription = "Example description", FileVersion = "1.2.3.4" }) : null,
        PeHeader = options.InspectPeHeader ? new(new PeHeaderInfo(0x014c, "i386", "PE32", ManagedPlatform.AnyCpu)) : null
    };
}
