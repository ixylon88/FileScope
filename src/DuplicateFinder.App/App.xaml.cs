using FileScope.Core.Files;
using System.Windows;
using System.Runtime.InteropServices;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Abstractions;
using DuplicateFinder.Core.Files;
using DuplicateFinder.Core.Services;

namespace DuplicateFinder.App;

public partial class App : Application
{
    internal SettingsStore Settings { private get; init; } = new();
    internal IDuplicateScanner Scanner { private get; init; } = new DuplicateScanner();
    internal IRecycleBin RecycleBin { private get; init; } = new WindowsRecycleBin();
    internal string JournalDirectory { private get; init; } = FileOperationJournal.DirectoryFor("DuplicateFinder");
    internal Task? StartupRecovery { get; private set; }

#pragma warning disable VSTHRD100 // WPF owns the startup event.
    protected override async void OnStartup(StartupEventArgs e)
#pragma warning restore VSTHRD100
    {
        LocalizationService.Instance.UseApplicationResources(typeof(App).Assembly);
        base.OnStartup(e);

        var preferences = await Task.Run(Settings.Load);
        var strings = LocalizationService.Instance;
        var theme = new ThemeService(this);
        strings.SetCulture(preferences.Language);
        theme.Apply(preferences.Theme);

        var window = new MainWindow(new ResultsViewModel(), Scanner,
            new CleanupService(RecycleBin), preferences, Settings, theme, new FileShellService(), JournalDirectory,
            explorerMenu: ExplorerMenuRegistration.DuplicateFinder);
        MainWindow = window;
        StartupRecovery = JournalRecovery.OnFirstRenderAsync(window, JournalDirectory);
        if (!ExplorerSelection.IsRequested(e.Args))
        {
            window.Show();
            return;
        }

        try
        {
            var paths = await ExplorerSelection.ReceiveAsync(ExplorerMenuRegistration.DuplicateFinder.ClassId);
            window.Show();
            await window.ScanExplorerSelectionAsync(paths);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or TimeoutException or COMException or UnauthorizedAccessException)
        {
            if (!window.IsVisible) window.Show();
            MessageBox.Show(window, strings.Format("ExplorerSelectionError", ex.Message), "DuplicateFinder", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}

internal static class Program
{
    [STAThread]
    private static void Main() => DesktopCrashHandler.Run("DuplicateFinder", App.Main);
}
