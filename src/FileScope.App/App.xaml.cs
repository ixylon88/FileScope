using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using FileScope.App.Services;
using FileScope.App.ViewModels;
using FileScope.Core.Abstractions;
using FileScope.Core.Checksums;
using FileScope.Core.Services;
using FileScope.Core.Signatures;
using FileScope.Core.Metadata;
using FileScope.Core.Files;
using FileScope.Core.Export;

namespace FileScope.App;

public partial class App : Application
{
    internal IPreferencesStore Settings { private get; init; } = new PreferencesStore(PreferencesStore.DefaultPath);
    internal IFileAnalysisService? Analysis { private get; init; }
    internal IFileMoveService FileMover { private get; init; } = new FileMoveService();
    internal string JournalDirectory { private get; init; } = FileOperationJournal.DirectoryFor("FileScope");
    internal Task? StartupRecovery { get; private set; }

#pragma warning disable VSTHRD100 // WPF owns this event. Read the incoming selection before the window accepts input.
    protected override async void OnStartup(StartupEventArgs e)
#pragma warning restore VSTHRD100
    {
        LocalizationService.Instance.UseApplicationResources(typeof(App).Assembly);
        base.OnStartup(e);
        // Composition root: concrete dependencies are assembled only here.
        var checksumService = new StreamChecksumService(new ChecksumStrategyFactory());
        var analysis = Analysis ?? new FileAnalysisService(checksumService, new WindowsAuthenticodeInspector(),
            new FilePropertiesInspector(), new PeHeaderInspector());
        var strings = LocalizationService.Instance;
        var options = await OptionsViewModel.LoadAsync(strings, Settings, new ThemeService(this));
        var viewModel = new MainViewModel(analysis, new FilePickerService(), strings, options,
            new FolderScanner(), new ResultExporter([new CsvExportStrategy(), new JsonExportStrategy()]),
            new ConfirmationService(), new FileShellService(), FileMover, new FileMoveReportService(), JournalDirectory);
        var window = new MainWindow(viewModel, ExplorerMenuRegistration.FileScope);
        MainWindow = window;
        StartupRecovery = JournalRecovery.OnFirstRenderAsync(window, JournalDirectory);

        string[] paths = [];
        string? transferError = null;
        var fromExplorer = ExplorerSelection.IsRequested(e.Args);
        if (fromExplorer)
        {
            try { paths = await ExplorerSelection.ReceiveAsync(ExplorerMenuRegistration.FileScope.ClassId); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or TimeoutException or COMException or UnauthorizedAccessException)
            {
                transferError = strings.Format("ExplorerSelectionError", ex.Message);
            }
        }
        else if (e.Args is [FileSelectionTransfer.Argument, var token] && Guid.TryParseExact(token, "N", out var id))
        {
            try { paths = await FileSelectionTransfer.ReceiveAsync(id); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException
                or InvalidDataException or JsonException or TimeoutException)
            {
                transferError = strings.Format("SelectionImportError", ex.Message);
            }
        }

        window.Show();
        if (transferError != null)
            MessageBox.Show(window, transferError, "FileScope", MessageBoxButton.OK, MessageBoxImage.Error);
        else if (paths.Length > 0)
            (fromExplorer ? viewModel.DropFilesCommand : viewModel.BrowseCommand).Execute(paths);
    }
}

internal static class Program
{
    [STAThread]
    private static void Main() => DesktopCrashHandler.Run("FileScope", App.Main);
}
