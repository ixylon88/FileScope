using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DuplicateFinder.App.Presentation;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using Microsoft.Win32;

namespace DuplicateFinder.App;

public partial class OptionsWindow : Window
{
    public sealed class RootEditor(string path, string priority)
    {
        public string Path { get; } = path;
        public string Priority { get; set; } = priority;
    }

    private sealed class RootEditors : ObservableCollection<RootEditor>
    {
        internal void Append(List<RootEditor> additions)
        {
            if (additions.Count == 0) return;
            if (additions.Count == 1)
            {
                Add(additions[0]);
                return;
            }

            // WPF accepts a single Add or a Reset. Retain the collection and
            // existing editor instances so selection and pending edits survive.
            CheckReentrancy();
            ((List<RootEditor>)Items).AddRange(additions);
            OnPropertyChanged(new(nameof(Count)));
            OnPropertyChanged(new("Item[]"));
            OnCollectionChanged(new(NotifyCollectionChangedAction.Reset));
        }
    }

    private readonly RootEditors _roots = [];
    private CancellationTokenSource? _addingFolders;
    private readonly Func<SearchRoot[]> _loadSavedRoots;
    private readonly Func<Window, IReadOnlyList<string>?> _pickFolders;
    private static LocalizationService Strings => LocalizationService.Instance;
    private readonly WindowPlacement _placement;
    private readonly ExplorerMenuSettings _explorerSettings;
    private readonly ResultColumns _columns;
    private readonly Func<Window, string?, string?> _pickFileScope;
    private string? _fileScopePath;
    private string? _detectedPath;
    private bool _readingRoots, _saving;
    private CultureInfo _inputCulture = Strings.Culture;
    private string? _errorKey;
    private string? _errorDetail;

    internal event Action<Preferences>? PreviewChanged;
    internal event Func<Preferences, bool, Func<Preferences>>? PrepareSave;
    internal WindowPreferences? ChangedPlacement { get; private set; }
    internal WindowPreferences? OpeningPlacement => _placement.OpeningPlacement;
    internal bool UsesStartupItems { get; private set; }
    internal SearchRoot[] OpeningRoots { get; private set; }
    internal bool RestoredDefaults { get; private set; }
    public Preferences Result { get; private set; }

    public AsyncRelayCommand AddFoldersCommand => field ??= new(_ => AddFoldersAsync(), ShowUnexpectedError, _ => !UsesStartupItems && !_saving);
    public RelayCommand RemoveFoldersCommand => field ??= new(RemoveFolders,
        () => !UsesStartupItems && _addingFolders == null && RootsGrid?.SelectedItems.Count > 0);
    public AsyncRelayCommand UseSavedFoldersCommand => field ??= new(_ => UseSavedFoldersAsync(), ShowUnexpectedError, _ => UsesStartupItems);
    public AsyncRelayCommand SaveCommand => field ??= new(_ => SaveAndCloseAsync(), ShowUnexpectedError, _ => !_readingRoots && _addingFolders == null);
    public RelayCommand CloseCommand => field ??= new(Close);
    public RelayCommand ChooseFileScopeCommand => field ??= new(ChooseFileScope);

    public OptionsWindow(Preferences preferences) : this(preferences, FileScopeExecutable.Choose) { }

