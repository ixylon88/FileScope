using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using FileScope.App.Services;
using FileScope.Core.Export;

namespace FileScope.App.ViewModels;

public sealed class OptionsViewModel : ObservableObject, IDisposable
{
    private readonly LocalizationService _strings;
    private readonly IPreferencesStore _store;
    private readonly IThemeService _themeService;
    private readonly AppTheme _defaultTheme;
    private readonly IReadOnlyList<ColumnOption> _defaults;
    private readonly ObservableCollection<ColumnOption> _columns;
    private LanguageOption _selectedLanguage;
    private FilterOption<HashFormat> _selectedHashFormat;
    private FilterOption<CsvDelimiter> _selectedCsvDelimiter;
    private FilterOption<AppTheme> _selectedTheme;
    private ColumnOption? _selectedColumn;
    private string? _settingsErrorKey;
    private bool _updatingExportSelection;
    private bool _pathAutoWidth;
    private DialogValues? _beforeEdit;
    private UserPreferences _lastSaved;

    private sealed record DialogValues(LanguageOption Language, FilterOption<AppTheme> Theme,
        FilterOption<HashFormat> HashFormat, FilterOption<CsvDelimiter> CsvDelimiter, bool PathAutoWidth,
        string[] ColumnOrder, string[] ExportColumns, ColumnOption? SelectedColumn);

    internal event Action<AnalysisPreferences>? AnalysisRestored;
    public event EventHandler? HashFormatChanged;
    public event EventHandler? ColumnOrderChanged;
    public event EventHandler? ExportSelectionChanged;
    public ReadOnlyObservableCollection<ColumnOption> Columns { get; }
    public IReadOnlyList<LanguageOption> Languages => _strings.Languages;
    public IReadOnlyList<FilterOption<HashFormat>> HashFormats { get; }
    public IReadOnlyList<FilterOption<CsvDelimiter>> CsvDelimiters { get; }
    public IReadOnlyList<FilterOption<AppTheme>> Themes { get; }
    public string UiLanguage => _strings.Culture.IetfLanguageTag;
    public string SettingsError => _settingsErrorKey is null ? "" : _strings[_settingsErrorKey];
    public bool HasSettingsError => _settingsErrorKey is not null;
    public bool HasExportColumns => Columns.Any(column => column.IsExportSelected);
    public int WidthRevision { get; private set; }
    public WindowPreferences? WindowPreferences { get; private set; }
    public WindowPreferences? OptionsWindowPreferences { get; private set; }
    public WindowPreferences? AboutWindowPreferences { get; private set; }
    public WindowPreferences? ShortcutsWindowPreferences { get; private set; }
    public AnalysisPreferences AnalysisPreferences { get; private set; }

    public RelayCommand MoveUpCommand => field ??= new(() => MoveSelected(SelectedIndex - 1), () => CanMoveUp);
    public RelayCommand MoveDownCommand => field ??= new(() => MoveSelected(SelectedIndex + 1), () => CanMoveDown);
    public RelayCommand MoveFirstCommand => field ??= new(() => MoveSelected(0), () => CanMoveUp);
    public RelayCommand MoveLastCommand => field ??= new(() => MoveSelected(Columns.Count - 1), () => CanMoveDown);

    public RelayCommand ResetOrderCommand => field ??= new(ResetColumnOrder);
    public RelayCommand FitColumnsCommand => field ??= new(RequestColumnSizing);
    public RelayCommand SelectAllExportColumnsCommand => field ??= new(() => SetExportSelection(_ => true));
    public RelayCommand ClearExportColumnsCommand => field ??= new(() => SetExportSelection(_ => false));

    public OptionsViewModel(LocalizationService strings, IPreferencesStore store, IThemeService themes)
        : this(strings, store, themes, ReadSettings(store)) { }

    internal static async Task<OptionsViewModel> LoadAsync(LocalizationService strings, IPreferencesStore store, IThemeService themes)
    {
        var initial = await Task.Run(() => ReadSettings(store)).ConfigureAwait(true);
        return new(strings, store, themes, initial);
    }

