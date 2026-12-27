using System.Windows.Interop;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace FileScope.Ui.Tests;

/// <summary>
/// Owns the one WPF Application and its STA dispatcher for this test process.
/// The runner may select any scenario; none relies on another test's startup.
/// </summary>
internal static class WpfTestHost
{
    private sealed record Host(Application Application, Task Stopped);

    private static readonly Lock StartupLock = new();
    private static Task<Host>? _shared;

    private static Task<Host> GetHostAsync()
    {
        // Starting the background thread never waits for its dispatcher.
        lock (StartupLock) return _shared ??= StartAsync();
    }

    internal static void DrainLayout()
    {
        var frame = new DispatcherFrame();
        _ = Dispatcher.CurrentDispatcher.InvokeAsync(() => frame.Continue = false, DispatcherPriority.ApplicationIdle);
        Dispatcher.PushFrame(frame);
    }

    internal static void InspectOwnedDialogs(Window owner, Action<Window> inspect, Action run)
    {
        var inspections = new List<DispatcherOperation>();
        void OnEnterModal(object? sender, EventArgs args)
        {
            // Each ShowDialog starts its own dispatcher frame, including reports opened after a worker returns.
            inspections.Add(owner.Dispatcher.InvokeAsync(() =>
            {
                var dialog = owner.OwnedWindows.Cast<Window>().Single(window => window.IsVisible);
                try { inspect(dialog); }
                finally { if (dialog.IsVisible) dialog.Close(); }
            }, DispatcherPriority.ApplicationIdle));
        }

        ComponentDispatcher.EnterThreadModal += OnEnterModal;
        try { run(); }
        finally
        {
            ComponentDispatcher.EnterThreadModal -= OnEnterModal;
            foreach (var inspection in inspections) inspection.Abort();
        }

        // Surface assertions from the nested modal frame on the MSTest thread.
        foreach (var inspection in inspections) inspection.Task.GetAwaiter().GetResult();
    }

    internal static void CheckAtInputPriority(Action check)
    {
        var input = Dispatcher.CurrentDispatcher.InvokeAsync(check, DispatcherPriority.Input);
        PumpUntil(() => input.Task.IsCompleted, drainLayout: false);
        input.Task.GetAwaiter().GetResult();
    }

    internal static void PumpUntil(Func<bool> condition, bool drainLayout = true, int timeoutSeconds = 10)
    {
        if (condition())
        {
            if (drainLayout) DrainLayout();
            return;
        }

        var clock = Stopwatch.StartNew();
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) => { if (condition() || clock.Elapsed > TimeSpan.FromSeconds(timeoutSeconds)) frame.Continue = false; };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }

        if (!condition()) throw new TimeoutException("UI check timed out.");
        if (drainLayout) DrainLayout();
    }

    internal static Task RunWithBindingChecksAsync(Action<Application, LocalizationService> scenario) =>
        RunAsync((app, strings) =>
        {
            // Include window construction, when popup content may still be detached.
            var trace = PresentationTraceSources.DataBindingSource;
            var previousLevel = trace.Switch.Level;
            using var errors = new System.IO.StringWriter();
            using var listener = new TextWriterTraceListener(errors);
            trace.Switch.Level = SourceLevels.Error;
            trace.Listeners.Add(listener);
            try
            {
                scenario(app, strings);
                DrainLayout();
                Assert.AreEqual(string.Empty, errors.ToString(), "Unexpected WPF binding errors.");
            }
            finally
            {
                trace.Listeners.Remove(listener);
                trace.Switch.Level = previousLevel;
            }
        });

    public static async Task RunAsync(Action<Application, LocalizationService> scenario)
    {
        var host = await GetHostAsync().ConfigureAwait(false);

        await host.Application.Dispatcher.InvokeAsync(() =>
        {
            var app = host.Application;
            var strings = LocalizationService.Instance;
            strings.SetCulture("en");
            System.Globalization.CultureInfo.CurrentCulture = strings.Culture;
            System.Globalization.CultureInfo.CurrentUICulture = strings.Culture;
            ResetResources(app);

            try
            {
                scenario(app, strings);
            }
            finally
            {
                // Also close windows whose scenario failed before its own cleanup.
                foreach (var window in app.Windows.Cast<Window>().ToArray()) window.Close();
                PumpUntil(() => !app.Windows.Cast<Window>().Any(window => window.IsVisible));
                app.MainWindow = null;
                strings.SetCulture("en");
                ResetResources(app);
            }
        }).Task.ConfigureAwait(false);
    }

    public static async Task ShutdownAsync()
    {
        Task<Host>? pending;
        lock (StartupLock) pending = _shared;
        if (pending is null) return;

        var host = await pending.ConfigureAwait(false);
        // A broken shutdown must fail assembly cleanup instead of keeping the
        // final test and the CI job waiting indefinitely.
        await host.Application.Dispatcher.InvokeAsync(host.Application.Shutdown).Task
            .WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await host.Stopped.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
    }

    private static Task<Host> StartAsync()
    {
        var ready = new TaskCompletionSource<Host>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var thread = new Thread(() =>
        {
            try
            {
                // A plain Application loads production resources without invoking
                // App.OnStartup or opening the production composition root.
                LocalizationService.Instance.UseApplicationResources(typeof(ApplicationUnderTest).Assembly);
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherSynchronizationContext(app.Dispatcher));

                ready.SetResult(new Host(app, stopped.Task));
                // Application.Shutdown only stops the dispatcher when Application
                // started it. A bare Dispatcher.Run would leave Stopped pending.
                app.Run();
                stopped.SetResult();
            }
            catch (Exception exception)
            {
                ready.TrySetException(exception);
                stopped.TrySetException(exception);
            }
        }) { IsBackground = true, Name = "FileScope WPF tests" };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task;
    }

    private static void ResetResources(Application app)
    {
        // Replacing Resources removes Fluent's dictionaries and resets ThemeMode
        // to None. Select Light afterwards, before resolving BasedOn styles.
        app.Resources = new ResourceDictionary();
#pragma warning disable WPF0001 // Match the native theme selected by App.xaml.
        app.ThemeMode = ThemeMode.Light;
#pragma warning restore WPF0001
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"/{typeof(ThemeService).Assembly.GetName().Name};component/Styles/Controls.xaml", UriKind.Relative)
        });
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"/{typeof(ThemeService).Assembly.GetName().Name};component/Styles/Themes/LightThemePalette.xaml", UriKind.Relative)
        });
        app.Resources.Add("BoolToVisibility", new BooleanToVisibilityConverter());
    }
}

[TestClass]
public sealed class WpfTestLifetime
{
    [AssemblyCleanup]
    public static Task CleanupAsync() => WpfTestHost.ShutdownAsync();
}
