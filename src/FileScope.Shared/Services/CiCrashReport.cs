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
            $"\r\n{RuntimeInformation.FrameworkDescription}\r\nPID {Environment.ProcessId}, thread {threadId}\r\nWinDbg: ~~[0x{threadId:X}]k\r\n{origin}\r\n\r\n{exception}\r\n";
        var report = TryWriteReport(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), product, stem, details)
            ?? TryWriteReport(Path.GetTempPath(), product, stem, details);
        if (report == null)
        {
            DesktopCrashHandler.ShowMessage(product, $"{closing}\n\n{Text("CrashReportFailed")}\n\n{exception}");
            return;
        }

        var (reportPath, dumpStatus) = SaveDumpForReport(report, details, product, threadId, exceptionPointers);

        var summary = error == null ? exception : $"{error.GetType().FullName}: {error.Message}";
        if (summary.Length > 1000) summary = summary[..1000] + "…";
        var message = $"{closing}\n\n{summary}\n\n{reportPath}\n{dumpStatus}\n\n{Text("CrashOpenReport")}";
        if (DesktopCrashHandler.ShowMessage(product, message, ask: true) != 6) return; // IDYES

        try
        {
            var editor = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe")) { UseShellExecute = false };
            editor.ArgumentList.Add(reportPath);
            using var process = Process.Start(editor);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            DesktopCrashHandler.ShowMessage(product, $"{Text("CrashEditorFailed")}\n\n{reportPath}");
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

    internal static (string Report, string DumpStatus) SaveDumpForReport(string report, string details, string product,
        uint threadId, nint exceptionPointers)
    {
        var path = Path.ChangeExtension(report, ".dmp");
        string? failure = null;
        // Both attempts share a fresh stack and one deadline. Never start a second DbgHelp writer after a timeout.
        var writer = new Thread(Write) { IsBackground = true, Name = "Crash dump" };
        writer.Start();
        var problem = writer.Join(TimeSpan.FromSeconds(15)) ? failure : "DbgHelp timed out.";
        var status = problem == null ? path : $"{Text("CrashDumpFailed")} {problem}";
        var footer = $"\r\n{status}\r\n";
        try { File.AppendAllText(report, footer); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A full first volume may not even have room for the new path in the original report.
            if (problem == null && !string.Equals(Path.ChangeExtension(path, ".txt"), report, StringComparison.OrdinalIgnoreCase))
            {
                report = TryWriteReport(Path.GetTempPath(), product, Path.GetFileNameWithoutExtension(report), details + footer) ?? report;
            }
        }
        return (report, status);

        void Write()
        {
            try
            {
                try { WriteNewDump(path, threadId, exceptionPointers); }
                catch (Exception ex) when (IsDestinationFailure(ex))
                {
                    var directory = Path.Combine(Path.GetTempPath(), product, "CrashReports");
                    var alternate = Path.Combine(directory, Path.GetFileName(path));
                    if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(alternate), StringComparison.OrdinalIgnoreCase)) throw;
                    Directory.CreateDirectory(directory);
                    path = alternate;
                    WriteNewDump(path, threadId, exceptionPointers);
                }
            }
            catch (Exception ex) { failure = ex.Message; }
        }
    }

    internal static bool IsDestinationFailure(Exception error)
    {
        if (error is IOException or UnauthorizedAccessException) return true;
        // DbgHelp reports storage failures as HRESULT_FROM_WIN32, e.g. ERROR_HANDLE_DISK_FULL / ERROR_DISK_FULL.
        return error is Win32Exception native && (native.NativeErrorCode & 0xffff) is 5 or 19 or 29 or 39 or 112 or 223 or 1295;
    }

    private static void WriteNewDump(string path, uint threadId, nint exceptionPointers)
    {
        var temporary = path + ".partial";
        var file = File.OpenHandle(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (file)
            using (var process = Process.GetCurrentProcess())
            {
                WriteCurrentProcessDump(process.SafeHandle, file, threadId, exceptionPointers);
            }
            File.Move(temporary, path);
        }
        catch
        {
            // Only remove the partial file if this attempt created it.
            try { File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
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
