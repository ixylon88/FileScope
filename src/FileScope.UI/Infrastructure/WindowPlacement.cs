using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace FileScope.UI.Infrastructure;

/// <summary>Restores the normal size and remembers the last non-minimized state.</summary>
public sealed partial class WindowPlacement
{
    private readonly Window _window;
    private readonly WindowPreferences _defaults;
    private readonly bool _centerOnWorkArea;
    private WindowState _lastVisibleState;
    private bool _savingOnClose;
    private bool _readyToClose;
    private bool _closed;
    public WindowPreferences? OpeningPlacement { get; private set; }

    public WindowPlacement(Window window, WindowPreferences? saved, bool centerOnWorkArea = false)
    {
        _window = window;
        _defaults = new(window.Width, window.Height, window.WindowState == WindowState.Maximized);
        _centerOnWorkArea = centerOnWorkArea;
        if (centerOnWorkArea) window.WindowStartupLocation = WindowStartupLocation.Manual;
        Apply(saved ?? _defaults);
        _lastVisibleState = window.WindowState;
        window.StateChanged += OnStateChanged;
        window.Closed += (_, _) => _closed = true;
        window.Loaded += (_, _) => OpeningPlacement ??= Capture();
    }

    public void RestoreDefaults()
    {
        Apply(_defaults);
        OpeningPlacement = Capture();
    }

    private void Apply(WindowPreferences placement)
    {
        _window.WindowState = WindowState.Normal;
        FitToWorkArea(_window, placement.Width, placement.Height);

        if (_centerOnWorkArea)
        {
            var work = SystemParameters.WorkArea;
            _window.Left = work.Left + (work.Width - _window.Width) / 2;
            _window.Top = work.Top + (work.Height - _window.Height) / 2;
        }

        if (placement.Maximized) _window.WindowState = WindowState.Maximized;
    }

    /// <summary>Uses the factory size as the fallback and saves the user's changes after the dialog closes.</summary>
    public static T RememberDialogSize<T>(T dialog, WindowPreferences? saved, Action<WindowPreferences> save)
        where T : Window
    {
        var placement = new WindowPlacement(dialog, saved);
        WindowPreferences? final = null;

        // Compare actual window bounds after first layout, including DPI rounding.
        // Closing still has RestoreBounds. Closed confirms that closing wasn't cancelled.
        dialog.Closing += (_, _) => final = placement.Capture();
        dialog.Closed += (_, _) =>
        {
            if (placement.OpeningPlacement is { } initial && final != null && initial != final) save(final);
        };
        return dialog;
    }

    internal static void FitToWorkArea(Window window, double? width = null, double? height = null)
    {
        var work = SystemParameters.WorkArea;
        var defaults = new WindowSize(window.Width, window.Height, window.MinWidth, window.MinHeight);
        var size = defaults.Fit(width, height, work.Width, work.Height);

        window.MinWidth = size.MinWidth;
        window.MinHeight = size.MinHeight;
        window.Width = size.Width;
        window.Height = size.Height;
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (_window.WindowState != WindowState.Minimized) _lastVisibleState = _window.WindowState;
    }

    public async Task<bool> WaitForDialogSaveAsync(Task<bool> save)
    {
        // Synchronous validation can leave focus in the field the user needs to correct.
        var handle = save.IsCompleted ? 0 : BlockInput();
        try { return await save.ConfigureAwait(true); }
        finally { RestoreInput(handle); }
    }

    /// <summary>Wait for the active job and the application's settings write before closing once.</summary>
    public void SaveBeforeClosing(CancelEventArgs args, WindowJob? job, Func<WindowPreferences, WindowPreferences?, Task> save)
    {
        if (args.Cancel || _readyToClose) return;
        if (_savingOnClose) { args.Cancel = true; return; }
        var pending = StopAndSaveAsync();
        if (pending.IsCompletedSuccessfully) return;
        args.Cancel = true;
        _savingOnClose = true;
        _ = FinishClosingAsync(pending);

        async Task StopAndSaveAsync()
        {
            if (job != null) await job.CancelForCloseAsync().ConfigureAwait(true);
            await save(Capture(), OpeningPlacement).ConfigureAwait(true);
        }
    }

    private async Task FinishClosingAsync(Task pending)
    {
        var handle = BlockInput();
        try
        {
            // A second Close is allowed only after WPF has left the first Closing event.
            await System.Windows.Threading.Dispatcher.Yield();
            await pending.ConfigureAwait(true);
            if (_closed || _window.Dispatcher.HasShutdownStarted) return;
            _readyToClose = true;
            _window.Close();
        }
        finally
        {
            _readyToClose = false;
            _savingOnClose = false;
            RestoreInput(handle);
        }
    }

    private nint BlockInput()
    {
        // Keep the Fluent controls in their current visual state while blocking keyboard and mouse input.
        var handle = new WindowInteropHelper(_window).Handle;
        // EnableWindow returns true if the HWND was already disabled, for example by a modal dialog.
        return handle != 0 && !EnableWindow(handle, false) ? handle : 0;
    }

    private void RestoreInput(nint handle)
    {
        if (handle != 0 && !_closed) EnableWindow(handle, true);
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnableWindow(nint handle, [MarshalAs(UnmanagedType.Bool)] bool enable);

    public WindowPreferences Capture()
    {
        // RestoreBounds holds the normal size while maximized and is empty before the first Show.
        var bounds = _window.RestoreBounds;
        return new(bounds.IsEmpty ? _window.Width : bounds.Width, bounds.IsEmpty ? _window.Height : bounds.Height,
            _lastVisibleState == WindowState.Maximized);
    }
}