    private static (UserPreferences Saved, string? Error) ReadSettings(IPreferencesStore store)
    {
        try { return (store.Load(), null); }
        catch (Exception ex) when (IsSettingsFailure(ex)) { return (new(), "SettingsLoadError"); }
    }

    private OptionsViewModel(LocalizationService strings, IPreferencesStore store, IThemeService themes,
        (UserPreferences Saved, string? Error) initial)
    {
        _strings = strings;
        _store = store;
        var (saved, error) = initial;
        _settingsErrorKey = error;
        _pathAutoWidth = saved.PathAutoWidth;
        WindowPreferences = saved.Window;
        OptionsWindowPreferences = saved.OptionsWindow;
        AboutWindowPreferences = saved.AboutWindow;
        ShortcutsWindowPreferences = saved.ShortcutsWindow;
        AnalysisPreferences = saved.Analysis ?? new AnalysisPreferences();
        _themeService = themes;
        _defaultTheme = themes.CurrentTheme;
        Themes = AppearanceOptions.Themes(strings);
        HashFormats = AppearanceOptions.HashFormats(strings);
        CsvDelimiters = Enum.GetValues<CsvDelimiter>()
            .Select(delimiter => new FilterOption<CsvDelimiter>(delimiter, "CsvDelimiter_" + delimiter, strings)).ToArray();
        _defaults = ColumnOption.CreateDefaults(strings);

        var values = ReadDialogValues(saved, strings.Culture.Name);
        _selectedLanguage = values.Language;
        _selectedTheme = values.Theme;
        _selectedHashFormat = values.HashFormat;
        _selectedCsvDelimiter = values.CsvDelimiter;
        _columns = new ObservableCollection<ColumnOption>(NormalizeOrder(values.ColumnOrder));
        Columns = new ReadOnlyObservableCollection<ColumnOption>(_columns);
        var exported = values.ExportColumns.ToHashSet(StringComparer.Ordinal);
        foreach (var column in Columns)
        {
            column.IsExportSelected = exported.Contains(column.Id);
            column.PropertyChanged += OnColumnPropertyChanged;
        }
        _selectedColumn = values.SelectedColumn;
        strings.SetCulture(_selectedLanguage.CultureName);
        strings.CultureChanged += OnCultureChanged;
        _themeService.Apply(_selectedTheme.Value);
        _lastSaved = Snapshot(CaptureDialogValues(), OptionsWindowPreferences);
    }

    private DialogValues ReadDialogValues(UserPreferences saved, string fallbackLanguage)
    {
        var order = NormalizeOrder(saved.ColumnOrder).ToArray();
        var language = Languages.FirstOrDefault(option => option.CultureName == saved.Language)
            ?? Languages.Single(option => option.CultureName == fallbackLanguage);
        var ids = order.Select(column => column.Id).ToArray();
        return new DialogValues(language, FindOption(Themes, saved.Theme, _defaultTheme),
            FindOption(HashFormats, saved.HashFormat, HashFormat.HexUpper),
            FindOption(CsvDelimiters, saved.CsvDelimiter, CsvDelimiter.Semicolon), saved.PathAutoWidth,
            ids, saved.ExportColumns ?? ids, order[0]);
    }

    private static FilterOption<T> FindOption<T>(IReadOnlyList<FilterOption<T>> choices, string? stored, T fallback)
        where T : struct, Enum
    {
        var value = Enum.TryParse<T>(stored, out var parsed) && Enum.IsDefined(parsed) ? parsed : fallback;
        return choices.Single(option => option.Value.Equals(value));
    }

    // The modal dialog previews the same model used by the table. Keep a value snapshot, including
    // copies of both column lists, so the views can keep their bindings throughout a rollback.
    internal void BeginEdit()
    {
        if (_beforeEdit != null) throw new InvalidOperationException("An options dialog is already open.");
        _beforeEdit = CaptureDialogValues();
    }

