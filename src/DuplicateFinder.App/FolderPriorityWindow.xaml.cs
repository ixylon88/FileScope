using System.Collections.Immutable;
using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using Microsoft.Win32;

namespace DuplicateFinder.App;

public partial class FolderPriorityWindow : Window
{
    private static LocalizationService Strings => LocalizationService.Instance;
    private readonly ResultsViewModel _results;
    private readonly FolderProfileStore _store;
    private readonly IFileShellService _shell;
    private readonly CancellationToken _session;
    private readonly CleanupRule _rule;
    private readonly Lazy<FolderPriorities> _original;
    private ImmutableDictionary<string, SearchRoot> _displayed;
    private CancellationTokenSource? _preview;
    private CancellationTokenSource? _applying;
    internal ResultsViewModel.PriorityChange? Prepared { get; private set; }
    private int _filterRevision;
    private bool _ready;
    internal FolderPriorityEditor Editor { get; }
    internal FolderProfile Saved { get; private set; }
    internal string? LastFile { get; private set; }

    internal FolderPriorityWindow(ResultsViewModel results, FolderPriorityEditor editor, CleanupRule rule, FolderProfileStore store,
        FolderProfile saved, string? lastFile, IFileShellService shell, CancellationToken session = default)
    {
        _results = results;
        _store = store;
        _shell = shell;
        _rule = rule;
        Saved = saved;
        _session = session;
        _original = editor.Snapshot;
        _displayed = editor.Overrides;
        Editor = editor;
        InitializeComponent();
        DataContext = Editor;
        Remember.IsChecked = saved.Remember;
        Remember.ToolTip = store.AutomaticPath;
        ShowPath(lastFile);
        PreviewRule.Text = Strings[rule.ToString()];
        Editor.PropertyChanged += EditorChanged;
        Loaded += (_, _) => RefreshPreview();
        Closed += (_, _) =>
        {
            Editor.PropertyChanged -= EditorChanged;
            _filterRevision++;
            _preview?.Cancel();
            _applying?.Cancel();
        };
        Closing += (_, args) => args.Cancel = !ContentPanel.IsEnabled;
    }

    public RelayCommand InheritCommand => field ??= new(() => Editor.PriorityText = "");
    public RelayCommand CloseCommand => field ??= new(Close);
    public AsyncRelayCommand ApplyCommand => field ??= new(ApplyAsync, ShowError,
        _ => !_session.IsCancellationRequested && Editor.Valid && _ready);
    public AsyncRelayCommand LoadCommand => field ??= new(LoadAsync, ShowError);
    public AsyncRelayCommand ExportCommand => field ??= new(ExportAsync, ShowError, _ => Editor.Valid);
    public AsyncRelayCommand LocateCommand => field ??= new(LocateAsync, ShowError, _ => LastFile != null);

    private void SelectFolder(object sender, RoutedPropertyChangedEventArgs<object> args) =>
        Editor.Selected = args.NewValue as FolderNode;

    private void PriorityDoubleClick(object sender, MouseButtonEventArgs args)
    {
        if (args.ClickCount != 2 || sender is not TextBlock { DataContext: FolderNode { IsRoot: false } node }) return;
        args.Handled = true;
        Editor.Selected = node;
        PriorityInput.Focus();
        PriorityInput.SelectAll();
    }

