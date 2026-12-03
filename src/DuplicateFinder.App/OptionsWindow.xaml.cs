using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using DuplicateFinder.App.Presentation;
using DuplicateFinder.App.Services;
using DuplicateFinder.Core.Models;
using FileScope.Core.Models;
using Microsoft.Win32;

namespace DuplicateFinder.App;

public partial class OptionsWindow : Window
{
    public sealed class RootEditor(string path, string priority)
    {
        public string Path { get; } = path;
        public string Priority { get; set; } = priority;
    }

    private readonly ObservableCollection<RootEditor> _roots = [];
    private readonly Func<SearchRoot[]> _loadSavedRoots;
    private static LocalizationService Strings => LocalizationService.Instance;
    private readonly WindowPlacement _placement;
    private readonly Func<Window, string?, string?> _pickFileScope;
    private string? _fileScopePath;
    private CultureInfo _inputCulture = Strings.Culture;
    private string? _errorKey;
    private string? _errorDetail;

    internal event Action<Preferences>? PreviewChanged;
    internal event Func<Preferences, bool, Preferences>? Saving;
    internal WindowPreferences? ChangedPlacement { get; private set; }
    internal WindowPreferences? OpeningPlacement => _placement.OpeningPlacement;
    internal bool UsesStartupItems { get; private set; }
    internal SearchRoot[] OpeningRoots { get; private set; }
    internal bool RestoredDefaults { get; private set; }
    public Preferences Result { get; private set; }

    public RelayCommand AddFoldersCommand => field ??= new(AddFolders, () => !UsesStartupItems);
    public RelayCommand RemoveFoldersCommand => field ??= new(RemoveFolders, () => !UsesStartupItems && RootsGrid?.SelectedItems.Count > 0);
    public RelayCommand UseSavedFoldersCommand => field ??= new(UseSavedFolders, () => UsesStartupItems);
    public RelayCommand SaveCommand => field ??= new(SaveAndClose);
    public RelayCommand CloseCommand => field ??= new(Close);
    public RelayCommand ChooseFileScopeCommand => field ??= new(ChooseFileScope);

    public OptionsWindow(Preferences preferences) : this(preferences, FileScopeExecutable.Choose) { }

    internal OptionsWindow(Preferences preferences, Func<Window, string?, string?> pickFileScope,
        ExplorerMenuRegistration? explorerMenu = null, IReadOnlyList<SearchRoot>? startupItems = null, Func<SearchRoot[]>? loadSavedRoots = null)
    {
        OpeningRoots = preferences.Roots;
        _loadSavedRoots = loadSavedRoots ?? (() => preferences.Roots);
        _pickFileScope = pickFileScope;
        _fileScopePath = preferences.FileScopePath;
        InitializeComponent();
        AppSettings.Open(explorerMenu, SaveAndClose);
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
        AutoPathWidth.IsChecked = preferences.PathAutoWidth;

        DisplayOptions.LanguageSelector.ItemsSource = Strings.Languages;
        DisplayOptions.LanguageSelector.SelectedValue = preferences.Language;

        DisplayOptions.ThemeSelector.ItemsSource = AppearanceOptions.Themes(Strings);
        DisplayOptions.ThemeSelector.SelectedValue = preferences.Theme;

        DisplayOptions.HashFormatSelector.ItemsSource = AppearanceOptions.HashFormats(Strings);
        DisplayOptions.HashFormatSelector.SelectedValue = preferences.HashFormat;

        DisplayOptions.LanguageSelector.SelectionChanged += Preview;
        DisplayOptions.ThemeSelector.SelectionChanged += Preview;
        DisplayOptions.HashFormatSelector.SelectionChanged += Preview;
        AutoPathWidth.Checked += Preview;
        AutoPathWidth.Unchecked += Preview;
        Strings.CultureChanged += UpdateLabels;
        Closed += (_, _) => Strings.CultureChanged -= UpdateLabels;
    }