    internal OptionsWindow(Preferences preferences, Func<Window, string?, string?> pickFileScope,
        ExplorerMenuRegistration? explorerMenu = null, IReadOnlyList<SearchRoot>? startupItems = null,
        Func<SearchRoot[]>? loadSavedRoots = null, ResultColumns? columns = null,
        Func<Window, IReadOnlyList<string>?>? pickFolders = null)
    {
        OpeningRoots = preferences.Roots;
        _loadSavedRoots = loadSavedRoots ?? (() => preferences.Roots);
        _pickFolders = pickFolders ?? PickFolders;
        _pickFileScope = pickFileScope;
        _fileScopePath = preferences.FileScopePath;
        InitializeComponent();
        _columns = columns ?? new ResultColumns(preferences, Strings);
        ColumnEditor.DataContext = _columns;
        _explorerSettings = new ExplorerMenuSettings(AppSettings, explorerMenu, () => SaveCommand.Execute(null));
        AppSettings.MenuSpacing = preferences.MenuSpacing;
        if (_fileScopePath == null) _ = DetectFileScopeAsync();
        ShowFileScopePath();
        Result = preferences;
        _placement = new WindowPlacement(this, preferences.OptionsWindow ?? new WindowPreferences(Width: 730, Height: 800, Maximized: false));
        RootsGrid.ItemsSource = _roots;
        RootsGrid.SelectionChanged += (_, _) => RemoveFoldersCommand.NotifyCanExecuteChanged();
        SetStartupItems(startupItems);

        MinimumUnit.ItemsSource = MaximumUnit.ItemsSource = FileSizeInput.Units;
        MinimumUnit.SelectedValue = preferences.MinimumSizeUnit;
        MaximumUnit.SelectedValue = preferences.MaximumSizeUnit;
        MinimumSize.Text = FileSizeInput.Format(preferences.SizeRange.MinimumBytes, preferences.MinimumSizeUnit, Strings.Culture);
        MaximumSize.Text = FileSizeInput.Format(preferences.SizeRange.MaximumBytes, preferences.MaximumSizeUnit, Strings.Culture);

        foreach (var hash in Enum.GetValues<ChecksumAlgorithm>())
        {
            HashOptions.Children.Add(new CheckBox
            {
                Content = hash.ToString(),
                Tag = hash,
                IsEnabled = hash != ChecksumAlgorithm.SHA256,
                IsChecked = hash == ChecksumAlgorithm.SHA256 || preferences.Hashes.Contains(hash),
                Margin = new Thickness(0, 0, 14, 0)
            });
        }

        Embedded.IsChecked = preferences.Embedded;
        Catalogs.IsChecked = preferences.Catalogs;
        Online.IsChecked = preferences.Online;

        DisplayOptions.LanguageSelector.ItemsSource = Strings.Languages;
        DisplayOptions.LanguageSelector.SelectedValue = preferences.Language;

        DisplayOptions.ThemeSelector.ItemsSource = AppearanceOptions.Themes(Strings);
        DisplayOptions.ThemeSelector.SelectedValue = preferences.Theme;

        DisplayOptions.HashFormatSelector.ItemsSource = AppearanceOptions.HashFormats(Strings);
        DisplayOptions.HashFormatSelector.SelectedValue = preferences.HashFormat;

        DisplayOptions.LanguageSelector.SelectionChanged += Preview;
        DisplayOptions.ThemeSelector.SelectionChanged += Preview;
        DisplayOptions.HashFormatSelector.SelectionChanged += Preview;
        Strings.CultureChanged += UpdateLabels;
        Closed += (_, _) => Strings.CultureChanged -= UpdateLabels;
    }

    private Preferences DisplayChoices() => Result with
    {
        Language = (string)DisplayOptions.LanguageSelector.SelectedValue,
        Theme = (AppTheme)DisplayOptions.ThemeSelector.SelectedValue,
        HashFormat = (HashFormat)DisplayOptions.HashFormatSelector.SelectedValue
    };

    private void Preview(object sender, RoutedEventArgs e) => PreviewChanged?.Invoke(DisplayChoices());

    private void UpdateLabels(object? sender, EventArgs e)
    {
        ReformatSize(MinimumSize, (FileSizeUnit)MinimumUnit.SelectedValue);
        ReformatSize(MaximumSize, (FileSizeUnit)MaximumUnit.SelectedValue);
        _inputCulture = Strings.Culture;

        foreach (var theme in DisplayOptions.ThemeSelector.Items.Cast<FilterOption<AppTheme>>()) theme.RefreshLanguage();
        foreach (var format in DisplayOptions.HashFormatSelector.Items.Cast<FilterOption<HashFormat>>()) format.RefreshLanguage();
        foreach (var column in _columns.Columns) column.RefreshLanguage();
        ShowFileScopePath();
        UpdateErrorText();
    }

    private void ReformatSize(TextBox field, FileSizeUnit unit)
    {
        if (FileSizeInput.TryParse(field.Text, unit, _inputCulture, out var bytes))
            field.Text = FileSizeInput.Format(bytes, unit, Strings.Culture);
    }