    private void EditorChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Editor.DuplicatesOnly))
            RefreshChildren(++_filterRevision, Editor.FilteredParents.Count);
        if (args.PropertyName == nameof(Editor.Draft))
        {
            RefreshPreview();
            RefreshBoundPriorities();
        }
        if (args.PropertyName == nameof(Editor.Valid))
        {
            ApplyCommand.NotifyCanExecuteChanged();
            ExportCommand.NotifyCanExecuteChanged();
        }
    }

    private void RefreshChildren(int revision, int remaining)
    {
        if (revision != _filterRevision || _session.IsCancellationRequested) return;
        // Preparation collected children before parents. Update parents first so
        // new containers bind straight to the current view.
        const int batchSize = 2048;
        var end = Math.Max(0, remaining - batchSize);
        while (remaining > end)
        {
            Editor.FilteredParents[--remaining].NotifyChildren();
            if (revision != _filterRevision) return;
        }
        if (end > 0)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => RefreshChildren(revision, end)));
    }

    private void RefreshBoundPriorities()
    {
        // Recycled containers read the latest value when bound. Collect the
        // live nodes first so a notification cannot change the traversal.
        var previous = _displayed;
        _displayed = Editor.Overrides;
        var bound = new HashSet<FolderNode>();
        if (Editor.Selected is { } selected) bound.Add(selected);
        Collect(Folders);
        foreach (var node in bound) node.RefreshSource(previous);

        void Collect(DependencyObject parent)
        {
            if (parent is TreeViewItem { DataContext: FolderNode node }) bound.Add(node);
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                Collect(VisualTreeHelper.GetChild(parent, i));
        }
    }

    private void RefreshPreview()
    {
        var previous = _preview;
        var request = new CancellationTokenSource();
        _preview = request;
        previous?.Cancel();
        _ready = false;
        After.Text = Strings["PriorityCalculating"];
        ApplyCommand.NotifyCanExecuteChanged();
        _ = PreviewAsync(request, Editor.Snapshot);
    }

    // Never consult the file system to estimate a draft. Use the same rule and complete
    // comparison as the All scope of the final confirmation, independent of the table filter.
    private async Task PreviewAsync(CancellationTokenSource request, Lazy<FolderPriorities> draft)
    {
        using (request)
        {
            var token = request.Token;
            try
            {
                if (draft != _original) await Task.Delay(150, token).ConfigureAwait(true);
                if (Before.Text.Length == 0) Before.Text = await EstimateAsync(_original, token).ConfigureAwait(true);
                var estimate = draft == _original ? Before.Text : await EstimateAsync(draft, token).ConfigureAwait(true);
                token.ThrowIfCancellationRequested();
                After.Text = estimate;
                _ready = true;
                ApplyCommand.NotifyCanExecuteChanged();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (!token.IsCancellationRequested) After.Text = ex.Message;
            }
            finally
            {
                if (ReferenceEquals(_preview, request)) _preview = null;
            }
        }
    }

    internal async Task<string> EstimateAsync(Lazy<FolderPriorities> draft, CancellationToken token)
    {
        var copies = Editor.Copies;
        var rule = _rule;
        var (files, groups, bytes) = await Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            var priorities = draft.Value;
            token.ThrowIfCancellationRequested();
            var plan = CleanupPlan.Create(copies.TakeWhile(_ => !token.IsCancellationRequested), rule: rule, priorities: priorities);
            token.ThrowIfCancellationRequested();
            return (plan.Items.Count, plan.Groups, plan.Items.Sum(item => item.File.Size ?? 0L));
        }, token).ConfigureAwait(true);
        token.ThrowIfCancellationRequested();
        return Strings.Format("Counts", files, groups) + Environment.NewLine + FileGroupHeader.FormatSize(bytes);
    }

    private void ShowPath(string? file)
    {
        LastFile = file;
        ProfilePath.Text = file == null ? Strings["PrioritySession"] : Strings.Format("ProfileFile", file);
        LocateCommand.NotifyCanExecuteChanged();
    }

    private async Task LocateAsync(object? parameter)
    {
        if (LastFile != null && !await _shell.TryShowInExplorerAsync(LastFile).ConfigureAwait(true) && IsVisible)
            ShowError(new IOException(Strings["ProfileMissing"]));
    }

    private async Task LoadAsync(object? parameter)
    {
        var dialog = new OpenFileDialog { Filter = Strings["ProfileFilter"], Title = Strings["PriorityLoad"] };
        if (dialog.ShowDialog(this) != true) return;
        var path = dialog.FileName;
        var editor = Editor;
        var profile = await RunFileActionAsync(() => editor.PrepareProfile(FolderProfileStore.Read(path).Folders)).ConfigureAwait(true);
        if (_session.IsCancellationRequested || !IsVisible) return;
        editor.Load(profile);
        ShowPath(path);
    }

    private async Task ExportAsync(object? parameter)
    {
        var dialog = new SaveFileDialog { Filter = Strings["ProfileFilter"], DefaultExt = ".json", Title = Strings["PrioritySaveAs"] };
        if (dialog.ShowDialog(this) != true) return;
        var path = dialog.FileName;
        var draft = Editor.Snapshot;
        await RunFileActionAsync(() => { _store.Export(path, draft.Value); return true; }).ConfigureAwait(true);
        ShowPath(path);
    }

    private async Task ApplyAsync(object? parameter)
    {
        var remember = Remember.IsChecked == true;
        var draft = Editor.Draft;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_session);
        _applying = request;
        var estimate = After.Text;
        After.Text = Strings["PriorityCalculating"];
        EditorPanel.IsEnabled = ProfilePanel.IsEnabled = Remember.IsEnabled = false;
        try
        {
            // Esc and the close button can still abandon the calculation. Save
            // the profile only after a complete, current result is available.
            var change = await _results.PreparePrioritiesAsync(draft, request.Token).ConfigureAwait(true);
            if (change == null || request.IsCancellationRequested) return;
            Saved = await RunFileActionAsync(() => _store.SaveAutomatic(Saved, draft, remember)).ConfigureAwait(true);
            if (remember) LastFile = _store.AutomaticPath;
            Prepared = change;
            _applying = null;
            DialogResult = true;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            _applying = null;
            After.Text = estimate;
            EditorPanel.IsEnabled = ProfilePanel.IsEnabled = Remember.IsEnabled = true;
        }
    }

    private async Task<T> RunFileActionAsync<T>(Func<T> action)
    {
        ContentPanel.IsEnabled = false;
        try { return await Task.Run(action).ConfigureAwait(true); }
        finally { ContentPanel.IsEnabled = true; }
    }

    private void ShowError(Exception ex) =>
        MessageBox.Show(this, ex is JsonException ? Strings["ProfileInvalid"] : ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
}
