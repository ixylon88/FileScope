#if CI_CRASH_DIAGNOSTICS
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using FileScope.Shared.Localization;
using Microsoft.Win32.SafeHandles;

namespace FileScope.Shared.Services;

internal static partial class CiCrashReport
{
    internal static void Show(string product, string closing, Exception? error, string origin)
    {
        // Keep the faulting thread in its exception handler while the dump writer uses this context.
        var exceptionPointers = Marshal.GetExceptionPointers();
        var threadId = GetCurrentThreadId();
        var now = DateTimeOffset.UtcNow;
        var stem = FormattableString.Invariant($"{now:yyyyMMdd-HHmmss.fff}-{Environment.ProcessId}-{Guid.NewGuid():N}");
        var exception = error?.ToString() ?? "No managed exception information.";
        var version = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var details = $"{product} {version}\r\n{now:O}\r\n{RuntimeInformation.OSDescription} / {RuntimeInformation.ProcessArchitecture}" +
            $"\r\n{RuntimeInformation.FrameworkDescription}\r\nPID {Environment.ProcessId}, thread {threadId}\r\n{origin}\r\n\r\n{exception}\r\n";
        var report = TryWriteReport(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), product, stem, details)
            ?? TryWriteReport(Path.GetTempPath(), product, stem, details);
        if (report == null)
        {
            DesktopCrashHandler.ShowMessage(product, $"{closing}\n\n{Text("CrashReportFailed")}\n\n{exception}");
            return;
        }

        var dump = Path.ChangeExtension(report, ".dmp");
        var failure = WriteDump(dump, threadId, exceptionPointers);
        var dumpStatus = failure == null ? dump : $"{Text("CrashDumpFailed")} {failure}";
        try { File.AppendAllText(report, $"\r\n{dumpStatus}\r\n"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        var summary = error == null ? exception : $"{error.GetType().FullName}: {error.Message}";
        if (summary.Length > 1000) summary = summary[..1000] + "…";
        var message = $"{closing}\n\n{summary}\n\n{report}\n{dumpStatus}\n\n{Text("CrashOpenReport")}";
        if (DesktopCrashHandler.ShowMessage(product, message, ask: true) != 6) return; // IDYES

        try
        {
            var editor = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe")) { UseShellExecute = false };
            editor.ArgumentList.Add(report);
            using var process = Process.Start(editor);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            DesktopCrashHandler.ShowMessage(product, $"{Text("CrashEditorFailed")}\n\n{report}");
        }
    }

    private static string Text(string key) => LocalizationService.SharedText(key, CultureInfo.CurrentUICulture) ?? key;

    private static string? TryWriteReport(string root, string product, string stem, string details)
    {
        if (string.IsNullOrEmpty(root)) return null;
        try
        {
            var directory = Directory.CreateDirectory(Path.Combine(root, product, "CrashReports"));
            var path = Path.Combine(directory.FullName, stem + ".txt");
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            using var writer = new StreamWriter(stream);
            writer.Write(details);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string? WriteDump(string path, uint threadId, nint exceptionPointers)
    {
        string? failure = null;
        // DbgHelp runs on a fresh stack. A stalled writer must not hold the fatal dialog hostage.
        var writer = new Thread(Write) { IsBackground = true, Name = "Crash dump" };
        writer.Start();
        return writer.Join(TimeSpan.FromSeconds(15)) ? failure : "DbgHelp timed out.";

        void Write()
        {
            var temporary = path + ".partial";
            try
            {
                using (var process = Process.GetCurrentProcess())
                using (var file = File.OpenHandle(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    WriteCurrentProcessDump(process.SafeHandle, file, threadId, exceptionPointers);
                }
                File.Move(temporary, path);
            }
            catch (Exception ex)
            {
                failure = ex.Message;
                try { File.Delete(temporary); }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static unsafe void WriteCurrentProcessDump(SafeProcessHandle process, SafeFileHandle file, uint threadId, nint pointers)
    {
        var context = new DumpExceptionInfo { ThreadId = threadId, ExceptionPointers = pointers };
        const uint miniDumpWithThreadInfo = 0x1000; // Normal minidump with extra thread information, without the full heap.
        if (MiniDumpWriteDump(process, (uint)Environment.ProcessId, file, miniDumpWithThreadInfo,
            pointers == 0 ? 0 : (nint)(&context), 0, 0) == 0)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct DumpExceptionInfo
    {
        public uint ThreadId;
        public nint ExceptionPointers;
        public int ClientPointers;
    }

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetCurrentThreadId();

    [LibraryImport("dbghelp.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int MiniDumpWriteDump(SafeProcessHandle process, uint processId, SafeFileHandle file,
        uint type, nint exceptionInfo, nint userStream, nint callback);
}
#endif