    internal async Task<bool> TryCommitEditAsync(WindowPreferences placement, WindowPreferences? opened = null, Func<Action, Task<bool>>? commit = null)
    {
        if (_beforeEdit == null) throw new InvalidOperationException("No options dialog is open.");
        var previous = opened == null ? _lastSaved : _lastSaved with { OptionsWindow = opened };
        if (!await TryWriteEditAsync(Snapshot(CaptureDialogValues(), placement), previous, false, commit).ConfigureAwait(true)) return false;

        OptionsWindowPreferences = placement;
        _beforeEdit = null;
        return true;
    }

    internal void CancelEdit(WindowPreferences placement, WindowPreferences? opened = null)
    {
        var original = _beforeEdit ?? throw new InvalidOperationException("No options dialog is open.");
        ApplyDialogValues(original);
        _beforeEdit = null;
        if (OptionsWindowPreferences != placement || (opened != null && opened != placement) || HasSettingsError)
            SaveOptionsWindowPreferences(placement, opened);
    }

    internal async Task<bool> TryRestoreDefaultsAsync(Func<Action, Task<bool>>? commit = null)
    {
        if (_beforeEdit == null) throw new InvalidOperationException("No options dialog is open.");
        var defaults = new UserPreferences();
        if (!await TryWriteEditAsync(defaults, _lastSaved, true, commit).ConfigureAwait(true)) return false;

        WindowPreferences = OptionsWindowPreferences = AboutWindowPreferences = ShortcutsWindowPreferences = null;
        AnalysisPreferences = new AnalysisPreferences();
        ApplyDialogValues(ReadDialogValues(defaults, _strings.DefaultLanguage));
        _lastSaved = Snapshot(CaptureDialogValues(), OptionsWindowPreferences);
        AnalysisRestored?.Invoke(AnalysisPreferences);
        _beforeEdit = null;
        return true;
    }

    private void ApplyDialogValues(DialogValues values)
    {
        SelectedTheme = values.Theme;
        SelectedLanguage = values.Language;
        SelectedHashFormat = values.HashFormat;
        SelectedCsvDelimiter = values.CsvDelimiter;
        PathAutoWidth = values.PathAutoWidth;

        SetColumnOrder(values.ColumnOrder);
        var exported = values.ExportColumns.ToHashSet(StringComparer.Ordinal);
        SetExportSelection(column => exported.Contains(column.Id));
        SelectedColumn = values.SelectedColumn;
    }

    public bool PathAutoWidth
    {
        get => _pathAutoWidth;
        set { if (SetProperty(ref _pathAutoWidth, value)) Save(); }
    }

    public LanguageOption SelectedLanguage
    {
        get => _selectedLanguage;
        set
        {
            if (value is null || !Languages.Contains(value) || !SetProperty(ref _selectedLanguage, value)) return;
            _strings.SetCulture(value.CultureName);
            Save();
        }
    }
    public FilterOption<HashFormat> SelectedHashFormat
    {
        get => _selectedHashFormat;
        set
        {
            if (value is null || !HashFormats.Contains(value) || !SetProperty(ref _selectedHashFormat, value)) return;
            HashFormatChanged?.Invoke(this, EventArgs.Empty);
            RequestColumnSizing();
            Save();
        }
    }
    public FilterOption<CsvDelimiter> SelectedCsvDelimiter
    {
        get => _selectedCsvDelimiter;
        set
        {
            if (value is null || !CsvDelimiters.Contains(value) || !SetProperty(ref _selectedCsvDelimiter, value)) return;
            Save();
        }
    }
    public FilterOption<AppTheme> SelectedTheme
    {
        get => _selectedTheme;
        set
        {
            if (value is null || !Themes.Contains(value) || value == _selectedTheme) return;
            _themeService.Apply(value.Value);
            SetProperty(ref _selectedTheme, value);
            Save();
        }
    }
    public ColumnOption? SelectedColumn
    {
        get => _selectedColumn;
        set
        {
            if (SetProperty(ref _selectedColumn, value)) NotifyMoveCommands();
        }
    }
    private int SelectedIndex => SelectedColumn is null ? -1 : _columns.IndexOf(SelectedColumn);

