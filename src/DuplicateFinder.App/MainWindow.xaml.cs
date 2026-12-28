using FileScope.Core.Files;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using DuplicateFinder.Core.Services;

namespace DuplicateFinder.App;

public partial class MainWindow : Window
{
    private readonly ResultsViewModel _model;
    private readonly IDuplicateScanner _scanner;
    private readonly CleanupService _cleanup;
    private readonly string _journalDirectory;
    private readonly SettingsStore _store;
    private readonly IFileShellService _fileShell;
    private FolderProfile _savedProfile = FolderProfile.Empty;
    private string? _profilePath;
    private readonly SettingsWriter _writes = new();
    internal Task PendingSettingsWrites => _writes.Pending;
    private readonly ExplorerMenuRegistration? _explorerMenu;
    private readonly IThemeService _theme;
    private readonly WindowPlacement _placement;
    private readonly FileShellCommands<ResultRow> _fileActions;
    private readonly Func<string[], Task> _openInFileScope;
    private FileScopeExecutable.MenuIcon? _fileScopeIcon;
    private int _fileScopeIconRequest;
    private Preferences _preferences;
    private SearchRoot[]? _explorerSelection;
    private IReadOnlyList<ScanIssue> _issues = [];
    private WindowJob? _job;
    private WindowJob? _previewJob;
    private bool _committing;
    private readonly LatestProgress _progress = new();
    private readonly DispatcherTimer _timer;
    private readonly ResultColumns _columns;

    private static LocalizationService Strings => LocalizationService.Instance;

    public static readonly DependencyProperty FileScopeMenuIconProperty = DependencyProperty.Register(
        nameof(FileScopeMenuIcon), typeof(Image), typeof(MainWindow));

    public Image? FileScopeMenuIcon
    {
        get => (Image?)GetValue(FileScopeMenuIconProperty);
        private set => SetValue(FileScopeMenuIconProperty, value);
    }

    public AsyncRelayCommand ScanCommand => field ??= new(StartScanAsync, ShowError, _ => CanScan);
    public AsyncRelayCommand CleanCommand => field ??= new(ChooseScopeAsync, ShowError, _ => CanClean);
    public AsyncRelayCommand PrioritiesCommand => field ??= new(EditPrioritiesAsync, ShowError,
        _ => CanClean && _explorerSelection == null);
    public AsyncRelayCommand MarkAllCommand => field ??= new(_ => SetAllMarksAsync(true), ShowError,
        _ => _model.CanMark && _model.MarkedCount < _model.Rows.Count);
    public AsyncRelayCommand ClearMarksCommand => field ??= new(_ => SetAllMarksAsync(false), ShowError, _ => _model.HasEditableMarks);
    public AsyncRelayCommand RecycleCommand => field ??= new(ManualRecycleAsync, ShowError, _ => _model.HasEditableMarks);
    public AsyncRelayCommand AnalyzeInFileScopeCommand => field ??= new(
        _ => _openInFileScope(Files.SelectedItems.Cast<ResultRow>().Select(row => row.File.Path).ToArray()),
        ShowError, _ => _job is null && IsLoaded && Files.SelectedItems.Count > 0);
    public AsyncRelayCommand RemoveFromSessionCommand => field ??= new(_ => RemoveSelectedFromSessionAsync(), ShowError,
        _ => IsLoaded && _job is null && !_model.IsFiltering && Files.SelectedItems.Count > 0);

    public AsyncRelayCommand OpenFileCommand => _fileActions.Open;
    public AsyncRelayCommand OpenWithCommand => _fileActions.OpenWith;
    public RelayCommand CopyFolderPathCommand => _fileActions.CopyFolderPath;
    public RelayCommand CopyFilePathCommand => _fileActions.CopyFilePath;
    public AsyncRelayCommand ShowFilePropertiesCommand => _fileActions.Properties;
    public AsyncRelayCommand ShowInExplorerCommand => _fileActions.Explorer;

    public AsyncRelayCommand OptionsCommand => field ??= new(_ => OpenOptionsAsync(), ShowError, _ => _job is null);
    public RelayCommand CancelCommand => field ??= new(() => _job?.Cancel(), () => _job is not null && !_committing);
    public RelayCommand IssuesCommand => field ??= new(ShowIssues, () => _job is null && _issues.Count > 0);
    public RelayCommand AboutCommand => field ??= new(OpenAbout);

