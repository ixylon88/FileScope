using System.Windows;
using FileScope.App.Services;
using FileScope.App.ViewModels;
using FileScope.Core.Checksums;
using FileScope.Core.Services;
using FileScope.Core.Signatures;
using FileScope.Core.Metadata;
using FileScope.Core.Files;
using FileScope.Core.Export;

namespace FileScope.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        LocalizationService.Instance.UseApplicationResources(typeof(App).Assembly);
        base.OnStartup(e);
        // Composition root: concrete dependencies are assembled only here.
        var checksumService = new StreamChecksumService(new ChecksumStrategyFactory());
        var analysis = new FileAnalysisService(checksumService, new WindowsAuthenticodeInspector(),
            new FilePropertiesInspector(), new PeHeaderInspector());
        var journalDirectory = FileOperationJournal.DirectoryFor("FileScope");
        var strings = LocalizationService.Instance;
        var options = new OptionsViewModel(strings, new PreferencesStore(PreferencesStore.DefaultPath), new ThemeService(this));
        var viewModel = new MainViewModel(analysis, new FilePickerService(), strings, options,
            new FolderScanner(), new ResultExporter([new CsvExportStrategy(), new JsonExportStrategy()]),
            new ConfirmationService(), new FileShellService(), new FileMoveService(), new FileMoveReportService(), journalDirectory);
        var window = new MainWindow(viewModel);
        MainWindow = window;
        OperationJournalReports.OnFirstRender(window, journalDirectory);
        window.Show();
    }
}
