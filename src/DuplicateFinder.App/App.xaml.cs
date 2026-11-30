using FileScope.Core.Files;
using System.Windows;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Files;
using DuplicateFinder.Core.Services;

namespace DuplicateFinder.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        LocalizationService.Instance.UseApplicationResources(typeof(App).Assembly);
        base.OnStartup(e);

        var settings = new SettingsStore();
        var preferences = settings.Load();
        var journalDirectory = FileOperationJournal.DirectoryFor("DuplicateFinder");
        var strings = LocalizationService.Instance;
        var theme = new ThemeService(this);
        strings.SetCulture(preferences.Language);
        Dispatcher.VerifyAccess();
        theme.Apply(preferences.Theme);

        MainWindow = new MainWindow(new ResultsViewModel(), new DuplicateScanner(),
            new CleanupService(new WindowsRecycleBin()), preferences, settings, theme, new FileShellService(), journalDirectory);
        OperationJournalReports.OnFirstRender(MainWindow, journalDirectory);
        MainWindow.Show();
    }
}
