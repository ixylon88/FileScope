using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using FileScope.App.ViewModels;

namespace FileScope.App;

public partial class OptionsWindow : Window
{
    private readonly OptionsViewModel _options;
    private readonly WindowPlacement _placement;
    private readonly ExplorerMenuSettings _explorerSettings;
    private bool _saving;

    public AsyncRelayCommand SaveCommand => field ??= new(_ => SaveAndCloseAsync(), ex => MessageBox.Show(this, ex.Message, Title));
    public RelayCommand CancelCommand => field ??= new(Close);
    internal bool ChangesSaved { get; private set; }
    internal bool RestoredDefaults { get; private set; }

    public OptionsWindow(OptionsViewModel options, ExplorerMenuRegistration? explorerMenu = null)
    {
        _options = options;
        InitializeComponent();
        _explorerSettings = new ExplorerMenuSettings(AppSettings, explorerMenu, () => SaveCommand.Execute(null));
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

    private async Task SaveAndCloseAsync()
    {
        var reset = AppSettings.ResetRequested;
        _saving = true;
        try
        {
            var save = reset ? _options.TryRestoreDefaultsAsync(write => _explorerSettings.CommitAsync(write, reset))
                : _options.TryCommitEditAsync(_placement.Capture(), _placement.OpeningPlacement, write => _explorerSettings.CommitAsync(write, reset));
            ChangesSaved = await _placement.WaitForDialogSaveAsync(save);
            RestoredDefaults = reset && ChangesSaved;
        }
        finally { _saving = false; }
        if (ChangesSaved) Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_saving) e.Cancel = true;
        if (!e.Cancel && !ChangesSaved) _options.CancelEdit(_placement.Capture(), _placement.OpeningPlacement);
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
