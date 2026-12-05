using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using FileScope.Shared.Localization;

namespace FileScope.Shared.Services;

/// <summary>Installs the process and UI handlers before WPF opens the splash screen or loads application resources.</summary>
public sealed partial class DesktopCrashHandler
{
    private readonly string _product;
    private readonly Lock _gate = new();
    private bool _reporting;

    private DesktopCrashHandler(string product) => _product = product;

    public static void Run(string product, Action start)
    {
        var handler = new DesktopCrashHandler(product);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            handler.Terminate(e.ExceptionObject as Exception, "AppDomain.UnhandledException");
        try
        {
            Dispatcher.CurrentDispatcher.UnhandledException += (_, e) =>
            {
                e.Handled = true;
                handler.Terminate(e.Exception, "Dispatcher.UnhandledException");
            };
            start();
        }
        catch (Exception error)
        {
            handler.Terminate(error, "Application entry point");
        }
    }

    private void Terminate(Exception? error, string origin)
    {
        // A second failing thread must not end the process while the first one is still reporting.
        lock (_gate)
        {
            if (_reporting) return;
            _reporting = true;
            var closing = _product + " encountered an error and must close.";
            try
            {
                var culture = CultureInfo.CurrentUICulture;
                if (LocalizationService.SharedText("CrashClosing", culture) is { } message)
                {
                    closing = string.Format(culture, message, _product);
                }
#if CI_CRASH_DIAGNOSTICS
                CiCrashReport.Show(_product, closing, error, origin);
#else
                ShowMessage(_product, closing);
#endif
            }
            catch (Exception)
            {
                // Even an early resource or diagnostic failure still gets the basic native dialog.
                ShowMessage(_product, closing);
            }
            finally
            {
                // Do not resume the dispatcher or run normal save/close actions after a fatal error.
                Environment.Exit(1);
            }
        }
    }

    internal static int ShowMessage(string product, string message, bool ask = false) =>
        MessageBoxW(0, message, product, 0x00010010u | (ask ? 4u : 0u)); // foreground, error, OK or Yes/No

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int MessageBoxW(nint owner, string text, string caption, uint type);
}
