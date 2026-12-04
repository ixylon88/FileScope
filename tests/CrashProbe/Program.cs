using System.Diagnostics;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;

namespace CrashProbe;

internal static partial class Program
{
    private static int Main(string[] args)
    {
        if (args is not [var mode, var fileScope, var finder]) return 2;
        try
        {
            VerifyProducts(bool.Parse(mode), fileScope, finder);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static void VerifyProducts(bool diagnostics, string fileScope, string finder)
    {
        foreach (var (product, exe) in new[] { ("FileScope", fileScope), ("DuplicateFinder", finder) })
        {
            var path = Path.GetFullPath(exe);
            using var stream = File.OpenRead(Path.Combine(Path.GetDirectoryName(path)!, "FileScope.Shared.dll"));
            using var assembly = new PEReader(stream);
            var metadata = assembly.GetMetadataReader();
            var hasWriter = metadata.TypeDefinitions.Any(id =>
                metadata.StringComparer.Equals(metadata.GetTypeDefinition(id).Name, "CiCrashReport"));
            Check(hasWriter == diagnostics, $"{product} has the wrong compiled crash policy");
            CheckCrash(product, path, "dispatcher", diagnostics);
            CheckCrash(product, path, "worker", diagnostics);
        }
    }

    private static void CheckCrash(string product, string exe, string fault, bool diagnostics)
    {
        var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Path.GetTempPath() };
        var directories = roots.Select(root => Path.Combine(root, product, "CrashReports")).ToArray();
        var before = directories.Where(Directory.Exists).SelectMany(Directory.GetFiles).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var start = new ProcessStartInfo(exe) { UseShellExecute = false };
        start.Environment["DOTNET_STARTUP_HOOKS"] = typeof(Program).Assembly.Location;
        start.Environment[StartupHook.ModeVariable] = fault;
        using var child = Process.Start(start)!;
        var generated = new List<string>();
        try
        {
            var timer = Stopwatch.StartNew();
            nint dialog = 0;
            nint button;
            var message = "";
            while (true)
            {
                if (child.HasExited || timer.Elapsed > TimeSpan.FromSeconds(30))
                {
                    var buttons = dialog == 0 ? "" : ReadChildren(dialog, "Button");
                    throw new InvalidOperationException($"{product}/{fault}: no ready fatal dialog. Text: {message}. Buttons: {buttons}.");
                }
                dialog = FindDialog(product, child.Id);
                if (dialog != 0)
                {
                    message = ReadChildren(dialog, "Static");
                    button = diagnostics ? GetDlgItem(dialog, 7) : FindWindowExW(dialog, 0, "Button", null);
                    if (button != 0 && message.Length != 0 && IsWindowVisible(button) != 0) break;
                }
                Thread.Sleep(50);
            }

            Check(message.Contains(product + " encountered an error and must close.", StringComparison.Ordinal), $"{product}/{fault}: unexpected dialog: {message}");
            Check(message.Contains(StartupHook.Marker, StringComparison.Ordinal) == diagnostics, $"{product}/{fault}: unexpected exception detail: {message}");
            var pattern = $"*-{child.Id}-*";
            generated.AddRange(directories.Where(Directory.Exists).SelectMany(dir => Directory.GetFiles(dir, pattern)).Where(path => !before.Contains(path)));
            if (diagnostics)
            {
                var report = generated.Single(path => path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));
                var dump = generated.Single(path => path.EndsWith(".dmp", StringComparison.OrdinalIgnoreCase));
                Check(generated.Count == 2 && message.Contains(report, StringComparison.OrdinalIgnoreCase), "Expected a report and dump before acknowledging");
                var details = File.ReadAllText(report);
                var origin = fault == "dispatcher" ? "Dispatcher.UnhandledException" : "AppDomain.UnhandledException";
                Check(details.Contains(origin, StringComparison.Ordinal) && details.Contains("StartupHook.ThrowProbe", StringComparison.Ordinal)
                    && details.Contains("inner exception marker", StringComparison.Ordinal), "Missing fault origin, stack or inner exception");
                Check(details.Contains(dump, StringComparison.OrdinalIgnoreCase) && message.Contains(dump, StringComparison.OrdinalIgnoreCase),
                    "The report and dialog must identify the actual dump");
                var thread = MiniDumpChecks.ReportedThread(report, child.Id);
                Check(details.Contains($"~~[0x{thread:X}]k", StringComparison.Ordinal), "Report must give the WinDbg command for the same thread");
                MiniDumpChecks.Verify(dump, thread);
            }
            else
            {
                Check(generated.Count == 0, "A final release created crash artifacts");
            }

            // Acknowledge only this child's native dialog. Decline opening an interactive editor on CI.
            var posted = diagnostics ? PostMessageW(button, 0x00F5, 0, 0) : PostMessageW(dialog, 0x0010, 0, 0); // BM_CLICK / WM_CLOSE
            Check(posted != 0, "Could not dismiss the fatal dialog");
            if (!child.WaitForExit(15000))
            {
                var open = FindDialog(product, child.Id);
                throw new TimeoutException($"{product}/{fault}: still running after the click. Dialog: {(open == 0 ? "(closed)" : ReadChildren(open, "Static"))}");
            }
            Check(child.ExitCode == 1, $"{product}/{fault}: exit code {child.ExitCode}, expected 1");
            Console.WriteLine($"{product} {fault}: fatal dialog, artifacts and exit verified (diagnostics={diagnostics}).");
        }
        finally
        {
            if (!child.HasExited) child.Kill();
            foreach (var path in generated) File.Delete(path);
        }
    }

    private static nint FindDialog(string product, int pid)
    {
        nint window = 0;
        while ((window = FindWindowExW(0, window, "#32770", product)) != 0)
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner == (uint)pid) return window;
        }
        return 0;
    }

    private static unsafe string ReadChildren(nint dialog, string className)
    {
        var values = new List<string>();
        var buffer = new char[8192];
        nint child = 0;
        while ((child = FindWindowExW(dialog, child, className, null)) != 0)
        {
            fixed (char* chars = buffer)
            {
                if (SendMessageTimeoutW(child, 0x000D, (nuint)buffer.Length, (nint)chars, 2, 1000, out var length) != 0 && length > 0)
                {
                    values.Add(new string(chars, 0, (int)length));
                }
            }
        }
        return string.Join("\n", values);
    }

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint FindWindowExW(nint parent, nint after, string className, string? windowName);
    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetWindowThreadProcessId(nint window, out uint pid);
    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GetDlgItem(nint dialog, int id);
    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int IsWindowVisible(nint window);
    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int PostMessageW(nint window, uint message, nuint wParam, nint lParam);
    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint SendMessageTimeoutW(nint window, uint message, nuint wParam, nint lParam,
        uint flags, uint timeout, out nuint result);
}
