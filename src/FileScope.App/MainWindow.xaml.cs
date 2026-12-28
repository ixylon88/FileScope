using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using FileScope.App.Behaviors;
using FileScope.App.ViewModels;

namespace FileScope.App;

public partial class MainWindow : Window
{
    private readonly OptionsViewModel _options;
    private readonly WindowPlacement _placement;
    private readonly ExplorerMenuRegistration? _explorerMenu;

    public RelayCommand OptionsCommand => field ??= new(OpenOptions);
    public RelayCommand AboutCommand => field ??= new(OpenAbout);

    public MainWindow(MainViewModel viewModel, ExplorerMenuRegistration? explorerMenu = null)
    {
        _options = viewModel.Options;
        _explorerMenu = explorerMenu;

        InitializeComponent();
        FileDetailsLoader.Attach(DetailsPanel);
        ShortcutsDialog.BindHelp(this, CreateShortcutsDialog);
        ResultsGrid.LoadingRow += (_, args) =>
        {
            if (args.Row.Item is FileRowViewModel row) viewModel.SetRowRealized(row, true);
        };
        ResultsGrid.UnloadingRow += (_, args) =>
        {
            if (args.Row.Item is FileRowViewModel row) viewModel.SetRowRealized(row, false);
        };
        DataContext = viewModel;
        _placement = new WindowPlacement(this, _options.WindowPreferences, centerOnWorkArea: true);
        Closed += (_, _) =>
        {
            DataContext = null;
            viewModel.Dispose();
        };
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        _placement.SaveBeforeClosing(e, (DataContext as MainViewModel)?.ActiveJob, (placement, opened) =>
        {
            _options.SaveWindowPreferences(placement, opened);
            return _options.PendingWrites;
        });
    }

    private void OnResultsGridLoaded(object sender, RoutedEventArgs args) => DataGridScrollFix.Apply(ResultsGrid);

    private void OnResultsSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        // Ignore selection events bubbling from the signature ComboBoxes.
        if (ReferenceEquals(args.OriginalSource, ResultsGrid)) UpdateSelectedRows();
    }

    private void OnResultsContextMenuOpening(object sender, ContextMenuEventArgs args)
    {
        FileRowContextMenu.SelectTargetRow(ResultsGrid, (DataGridRow)sender);
        UpdateSelectedRows();
    }

    private void UpdateSelectedRows()
    {
        if (DataContext is MainViewModel viewModel)
            viewModel.SetSelectedRows(ResultsGrid.SelectedItems.Cast<FileRowViewModel>());
    }

    private void OpenOptions()
    {
        var restoreWidths = ColumnLayoutBehavior.CaptureWidths(ResultsGrid);
        var dialog = new OptionsWindow(_options, _explorerMenu) { Owner = this };
        dialog.ShowDialog();
        if (dialog.RestoredDefaults) _placement.RestoreDefaults();
        if (!dialog.ChangesSaved) restoreWidths();
    }

    private ShortcutsDialog CreateShortcutsDialog() =>
        WindowPlacement.RememberDialogSize(ShortcutsWindow.Create(height: 760),
            _options.ShortcutsWindowPreferences, _options.SaveShortcutsWindowPreferences);

    private void OpenAbout()
    {
        var dialog = WindowPlacement.RememberDialogSize(AboutWindow.Create(height: 720),
            _options.AboutWindowPreferences, _options.SaveAboutWindowPreferences);
        dialog.Owner = this;
        dialog.ShowDialog();
    }

}