    private Preferences DisplayChoices() => Result with
    {
        Language = (string)DisplayOptions.LanguageSelector.SelectedValue,
        Theme = (AppTheme)DisplayOptions.ThemeSelector.SelectedValue,
        HashFormat = (HashFormat)DisplayOptions.HashFormatSelector.SelectedValue,
        PathAutoWidth = AutoPathWidth.IsChecked == true
    };

    private void Preview(object sender, RoutedEventArgs e) => PreviewChanged?.Invoke(DisplayChoices());

    private void UpdateLabels(object? sender, EventArgs e)
    {
        ReformatSize(MinimumSize, (FileSizeUnit)MinimumUnit.SelectedValue);
        ReformatSize(MaximumSize, (FileSizeUnit)MaximumUnit.SelectedValue);
        _inputCulture = Strings.Culture;

        foreach (var theme in DisplayOptions.ThemeSelector.Items.Cast<FilterOption<AppTheme>>()) theme.RefreshLanguage();
        foreach (var format in DisplayOptions.HashFormatSelector.Items.Cast<FilterOption<HashFormat>>()) format.RefreshLanguage();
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

    private void ShowFileScopePath() =>
        FileScopePathText.Text = FileScopeExecutable.Resolve(_fileScopePath) ?? _fileScopePath ?? Strings["FileScopePathUnset"];

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;

        var placement = _placement.Capture();
        if (DialogResult == true)
            e.Cancel = !TrySave(placement);
        else if (placement != _placement.OpeningPlacement)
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
            foreach (var root in OpeningRoots)
                _roots.Add(new RootEditor(root.Path, root.Priority.ToString(Strings.Culture)));
        }
        UseSavedFoldersCommand.NotifyCanExecuteChanged();
        AddFoldersCommand.NotifyCanExecuteChanged();
        RemoveFoldersCommand.NotifyCanExecuteChanged();
    }

    private void UseSavedFolders()
    {
        try { OpeningRoots = _loadSavedRoots(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ShowError("SavedFoldersReadError", ex.Message);
            return;
        }

        SetStartupItems(null);
        if (_errorKey == "SavedFoldersReadError")
        {
            _errorKey = null;
            DialogFooter.ErrorText = "";
        }
    }

    private void AddFolders()
    {
        var picker = new OpenFolderDialog { Multiselect = true, Title = Strings["Add"] };
        if (picker.ShowDialog(this) != true) return;
        foreach (var path in picker.FolderNames)
        {
            if (!_roots.Any(r => string.Equals(path, r.Path, StringComparison.Ordinal)))
            {
                _roots.Add(new(path, "0"));
            }
        }
    }

    private void RemoveFolders()
    {
        foreach (var root in RootsGrid.SelectedItems.Cast<RootEditor>().ToArray()) _roots.Remove(root);
    }

    private bool TrySave(WindowPreferences placement)
    {
        if (AppSettings.ResetRequested)
        {
            RestoredDefaults = TrySavePreferences(new Preferences { Language = Strings.DefaultLanguage });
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

        return TrySavePreferences(DisplayChoices() with
        {
            OptionsWindow = placement,
            FileScopePath = _fileScopePath,
            Roots = roots,
            Hashes = HashOptions.Children.OfType<CheckBox>().Where(h => h.IsChecked == true).Select(h => (ChecksumAlgorithm)h.Tag).ToArray(),
            SizeRange = new FileSizeRange(min, max),
            MinimumSizeUnit = minUnit,
            MaximumSizeUnit = maxUnit,
            Embedded = Embedded.IsChecked == true,
            Catalogs = Catalogs.IsChecked == true,
            Online = Online.IsChecked == true
        });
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

    private bool TrySavePreferences(Preferences next)
    {
        return AppSettings.Commit(SaveSettings);

        bool SaveSettings()
        {
            try { Result = Saving?.Invoke(next, AppSettings.ResetRequested) ?? next; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                ShowError("SettingsSaveError", ex.Message);
                return false;
            }
            return true;
        }
    }

    private void SaveAndClose() => DialogResult = true;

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