    public void SetColumnOrder(IEnumerable<string>? ids)
    {
        var ordered = NormalizeOrder(ids).ToArray();
        if (_columns.SequenceEqual(ordered)) return;
        var selected = SelectedColumn;
        for (var index = 0; index < ordered.Length; index++)
        {
            var oldIndex = _columns.IndexOf(ordered[index]);
            if (oldIndex != index) _columns.Move(oldIndex, index);
        }
        SelectedColumn = selected;
        NotifyMoveCommands();
        // Notify the view once, after the entire permutation is valid.
        ColumnOrderChanged?.Invoke(this, EventArgs.Empty);
        Save();
    }
    private IEnumerable<ColumnOption> NormalizeOrder(IEnumerable<string>? ids)
    {
        var available = _defaults.ToDictionary(column => column.Id, StringComparer.Ordinal);
        foreach (var id in ids ?? [])
            if (id is not null && available.Remove(id, out var column)) yield return column;
        foreach (var column in _defaults)
            if (available.ContainsKey(column.Id)) yield return column;
    }
    private bool CanMoveUp => SelectedIndex > 0;
    private bool CanMoveDown => SelectedIndex >= 0 && SelectedIndex < Columns.Count - 1;

    private void ResetColumnOrder() => SetColumnOrder(_defaults.Select(column => column.Id));

    private void MoveSelected(int target)
    {
        if (SelectedIndex < 0 || target < 0 || target >= Columns.Count) return;
        var order = Columns.Select(column => column.Id).ToList();
        var id = order[SelectedIndex];
        order.RemoveAt(SelectedIndex);
        order.Insert(target, id);
        SetColumnOrder(order);
    }
    public void RequestColumnSizing()
    {
        WidthRevision = unchecked(WidthRevision + 1);
        OnPropertyChanged(nameof(WidthRevision));
    }
    private void NotifyMoveCommands()
    {
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        MoveFirstCommand.NotifyCanExecuteChanged();
        MoveLastCommand.NotifyCanExecuteChanged();
    }
    public void SaveWindowPreferences(WindowPreferences window, WindowPreferences? opened = null) =>
        SaveWindowPreferences(window, value => WindowPreferences = value,
            opened == null ? _lastSaved : _lastSaved with { Window = opened });

    public void SaveOptionsWindowPreferences(WindowPreferences window, WindowPreferences? opened = null) =>
        SaveWindowPreferences(window, value => OptionsWindowPreferences = value,
            opened == null ? _lastSaved : _lastSaved with { OptionsWindow = opened });

    public void SaveAboutWindowPreferences(WindowPreferences window) =>
        SaveWindowPreferences(window, value => AboutWindowPreferences = value);

    public void SaveShortcutsWindowPreferences(WindowPreferences window) =>
        SaveWindowPreferences(window, value => ShortcutsWindowPreferences = value);

    private void SaveWindowPreferences(WindowPreferences window, Action<WindowPreferences> assign, UserPreferences? baseline = null)
    {
        if (!double.IsFinite(window.Width) || !double.IsFinite(window.Height)
            || window.Width <= 0 || window.Height <= 0)
        {
            return;
        }

        assign(window);
        SaveIndependentSettings(baseline);
    }