    private SearchRoot[] GetScanRoots() => _explorerSelection ?? _preferences.Roots;
    private bool CanScan => _job is null && GetScanRoots().Length > 0;
    private bool CanClean => _job is null && !_model.IsFiltering && _model.Rows.Count > 0;

    public MainWindow(ResultsViewModel model, IDuplicateScanner scanner, CleanupService cleanup,
        Preferences preferences, SettingsStore store, IThemeService theme, IFileShellService fileShell, string journalDirectory,
        Func<string[], Task>? openInFileScope = null, ExplorerMenuRegistration? explorerMenu = null)
    {
        _model = model;
        _scanner = scanner;
        _cleanup = cleanup;
        _journalDirectory = journalDirectory;
        _preferences = preferences;
        _columns = new ResultColumns(preferences, Strings);
        _store = store;
        _fileShell = fileShell;
        _explorerMenu = explorerMenu;
        _theme = theme;
        _openInFileScope = openInFileScope ?? OpenInFileScopeAsync;

        _fileActions = new(fileShell, SelectedFileForShell,
            () => _job == null && IsLoaded ? Files.SelectedItems.Cast<ResultRow>() : [], row => row.File.Path,
            row => IsLoaded && _model.Rows.Contains(row), RefreshFileActionError, ShowError);

        InitializeComponent();
        FileDetailsLoader.Attach(DetailsPanel);
        // A context menu has its own visual tree. Its commands belong to this window.
        var fileMenu = (FileRowContextMenu)Resources["FileMenu"];
        fileMenu.ItemSpacing = preferences.MenuSpacing;
        fileMenu.DataContext = this;
        _ = RefreshFileScopeMenuIconAsync();
        ShortcutsDialog.BindHelp(this, CreateShortcutsDialog);

        _placement = new WindowPlacement(this, preferences.MainWindow, centerOnWorkArea: true);
        _timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(150) };
        _timer.Tick += Tick;

