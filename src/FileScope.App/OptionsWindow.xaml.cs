using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using FileScope.App.ViewModels;

namespace FileScope.App;

public partial class OptionsWindow : Window
{
    private readonly OptionsViewModel _options;
    private readonly WindowPlacement _placement;
    private bool _saveRequested;
    private bool _resetRequested;

    public RelayCommand SaveCommand => field ??= new(SaveAndClose);
    public RelayCommand CancelCommand => field ??= new(Close);
    public RelayCommand ResetSettingsCommand => field ??= new(ResetSettings);
    internal bool ChangesSaved { get; private set; }
    internal bool RestoredDefaults { get; private set; }

    public OptionsWindow(OptionsViewModel options, ExplorerMenuRegistration? explorerMenu = null)
    {
        _options = options;
        InitializeComponent();
        ExplorerOptions.Open(explorerMenu);
        options.BeginEdit();
        DataContext = options;
        _placement = new WindowPlacement(this, options.OptionsWindowPreferences ?? new WindowPreferences(Width: 730, Height: 860, Maximized: false));
        options.ColumnOrderChanged += OnColumnOrderChanged;
        options.PropertyChanged += OnOptionChanged;
        Closed += (_, _) =>
        {
            options.ColumnOrderChanged -= OnColumnOrderChanged;
            options.PropertyChanged -= OnOptionChanged;
        };
    }

    private void SaveAndClose()
    {
        _saveRequested = true;
        try { Close(); }
        finally { _saveRequested = false; }
    }

    private void ResetSettings()
    {
        if (!ReportDialog.ConfirmFactoryReset(this)) return;
        _resetRequested = true;
        try { Close(); }
        finally { _resetRequested = false; }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;

        var placement = _placement.Capture();
        if (_resetRequested)
        {
            RestoredDefaults = ChangesSaved = ExplorerOptions.Commit(true, _options.TryRestoreDefaults);
            e.Cancel = !ChangesSaved;
        }
        else if (_saveRequested)
        {
            ChangesSaved = ExplorerOptions.Commit(false, () => _options.TryCommitEdit(placement, _placement.OpeningPlacement));
            e.Cancel = !ChangesSaved;
        }
        else
        {
            _options.CancelEdit(placement, _placement.OpeningPlacement);
        }
    }

    private void OnColumnOrderChanged(object? sender, EventArgs args) => RevealSelection();
    private void OnOptionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(OptionsViewModel.SelectedColumn)) RevealSelection();
    }
    private void RevealSelection() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
    {
        if (IsVisible && _options.SelectedColumn is { } selected) ColumnList.ScrollIntoView(selected);
    }));
}