    public void SaveAnalysisPreferences(AnalysisPreferences analysis)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        if (AnalysisPreferences == analysis) return;
        AnalysisPreferences = analysis;
        SaveIndependentSettings();
    }

    private void SetExportSelection(Func<ColumnOption, bool> selected)
    {
        _updatingExportSelection = true;
        var changed = false;
        try
        {
            foreach (var column in Columns)
            {
                var value = selected(column);
                if (column.IsExportSelected == value) continue;
                column.IsExportSelected = value;
                changed = true;
            }
        }
        finally { _updatingExportSelection = false; }
        if (changed) NotifyExportSelection();
    }

    private void OnColumnPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!_updatingExportSelection && args.PropertyName == nameof(ColumnOption.IsExportSelected))
            NotifyExportSelection();
    }

    private void NotifyExportSelection()
    {
        OnPropertyChanged(nameof(HasExportColumns));
        ExportSelectionChanged?.Invoke(this, EventArgs.Empty);
        Save();
    }

    private DialogValues CaptureDialogValues() => new(SelectedLanguage, SelectedTheme, SelectedHashFormat,
        SelectedCsvDelimiter, PathAutoWidth, Columns.Select(column => column.Id).ToArray(),
        Columns.Where(column => column.IsExportSelected).Select(column => column.Id).ToArray(), SelectedColumn);

    private void Save()
    {
        if (_beforeEdit == null) TryWrite(CaptureDialogValues(), OptionsWindowPreferences);
    }

    // A write originating outside the dialog must never include its unfinished edits.
    private void SaveIndependentSettings(UserPreferences? baseline = null) =>
        TryWrite(Snapshot(_beforeEdit ?? CaptureDialogValues(), OptionsWindowPreferences), previous: baseline);

    private bool TryWrite(DialogValues values, WindowPreferences? placement) => TryWrite(Snapshot(values, placement));

    private UserPreferences Snapshot(DialogValues values, WindowPreferences? placement) =>
        new()
        {
            Theme = values.Theme.Value.ToString(),
            Language = values.Language.CultureName,
            HashFormat = values.HashFormat.Value.ToString(),
            ColumnOrder = values.ColumnOrder,
            PathAutoWidth = values.PathAutoWidth,
            ExportColumns = values.ExportColumns,
            CsvDelimiter = values.CsvDelimiter.Value.ToString(),
            Window = WindowPreferences,
            OptionsWindow = placement,
            AboutWindow = AboutWindowPreferences,
            ShortcutsWindow = ShortcutsWindowPreferences,
            Analysis = AnalysisPreferences
        };

    private async Task<bool> TryWriteEditAsync(UserPreferences preferences, UserPreferences previous, bool reset,
        Func<Action, Task<bool>>? commit)
    {
        void Write()
        {
            if (reset) _store.Save(preferences);
            else _store.SaveChanges(previous, preferences);
        }

        try
        {
            if (commit == null) await Task.Run(Write).ConfigureAwait(true);
            else if (!await commit(Write).ConfigureAwait(true)) return false;
            return FinishWrite(preferences);
        }
        catch (Exception ex) when (IsSettingsFailure(ex)) { return FinishWrite(null); }
    }

    private bool TryWrite(UserPreferences preferences, UserPreferences? previous = null)
    {
        try { _store.SaveChanges(previous ?? _lastSaved, preferences); }
        catch (Exception ex) when (IsSettingsFailure(ex)) { return FinishWrite(null); }
        return FinishWrite(preferences);
    }

    private bool FinishWrite(UserPreferences? saved)
    {
        // Keep this instance's baseline. Remote changes have not been made in its UI.
        if (saved != null) _lastSaved = saved;
        _settingsErrorKey = saved == null ? "SettingsSaveError" : null;
        OnPropertyChanged(nameof(SettingsError));
        OnPropertyChanged(nameof(HasSettingsError));
        return saved != null;
    }

    private static bool IsSettingsFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or JsonException or System.Security.SecurityException;
    private void OnCultureChanged(object? sender, EventArgs args)
    {
        _selectedLanguage = Languages.Single(language => language.CultureName == _strings.Culture.Name);
        OnPropertyChanged(nameof(SelectedLanguage));
        foreach (var column in Columns) column.RefreshLanguage();
        foreach (var option in HashFormats) option.RefreshLanguage();
        foreach (var option in CsvDelimiters) option.RefreshLanguage();
        foreach (var option in Themes) option.RefreshLanguage();
        OnPropertyChanged(nameof(SettingsError));
        OnPropertyChanged(nameof(UiLanguage));
        RequestColumnSizing();
    }
    public void Dispose()
    {
        _strings.CultureChanged -= OnCultureChanged;
        foreach (var column in Columns) column.PropertyChanged -= OnColumnPropertyChanged;
    }
}
