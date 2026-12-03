using System.Globalization;
using System.IO;
using System.Windows.Threading;

// DOTNET_STARTUP_HOOKS loads this test assembly only into the two child processes under test.
internal static class StartupHook
{
    internal const string Marker = "CrashProbe: controlled exception";
    internal const string ModeVariable = "FILESCOPE_TEST_FAULT";

    public static void Initialize()
    {
        var mode = Environment.GetEnvironmentVariable(ModeVariable);
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
        {
            if (mode == "dispatcher") ThrowProbe();

            var worker = new Thread(ThrowProbe);
            worker.Start();
            worker.Join(); // The production handler must also work when the UI thread cannot service a dialog.
        }));
    }

    private static void ThrowProbe()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        throw new InvalidOperationException(Marker, new IOException("inner exception marker"));
    }
}