        InitializeResultsView();
        RefreshSettingsRecoveryNotice();
    }

    private void InitializeResultsView()
    {
        _model.ShowWholeGroups = _preferences.ShowWholeGroups;
        DataContext = _model;
        ShowCleanupRule();
        MainStreamOnly.Checked += CleanupRuleChanged;
        AllStreams.Checked += CleanupRuleChanged;
        Files.PreviewKeyDown += Behaviors.GroupKeyboardNavigation.OnPreviewKeyDown;
        _model.SetHashFormat(_preferences.HashFormat);
        ColumnLayoutBehavior.SetOptions(Files, _columns);
        _columns.ColumnOrderChanged += SaveColumnOrder;
        _model.PropertyChanged += ModelChanged;
        _model.AppearanceChanged += RefreshBoundResults;
        _model.FilterFailed += ShowError;

        UpdateButtons();
        Summary();
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // A new filter can have the same number of matches as the old one.
        if (e.PropertyName is nameof(ResultsViewModel.IsFiltering) or nameof(ResultsViewModel.View)
            or nameof(ResultsViewModel.VisibleCount))
        {
            _previewJob?.Cancel();
        }

        if (e.PropertyName == nameof(ResultsViewModel.ShowWholeGroups))
        {
            var wholeGroups = _model.ShowWholeGroups;
            SavePreference(current => current with { ShowWholeGroups = wholeGroups });
        }
        if (e.PropertyName == nameof(ResultsViewModel.IsFiltering))
        {
            CleanCommand.NotifyCanExecuteChanged();
            PrioritiesCommand.NotifyCanExecuteChanged();
            RemoveFromSessionCommand.NotifyCanExecuteChanged();
        }
        if (e.PropertyName == nameof(ResultsViewModel.MarkedCount)) UpdateButtons();
        if (_job is null && e.PropertyName is nameof(ResultsViewModel.MarkedCount) or nameof(ResultsViewModel.VisibleCount))
            Summary();

        if (e.PropertyName == nameof(ResultsViewModel.View)) _fileActions.ClearError();
    }

    private ResultRow? SelectedFileForShell() =>
        _job == null && IsLoaded && Files.SelectedItems.Count == 1 ? Files.SelectedItem as ResultRow : null;

    private void FileSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (ReferenceEquals(args.OriginalSource, Files)) UpdateFileSelectionCommands();
    }

    private void UpdateFileSelectionCommands()
    {
        _fileActions.NotifyCanExecuteChanged();
        AnalyzeInFileScopeCommand.NotifyCanExecuteChanged();
        RemoveFromSessionCommand.NotifyCanExecuteChanged();
    }

    private void FileMenuOpening(object sender, ContextMenuEventArgs args) =>
        FileRowContextMenu.SelectTargetRow(Files, (DataGridRow)sender);

    private const int IncrementalRemovalLimit = 64;

    private Task RemoveSelectedFromSessionAsync()
    {
        // Capture the selection at invocation, before the grid can change.
        var selected = Files.SelectedItems.Cast<ResultRow>().ToArray();
        if (selected.Length <= IncrementalRemovalLimit)
        {
            Files.UnselectAll();
            _model.RemoveFromSession(selected);
            return Task.CompletedTask;
        }

        return RunJobAsync(token =>
        {
            SetStatus(ScanStage.Summary, Strings["RemoveFromSession"]);
            return _model.ApplyRemovalsAsync(selected, [], () =>
            {
                BeginCommit();
                Files.UnselectAll();
            }, token);
        });
    }

    private void SetSavedPreferences(Preferences next)
    {
        if (!string.Equals(next.FileScopePath, _preferences.FileScopePath, StringComparison.OrdinalIgnoreCase))
        {
            _fileScopeIcon = null;
            FileScopeMenuIcon = null;
        }
        _preferences = next;
        ((FileRowContextMenu)Resources["FileMenu"]).ItemSpacing = next.MenuSpacing;
        _model.ShowWholeGroups = next.ShowWholeGroups;
        ShowCleanupRule();
        if (_candidateWindow != null) _candidateWindow.AutoClose.IsChecked = next.CloseCandidateOverviewAfterScan;
        _ = RefreshFileScopeMenuIconAsync();
    }

    private async Task RefreshFileScopeMenuIconAsync()
    {
        var configured = _preferences.FileScopePath;
        var cached = _fileScopeIcon;
        var request = ++_fileScopeIconRequest;

        // Probe a possibly remote installation off the UI thread. Opening the menu only displays the cached image.
        var next = await Task.Run(() => FileScopeExecutable.ReadMenuIcon(configured, cached)).ConfigureAwait(true);
        if (request != _fileScopeIconRequest || ReferenceEquals(next, _fileScopeIcon)) return;
        _fileScopeIcon = next;
        FileScopeMenuIcon = FileMenuIcons.CreateImage(next?.Source);
    }

    private void RefreshFileActionError()
    {
        FileActionErrorText.Text = _fileActions.GetErrorText(Strings);
        FileActionErrorText.Visibility = _fileActions.HasError ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task OpenInFileScopeAsync(string[] paths)
    {
        var original = _preferences;
        var resolved = await Task.Run(() => FileScopeExecutable.Resolve(original.FileScopePath));
        if (!IsLoaded) return;
        _ = RefreshFileScopeMenuIconAsync();
        var executable = resolved ?? FileScopeExecutable.Choose(this, original.FileScopePath);
        if (executable == null) return;

        try
        {
            await Task.Run(() => FileSelectionTransfer.SendAsync(paths, id =>
            {
                using var process = Process.Start(new ProcessStartInfo(executable)
                {
                    UseShellExecute = false,
                    ArgumentList = { FileSelectionTransfer.Argument, id.ToString("N") }
                });
            }));
        }
        catch (TimeoutException ex) { throw new InvalidOperationException(Strings["FileScopeTransferTimeout"], ex); }

        // An options save or reset while FileScope was starting takes precedence.
        if (resolved == null && IsLoaded)
        {
            await _writes.EnqueueAsync(async () =>
            {
                if (_preferences.FileScopePath != original.FileScopePath || !IsLoaded) return true;
                var next = _preferences with { FileScopePath = executable };
                if (!await TrySaveAsync(_preferences, next)) return false;
                SetSavedPreferences(next);
                return true;
            });
        }
    }

    private void RowClick(object sender, MouseButtonEventArgs e)
    {
        if (_job != null || sender is not DataGridRow { Item: ResultRow row } || e.OriginalSource is not DependencyObject element) return;

        while (element is Visual && element != sender)
        {
            // The checkbox handles its own toggle. Select its row for the details pane.
            if (element is CheckBox)
            {
                Files.SelectedItem = row;
                Files.CurrentCell = new DataGridCellInfo(row, NameColumn);
                return;
            }
            element = VisualTreeHelper.GetParent(element);
        }

        // Modified row clicks belong to the grid's range and multiple selection.
        if (e.ClickCount == 1 && Keyboard.Modifiers == ModifierKeys.None) row.Marked = !row.Marked;
    }

    private void WindowKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.F5 when ScanCommand.CanExecute(null):
                ScanCommand.Execute(null);
                break;
            case Key.F when Keyboard.Modifiers == ModifierKeys.Control:
                FilterField.Editor.Focus();
                FilterField.Editor.SelectAll();
                break;
            case Key.Escape when CancelCommand.CanExecute(null):
                CancelCommand.Execute(null);
                break;
            case Key.Space when _job == null && Keyboard.Modifiers == ModifierKeys.None
                && Keyboard.FocusedElement is DataGridCell { DataContext: ResultRow row } cell:
                // Clearing the last mark removes the focused cell before Space is released.
                if (_model.SelectedKind == ResultKind.MarkedGroups && row.Marked && row.Group?.MarkedCount == 1
                    && !Behaviors.GroupKeyboardNavigation.FocusAdjacentHeader(Files, cell))
                {
                    KindBox.Focus();
                }
                row.Marked = !row.Marked;
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void OpenAbout()
    {
        var dialog = WindowPlacement.RememberDialogSize(AboutWindow.Create(height: 750),
            _preferences.AboutWindow, value => SavePreference(current => current with { AboutWindow = value }));

        ShowOwnedDialog(dialog);
    }

    private ShortcutsDialog CreateShortcutsDialog() =>
        WindowPlacement.RememberDialogSize(ShortcutsWindow.Create(height: 810),
            _preferences.ShortcutsWindow, value => SavePreference(current => current with { ShortcutsWindow = value }));

    private async Task OpenOptionsAsync()
    {
        await _writes.Pending.ConfigureAwait(true);
        var changedWeights = await Dispatcher.InvokeAsync(OpenOptions);
        if (changedWeights == null) return;

        // Settings have already been saved. Finish applying them to this session
        // before accepting another command. Closing the window still cancels work.
        await RunJobAsync(async token =>
        {
            BeginCommit();
            SetStatus(ScanStage.Summary, Strings["PriorityCalculating"]);
            var overrides = _model.Priorities.Overrides.Values;
            var priorities = await Task.Run(() =>
            {
                var roots = changedWeights.Select(root => root with { Path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root.Path)) })
                    .GroupBy(root => root.Path, StringComparer.Ordinal).Select(group => group.MaxBy(root => root.Priority)!);
                return new FolderPriorities(overrides, roots);
            }, token).ConfigureAwait(true);
            var change = await _model.PreparePrioritiesAsync(priorities, token);
            token.ThrowIfCancellationRequested();
            if (change != null) await _model.PublishPrioritiesAsync(change);
        });
    }

    private SearchRoot[]? OpenOptions()
    {
        Dispatcher.VerifyAccess();
        if (!IsLoaded || !IsEnabled || _job != null) return null;
        // Header drags save immediately. Dialog edits share the live layout but commit together.
        _columns.ColumnOrderChanged -= SaveColumnOrder;
        try { return EditOptions(); }
        finally { _columns.ColumnOrderChanged += SaveColumnOrder; }
    }

    private void SaveColumnOrder(object? sender, EventArgs args)
    {
        var order = _columns.ColumnOrder.ToArray();
        SavePreference(current => current with { ColumnOrder = order });
    }

    private SearchRoot[]? EditOptions()
    {
        Dispatcher.VerifyAccess();
        var original = _preferences;
        var restoreWidths = ColumnLayoutBehavior.CaptureWidths(Files);
        var dialog = new OptionsWindow(original, FileScopeExecutable.Choose, _explorerMenu, _explorerSelection,
            _store.LoadSearchRoots, _columns)
        { Owner = this };
        dialog.PreviewChanged += ApplyAppearance;
        dialog.PrepareSave += (next, reset) =>
        {
            var opened = original with { OptionsWindow = dialog.OpeningPlacement ?? original.OptionsWindow, Roots = dialog.OpeningRoots };
            var refreshRoots = _explorerSelection != null && !dialog.UsesStartupItems;
            return () =>
            {
                if (!reset) return _store.SaveChanges(opened, next, refreshUnchangedRoots: refreshRoots);
                _store.Save(next);
                return next;
            };
        };

        if (dialog.ShowDialog() != true)
        {
            ApplyAppearance(_preferences);
            _columns.Restore(_preferences);
            restoreWidths();
            if (dialog.ChangedPlacement is { } placement)
                SavePreference(current => current with { OptionsWindow = placement });
            return null;
        }

        var next = dialog.Result;
        var leaveStartupItems = _explorerSelection != null && (!dialog.UsesStartupItems || dialog.RestoredDefaults);
        var changedRoots = _explorerSelection == null && !_preferences.Roots.SequenceEqual(next.Roots);
        var rescan = leaveStartupItems || (changedRoots &&
                !_preferences.Roots.Select(root => root.Path).SequenceEqual(next.Roots.Select(root => root.Path)))
            || !_preferences.Hashes.SequenceEqual(next.Hashes)
            || _preferences.Embedded != next.Embedded || _preferences.Catalogs != next.Catalogs || _preferences.Online != next.Online
            || _preferences.SizeRange != next.SizeRange;
        if (leaveStartupItems) SetExplorerSelection(null);
        SetSavedPreferences(next);
        ApplyAppearance(next);
        if (dialog.RestoredDefaults)
        {
            _columns.Restore(next);
            _placement.RestoreDefaults();
        }
        if (rescan)
        {
            _issues = [];
            _model.Replace([]);
            SetOverview(null);
            _candidateWindow?.CloseIfOpen();
        }
        UpdateButtons();
        Summary();
        // Only weights changed. Keep the comparison and its subfolder boundaries intact.
        return !rescan && changedRoots && _model.Rows.Count > 0 ? next.Roots : null;
    }

    private void SavePreference(Func<Preferences, Preferences> change) => _ = _writes.EnqueueAsync(async () =>
    {
        var next = change(_preferences);
        if (next == _preferences) return true;
        if (!await TrySaveAsync(_preferences, next)) return false;
        _preferences = next;
        return true;
    });

    private async Task<bool> TrySaveAsync(Preferences previous, Preferences next)
    {
        try
        {
            await Task.Run(() => _store.SaveChanges(previous, next));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or System.Text.Json.JsonException)
        {
            MessageBox.Show(this, ex.Message, Strings["Options"]);
            return false;
        }
        finally { RefreshSettingsRecoveryNotice(); }
    }

    private void RefreshSettingsRecoveryNotice()
    {
        if (_store.DamagedBackupPath is not { } path) return;
        SettingsRecoveryText.Text = Strings.Format("DamagedSettingsBackup", path);
        SettingsRecoveryText.Visibility = Visibility.Visible;
    }

    private void RefreshBoundResults(bool language)
    {
        // The two grouped grids virtualize headers as well as file rows.
        // Snapshot their live bindings before a notification can change layout.
        var rows = new HashSet<ResultRow>();
        var headers = new HashSet<FileGroupHeader>();
        if (DetailsPanel.DataContext is ResultRow selected) rows.Add(selected);
        Collect(Files);
        if (language && _candidateWindow != null) Collect(_candidateWindow.Candidates);

        foreach (var header in headers) header.Relocalize();
        foreach (var row in rows) row.RefreshAppearance(language);

        void Collect(DependencyObject parent)
        {
            if (parent is DataGridRow container)
            {
                if (container.Item is ResultRow row) rows.Add(row);
                return;
            }
            if (language && parent is GroupItem { DataContext: CollectionViewGroup { Name: FileGroupHeader header } })
            {
                headers.Add(header);
            }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                Collect(VisualTreeHelper.GetChild(parent, i));
            }
        }
    }

    private void ApplyAppearance(Preferences next)
    {
        if (Strings.Culture.Name != next.Language)
        {
            Strings.SetCulture(next.Language);
            _model.Relocalize();
            _overview?.Relocalize();
            Summary();
            RefreshFileActionError();
        }

        Dispatcher.VerifyAccess();
        RefreshSettingsRecoveryNotice();
        _theme.Apply(next.Theme);
        _model.SetHashFormat(next.HashFormat);
    }

    internal Task ScanExplorerSelectionAsync(string[] paths)
    {
        if (_job is not null || paths.Length == 0) return Task.CompletedTask;
        SetExplorerSelection(Array.ConvertAll(paths, SearchRoot.FromExplorer));
        return StartScanAsync(null);
    }

    private void SetExplorerSelection(SearchRoot[]? selection)
    {
        _explorerSelection = selection;
        ScanButton.SetBinding(ContentControl.ContentProperty, LocExtension.CreateBinding(selection == null ? "Scan" : "ScanStartupItems"));
    }

    private Task StartScanAsync(object? parameter)
    {
        return RunJobAsync(async token =>
        {
            var previous = _overview;
            var current = new CandidateOverviewViewModel();
            _candidateDismissed = false;
            SetOverview(current);
            try
            {
                var scan = await ScanWithOverviewAsync(current, token);
                await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
                await current.CompleteAsync(scan.Files, token);
                var saved = FolderProfile.Empty;
                if (_explorerSelection == null)
                {
                    try { saved = await Task.Run(_store.FolderProfiles.ReadAutomatic, token).ConfigureAwait(true); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
                    {
                        token.ThrowIfCancellationRequested();
                        MessageBox.Show(this, Strings.Format("ProfileReadError", _store.FolderProfiles.AutomaticPath),
                            Strings["PriorityTitle"], MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
                await _model.ReplaceAsync(scan.Files, token, saved.ForScan());
                _savedProfile = saved;
                _profilePath = saved.Remember ? _store.FolderProfiles.AutomaticPath : null;
                _issues = scan.Issues;
            }
            catch
            {
                SetOverview(previous);
                throw;
            }
            finally
            {
                if (_candidateWindow?.AutoClose.IsChecked == true || _overview == null) _candidateWindow?.CloseIfOpen();
            }
        });
    }

    private CleanupRule SelectedRule => MainStreamOnly.IsChecked == true ? CleanupRule.MainStreamOnly : CleanupRule.AllStreams;

    private Task SetAllMarksAsync(bool marked) =>
        RunJobAsync(token =>
        {
            SetStatus(ScanStage.Summary, Strings[marked ? "MarkAll" : "ClearMarks"]);
            return _model.SetAllMarksAsync(marked, BeginCommit, token);
        });

    private void BeginCommit()
    {
        _previewJob = null;
        _committing = true;
        CancelCommand.NotifyCanExecuteChanged();
    }

    private Task EditPrioritiesAsync(object? parameter) =>
        RunJobAsync(async token =>
        {
            BeginViewPreview();
            var editor = await _model.PreparePriorityEditorAsync(token);
            token.ThrowIfCancellationRequested();
            Summary();
            var dialog = new FolderPriorityWindow(_model, editor, SelectedRule, _store.FolderProfiles,
                _savedProfile, _profilePath, _fileShell, token)
            { Owner = this };
            using var invalidated = token.Register(dialog.ApplyCommand.NotifyCanExecuteChanged, useSynchronizationContext: true);
            if (dialog.ShowDialog() != true || dialog.Prepared is not { } change) return;
            token.ThrowIfCancellationRequested();
            BeginCommit();
            _savedProfile = dialog.Saved;
            _profilePath = dialog.LastFile;
            await _model.PublishPrioritiesAsync(change);
        });

    private void ShowCleanupRule() =>
        (_preferences.CleanupRule == CleanupRule.MainStreamOnly ? MainStreamOnly : AllStreams).IsChecked = true;

    private void CleanupRuleChanged(object sender, RoutedEventArgs e)
    {
        _previewJob?.Cancel();
        var rule = SelectedRule;
        _ = _writes.EnqueueAsync(async () =>
        {
            if (_preferences.CleanupRule == rule) return true;
            var next = _preferences with { CleanupRule = rule };
            if (!await TrySaveAsync(_preferences, next))
            {
                if (SelectedRule == rule) ShowCleanupRule();
                return false;
            }
            _preferences = next;
            return true;
        });
    }

    // The priority editor and automatic cleanup depend on the displayed scope.
    // Manual recycling always uses the checked files across the whole session.
    private void BeginViewPreview()
    {
        _previewJob = _job;
        SetStatus(ScanStage.Summary, Strings["PriorityCalculating"]);
    }

    private Task ChooseScopeAsync(object? parameter) =>
        RecycleAsync(async (revision, token) =>
        {
            BeginViewPreview();
            var preview = await _model.PrepareCleanupAsync(SelectedRule, token);
            token.ThrowIfCancellationRequested();
            Summary();
            var dialog = new ScopeWindow(preview) { Owner = this };
            if (revision != _model.ResultsRevision || dialog.ShowDialog() != true) return null;
            return (dialog.Filtered ? preview.Filtered : preview.All).Items;
        });

    private Task ManualRecycleAsync(object? parameter) =>
        RecycleAsync(async (revision, token) =>
        {
            SetStatus(ScanStage.Summary, Strings["PriorityCalculating"]);
            var preview = await _model.PrepareManualAsync(token);
            token.ThrowIfCancellationRequested();
            if (preview == null || preview.Items.Count == 0) return null;

            string Prompt(LocalizationService strings)
            {
                var intro = strings.Format("ManualPrompt", preview.Paths.Count);
                return preview.LastCopies == 0 ? intro : intro + Environment.NewLine + strings.Format("LastCopy", preview.LastCopies);
            }

            Summary();
            var dialog = ReportDialog.ForLines("Recycle", Prompt, _ => preview.Paths, confirmationKey: "Recycle");
            dialog.Owner = this;
            if (revision != _model.ResultsRevision || dialog.ShowDialog() != true) return null;
            return preview.Items;
        });

    private async Task RecycleAsync(Func<int, CancellationToken, Task<IReadOnlyList<CleanupItem>?>> confirm)
    {
        using var journal = new FileOperationJournal(_journalDirectory);
        IReadOnlyList<RecycleResult>? result = null;
        var requested = 0;
        await RunJobAsync(async token =>
        {
            // Keep the same reservation through preparation, the modal dispatcher
            // loop and the transfer. Equal counts do not guarantee the same files.
            var revision = _model.ResultsRevision;
            var items = await confirm(revision, token);
            token.ThrowIfCancellationRequested();
            if (items == null || items.Count == 0 || revision != _model.ResultsRevision) return;
            _previewJob = null;
            requested = items.Count;

            // The shell transfer provider lives on one STA for the entire operation.
            var completion = new TaskCompletionSource<IReadOnlyList<RecycleResult>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try { completion.SetResult(_cleanup.Execute(items, journal, _progress, token)); }
                catch (Exception ex) { completion.SetException(ex); }
            })
            { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            var completed = await completion.Task;
            await ApplyRecycleResultsAsync(completed);
            // An unseen report stays in the journal for the next launch.
            if (_job is { CloseRequested: false }) result = completed;
        });

        if (result == null) return;
        var moved = result.Count(item => item.Moved);
        ShowOwnedDialog(ReportDialog.ForLines("Recycle", strings => strings.Format("RecycledCount", moved, requested), ReportLines));
        await JournalRecovery.AfterReportAsync(journal, this);

        IReadOnlyList<string> ReportLines(LocalizationService strings)
        {
            var lines = result.Select(item =>
            {
                var status = strings[item.Moved ? "Moved" : item.Unconfirmed ? "JournalUnconfirmed" : "Skipped"];
                var reason = FileDiagnosticText.Format(item.NotFound, item.Reason, strings, item.File.Path);
                return $"{status} · {item.File.Path}  {reason}";
            }).ToList();
            if (result.Count < requested) lines.Add(strings.Format("Unprocessed", requested - result.Count));
            return lines;
        }
    }

    internal Task ApplyRecycleResultsAsync(IReadOnlyList<RecycleResult> result)
    {
        if (result.Count <= IncrementalRemovalLimit)
        {
            _model.RemoveMoved(result);
            return Task.CompletedTask;
        }

        // Cancellation can stop the transfer, but every completed outcome must reach this session.
        BeginCommit();
        return _model.ApplyRemovalsAsync([], result, null, CancellationToken.None);
    }

    internal async Task RunJobAsync(Func<CancellationToken, Task> work)
    {
        if (_job != null) return;
        using var job = new WindowJob();
        _job = job;
        Meter.IsIndeterminate = true;
        UpdateButtons();
        _timer.Start();
        var cancelled = false;
        try { await work(job.Token); cancelled = job.IsCancellationRequested; }
        catch (OperationCanceledException) when (job.IsCancellationRequested) { cancelled = true; }
        catch (Exception ex) { ShowError(ex); }
        finally
        {
            _timer.Stop();
            _progress.Take();
            _previewJob = null;
            _job = null;
            _committing = false;
            UpdateButtons();
            Summary(cancelled);
            Meter.IsIndeterminate = false;
            Meter.Value = 0;
        }
    }

    private void UpdateButtons()
    {
        // Keep the grid readable while a job is running. Only marking and the affected commands are disabled.
        _model.IsBusy = _job != null;
        ScanCommand.NotifyCanExecuteChanged();
        CleanCommand.NotifyCanExecuteChanged();
        PrioritiesCommand.NotifyCanExecuteChanged();
        MarkAllCommand.NotifyCanExecuteChanged();
        ClearMarksCommand.NotifyCanExecuteChanged();
        RecycleCommand.NotifyCanExecuteChanged();
        UpdateFileSelectionCommands();
        OptionsCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        IssuesCommand.NotifyCanExecuteChanged();
    }

    private void Summary(bool cancelled = false)
    {
        var empty = GetScanRoots().Length == 0;
        var text = empty ? Strings["StartHint"] :
            Strings.Format("Summary", _model.VisibleCount, _model.Rows.Count, _model.MarkedCount, _issues.Count);
        if (_model.HiddenMarks is > 0 and var hidden) text += " · " + Strings.Format("HiddenMarks", hidden);
        if (_model.ExcludedPaths.Count is > 0 and var excluded) text += " · " + Strings.Format("SessionExclusions", excluded);
        if (_model.Priorities.Overrides.Count > 0) text += " · " + Strings["PriorityTitle"];
        if (cancelled) SetStatus(ScanStage.Cancelled, Strings["Row_Cancelled"] + " · " + text);
        else SetStatus(empty ? ScanStage.StartHint : ScanStage.Summary, text);
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (_progress.Take() is { } update) DisplayProgress(update);
    }

    private void DisplayProgress(ScanProgress update)
    {
        var key = "Stage_" + update.Stage;
        var stage = update.Stage switch
        {
            ScanStage.Search => Strings.Format(key, update.Completed),
            ScanStage.Hash or ScanStage.OpenHashCandidate or ScanStage.Signature or ScanStage.Catalog or ScanStage.CatalogIndex
                => Strings.Format(update.Total == 1 ? "StageOneFile" : "StageFiles", Strings[key], update.Total),
            _ => Strings[key]
        };
        if (update.OnlineRevocation) stage = Strings.Format("StageOnlineRevocation", stage);
        var showPath = update.Stage is ScanStage.Search or ScanStage.Metadata or ScanStage.Compare or ScanStage.CompareStreams or ScanStage.Recycle;
        SetStatus(update.Stage, stage, update.Path, showPath);
        Meter.IsIndeterminate = update.Total == 0;
        if (update.Total > 0)
        {
            Meter.Maximum = update.Total;
            Meter.Value = update.Completed + update.FileFraction.GetValueOrDefault();
        }
    }

    private void SetStatus(string code, string text, string path = "", bool showPath = false)
    {
#if DEBUG
        text = $"[{nameof(ScanStage)}.{code}] {text}";
#endif
        Status.Text = showPath && path.Length > 0 ? text + " · " + path : text;
        StatusTip.Content = path.Length > 0 ? path : text;
    }

    private void ShowError(Exception ex) => MessageBox.Show(this, ex.Message, "DuplicateFinder", MessageBoxButton.OK, MessageBoxImage.Error);

    private void ShowIssues() =>
        ShowOwnedDialog(ReportDialog.ForLines("Issues", strings => strings["Diagnostics"],
            strings => _issues.Select(issue => $"{issue.Path} · {FileDiagnosticText.Format(issue.NotFound, issue.Reason, strings, issue.Path)}").ToArray()));

    private void ShowOwnedDialog(Window window)
    {
        window.Owner = this;
        window.ShowDialog();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        // Saving placement can defer Closed. Stop a pending filter as soon as
        // the close is accepted so it cannot reset the grid during the save.
        if (!e.Cancel) _model.CancelPendingSearch();
        _placement.SaveBeforeClosing(e, _job, (placement, opened) =>
            _writes.EnqueueAsync(() => TrySaveAsync(_preferences with { MainWindow = opened ?? _preferences.MainWindow },
                _preferences with { MainWindow = placement })));
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _model.PropertyChanged -= ModelChanged;
        _model.AppearanceChanged -= RefreshBoundResults;
        _model.FilterFailed -= ShowError;
        _model.CancelPendingSearch();

        base.OnClosed(e);
    }

    private sealed class LatestProgress : IProgress<ScanProgress>
    {
        private ScanProgress? _latest;
        public void Report(ScanProgress value) => Interlocked.Exchange(ref _latest, value);
        public ScanProgress? Take() => Interlocked.Exchange(ref _latest, null);
    }
}
