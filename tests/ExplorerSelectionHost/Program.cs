using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using FileScope.Shared.Services;

namespace ExplorerSelectionHost;

// An isolated local COM server. Tests use a fresh CLSID and never change either installed application's registration.
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var explorer = ExplorerSelection.IsRequested(args);
        var offset = explorer ? 1 : 0;
        var id = Guid.Parse(args[offset]);
        var directory = args[offset + 1];
        var report = Path.Combine(directory, Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ".json");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += (_, _) => _ = ShowSelectionAsync();
        return app.Run();

        async Task ShowSelectionAsync()
        {
            try
            {
                var selection = explorer ? await ExplorerSelection.ReceiveAsync(id) : [];
                var list = new ListBox { ItemsSource = selection };
                var window = new Window { Content = list, Width = 320, Height = 160, ShowActivated = false };
                window.Show();
                await File.WriteAllTextAsync(report + ".tmp", JsonSerializer.Serialize(list.Items.Cast<string>().ToArray()));
                File.Move(report + ".tmp", report);
                using var stop = EventWaitHandle.OpenExisting("FileScope.ExplorerTest." + id.ToString("N"));
                await Task.Run(() => stop.WaitOne(TimeSpan.FromSeconds(60)));
                app.Shutdown();
            }
            catch (Exception ex)
            {
                await File.WriteAllTextAsync(report + ".error", ex.ToString());
                app.Shutdown(1);
            }
        }
    }
}