    private void ChooseFileScope()
    {
        try
        {
            if (_pickFileScope(this, _fileScopePath) is not { } path) return;
            _fileScopePath = path;
            ShowFileScopePath();
            if (_errorKey == "ChooseFileScope")
            {
                _errorKey = null;
                DialogFooter.ErrorText = "";
            }
        }
        catch (InvalidDataException) { ShowError("ChooseFileScope"); }
    }

    private async Task DetectFileScopeAsync()
    {
        _detectedPath = await Task.Run(() => FileScopeExecutable.Resolve(null)).ConfigureAwait(true);
        ShowFileScopePath();
    }

    private void ShowFileScopePath() =>
        FileScopePathText.Text = _fileScopePath ?? _detectedPath ?? Strings["FileScopePathUnset"];

    private void ShowUnexpectedError(Exception ex) => MessageBox.Show(this, ex.Message, Title);

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_saving) e.Cancel = true;
        if (e.Cancel || DialogResult == true) return;
        _addingFolders?.Cancel();
        var placement = _placement.Capture();
        if (placement != _placement.OpeningPlacement)
            ChangedPlacement = placement;
    }

    private void SetStartupItems(IReadOnlyList<SearchRoot>? items)
    {
        UsesStartupItems = items is { Count: > 0 };
        StartupItemsGrid.ItemsSource = items;
        StartupItemsPanel.Visibility = UsesStartupItems ? Visibility.Visible : Visibility.Collapsed;
        SavedFoldersPanel.Visibility = UsesStartupItems ? Visibility.Collapsed : Visibility.Visible;
        SearchTab.SetBinding(HeaderedContentControl.HeaderProperty, LocExtension.CreateBinding(UsesStartupItems ? "StartupItems" : "SearchFolders"));
        if (!UsesStartupItems)
        {
            var culture = Strings.Culture;
            _roots.Append(OpeningRoots.Select(root => new RootEditor(root.Path, root.Priority.ToString(culture))).ToList());
        }
        UseSavedFoldersCommand.NotifyCanExecuteChanged();
        AddFoldersCommand.NotifyCanExecuteChanged();
        RemoveFoldersCommand.NotifyCanExecuteChanged();
    }

    private async Task UseSavedFoldersAsync()
    {
        _readingRoots = true;
        SaveCommand.NotifyCanExecuteChanged();
        try { OpeningRoots = await Task.Run(_loadSavedRoots).ConfigureAwait(true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ShowError("SavedFoldersReadError", ex.Message);
            return;
        }

        finally { _readingRoots = false; SaveCommand.NotifyCanExecuteChanged(); }
        if (!IsVisible) return;
        SetStartupItems(null);
        if (_errorKey == "SavedFoldersReadError")
        {
            _errorKey = null;
            DialogFooter.ErrorText = "";
        }
    }

    private static string[]? PickFolders(Window owner)
    {
        var picker = new OpenFolderDialog { Multiselect = true, Title = Strings["Add"] };
        return picker.ShowDialog(owner) == true ? picker.FolderNames : null;
    }

    private async Task AddFoldersAsync()
    {
        if (_pickFolders(this) is not { } paths) return;

        using var source = new CancellationTokenSource();
        var token = source.Token;
        SetFolderAddition(source);
        try
        {
            // Copy references in one pass. Only Path is read on the worker.
            // Priority edits stay on the original rows throughout preparation.
            var existing = _roots.ToArray();
            var additions = await Task.Run(() => PrepareFolders(existing, paths, token), token);
            // Even a fast worker must let pending input (including Close) run before publication.
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
            if (!token.IsCancellationRequested && IsVisible) _roots.Append(additions);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { SetFolderAddition(null); }
    }

    private void SetFolderAddition(CancellationTokenSource? source)
    {
        _addingFolders = source;
        // A factory reset also saves and closes this dialog.
        AppSettings.IsEnabled = source == null;
        RemoveFoldersCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
    }

    private static List<RootEditor> PrepareFolders(RootEditor[] existing, IReadOnlyList<string> paths, CancellationToken token)
    {
        var seen = new HashSet<string>(existing.Length + paths.Count, StringComparer.Ordinal);
        foreach (var root in existing)
        {
            token.ThrowIfCancellationRequested();
            seen.Add(root.Path);
        }
        var additions = new List<RootEditor>(paths.Count);
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            if (seen.Add(path)) additions.Add(new(path, "0"));
        }
        return additions;
    }

    private void RemoveFolders()
    {
        foreach (var root in RootsGrid.SelectedItems.Cast<RootEditor>().ToArray()) _roots.Remove(root);
    }

    private async Task<bool> TrySaveAsync(WindowPreferences placement, bool reset)
    {
        if (reset)
        {
            RestoredDefaults = await TrySavePreferencesAsync(new Preferences { Language = Strings.DefaultLanguage }, true);
            return RestoredDefaults;
        }

        if (!TryReadFolderEdits(out var roots)) return false;

        var minUnit = (FileSizeUnit)MinimumUnit.SelectedValue;
        var maxUnit = (FileSizeUnit)MaximumUnit.SelectedValue;
        if (!FileSizeInput.TryParse(MinimumSize.Text, minUnit, Strings.Culture, out var min))
        {
            ShowInputError("BadSize", MinimumSize);
            return false;
        }
        if (!FileSizeInput.TryParse(MaximumSize.Text, maxUnit, Strings.Culture, out var max))
        {
            ShowInputError("BadSize", MaximumSize);
            return false;
        }
        if (min > max)
        {
            ShowInputError("ReversedSizes", MinimumSize);
            return false;
        }

        return await TrySavePreferencesAsync(_columns.Capture(DisplayChoices()) with
        {
            OptionsWindow = placement,
            MenuSpacing = AppSettings.MenuSpacing,
            FileScopePath = _fileScopePath,
            Roots = roots,
            Hashes = HashOptions.Children.OfType<CheckBox>().Where(h => h.IsChecked == true).Select(h => (ChecksumAlgorithm)h.Tag).ToArray(),
            SizeRange = new FileSizeRange(min, max),
            MinimumSizeUnit = minUnit,
            MaximumSizeUnit = maxUnit,
            Embedded = Embedded.IsChecked == true,
            Catalogs = Catalogs.IsChecked == true,
            Online = Online.IsChecked == true
        }, false);
    }

    private bool TryReadFolderEdits(out SearchRoot[] roots)
    {
        roots = OpeningRoots;
        if (UsesStartupItems) return true;

        RootsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        RootsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var edited = new List<SearchRoot>(_roots.Count);
        foreach (var entry in _roots)
        {
            if (!int.TryParse(entry.Priority, NumberStyles.Integer, Strings.Culture, out var priority))
            {
                ShowInputError("BadPriority", RootsGrid);
                return false;
            }
            edited.Add(new(entry.Path, priority));
        }

        roots = edited.ToArray();
        return true;
    }

    private async Task<bool> TrySavePreferencesAsync(Preferences next, bool reset)
    {
        var write = PrepareSave?.Invoke(next, reset);
        var saved = next;
        try
        {
            if (!await _explorerSettings.CommitAsync(() => saved = write?.Invoke() ?? next, reset)) return false;
            Result = saved;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ShowError("SettingsSaveError", ex.Message);
            return false;
        }
    }

    private async Task SaveAndCloseAsync()
    {
        _saving = true;
        bool saved;
        try
        {
            var save = TrySaveAsync(_placement.Capture(), AppSettings.ResetRequested);
            saved = await _placement.WaitForDialogSaveAsync(save);
        }
        finally { _saving = false; }
        if (saved) DialogResult = true;
    }

    private void ShowInputError(string messageKey, UIElement field)
    {
        SearchTab.IsSelected = true;
        ShowError(messageKey);
        field.Focus();
    }

    private void ShowError(string key, string? detail = null)
    {
        _errorKey = key;
        _errorDetail = detail;
        UpdateErrorText();
    }

    private void UpdateErrorText()
    {
        if (_errorKey is { } key)
            DialogFooter.ErrorText = _errorDetail == null ? Strings[key] : $"{Strings[key]} {_errorDetail}";
    }
}
