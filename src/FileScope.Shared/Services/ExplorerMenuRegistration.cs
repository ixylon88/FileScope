using System.Runtime.InteropServices;
using FileScope.Core.Files;
using Microsoft.Win32;

namespace FileScope.Shared.Services;

/// <summary>Owns one per-user Explorer verb and its out-of-process selection handler.</summary>
public sealed partial class ExplorerMenuRegistration
{
    public static ExplorerMenuRegistration FileScope { get; } = ForApp("FileScope", new("17C52448-8842-4413-AAD1-6E17231CA1F4"));
    public static ExplorerMenuRegistration DuplicateFinder { get; } = ForApp("DuplicateFinder", new("394794BF-74CA-43B1-9310-2E19316A66CC"));

    private readonly string _verb;
    private readonly string _server;
    internal string Executable { get; }
    private readonly bool _notifyShell;
    public Guid ClassId { get; }

    private static ExplorerMenuRegistration ForApp(string app, Guid id)
    {
        var executable = Path.Combine(AppContext.BaseDirectory, app + ".App.exe");
        if (System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name == app + ".App" && Environment.ProcessPath is { } running
            && !string.Equals(Path.GetFileName(running), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            executable = running;
        }
        return new(app, id, executable, @"Software\Classes", notifyShell: true);
    }

    internal ExplorerMenuRegistration(string app, Guid id, string executable, string classes, bool notifyShell = false)
    {
        ClassId = id;
        _verb = $@"{classes}\AllFilesystemObjects\shell\{app}.Inspect";
        _server = $@"{classes}\CLSID\{id:B}";
        Executable = executable;
        _notifyShell = notifyShell;
    }

    internal sealed record Status(string? Path, bool? Enabled, bool IsCurrent);
    private sealed record Entry(string Label, string Executable, bool Complete = true);

    internal Status Inspect()
    {
        var entry = Read(out var hasKeys);
        var active = entry is { Complete: true } && File.Exists(entry.Executable);
#pragma warning disable FSARCH001 // #85 – Supply the case-sensitive path comparison from the application.
        return new(entry?.Executable, active ? true : hasKeys ? null : false,
            active && FileSystemPathComparer.ForScan().Equals(entry!.Executable, Executable));
#pragma warning restore FSARCH001
    }

    private Entry? Read(out bool hasKeys)
    {
        using var verb = Registry.CurrentUser.OpenSubKey(_verb);
        using var clsid = Registry.CurrentUser.OpenSubKey(_server);
        using var server = clsid?.OpenSubKey("LocalServer32");
        using var target = verb?.OpenSubKey("DropTarget");
        hasKeys = verb is not null || clsid is not null;
        if (server?.GetValue("ServerExecutable") is not string executable) return null;
        var label = verb?.GetValue("MUIVerb") as string;
        var complete = label != null && Guid.TryParse(target?.GetValue("Clsid") as string, out var id) && id == ClassId
            && Equals(verb?.GetValue("MultiSelectModel"), "Player") && Equals(server.GetValue(null), Command(executable));
        return new(label ?? "", executable, complete);
    }

    internal bool Enabled => Inspect().Enabled == true;

    private static string Command(string executable) => $"\"{executable}\" {ExplorerSelection.Argument}";

    // A null choice only refreshes the label of an existing registration after a language change.
    internal bool Commit(bool? enabled, string label, Func<bool> saveOptions)
    {
        using var mutex = new Mutex(false, $@"Local\FileScope.ExplorerMenu.{ClassId:N}");
        try { if (!mutex.WaitOne(TimeSpan.FromSeconds(5))) throw new IOException("Explorer menu is busy."); }
        catch (AbandonedMutexException) { /* The owner exited. Read the actual registration below. */ }

        try
        {
            var before = Read(out var hasKeys);
            if (enabled == null && before is not { Complete: true }) return saveOptions();
            var after = enabled switch
            {
                true => new Entry(label, Executable),
                false => null,
                null => before is null ? null : before with { Label = label }
            };
            if (enabled == true && !File.Exists(Executable)) throw new FileNotFoundException(null, Executable);
            if (before == after && (before is not null || !hasKeys)) return saveOptions();

            var registry = Registry.CurrentUser;
            var verb = RegistrySnapshot.Read(registry, _verb);
            var server = RegistrySnapshot.Read(registry, _server);
            try
            {
                Write(after);
                if (saveOptions()) return true;
            }
            catch
            {
                Restore();
                throw;
            }
            Restore();
            return false;

            void Restore()
            {
                // Even partially installed commands must return to exactly their previous state.
                RegistrySnapshot.Restore(registry, _server, server);
                RegistrySnapshot.Restore(registry, _verb, verb);
                NotifyShell();
            }
        }
        finally { mutex.ReleaseMutex(); }
    }

    private void Write(Entry? entry)
    {
        if (entry is null)
        {
            Registry.CurrentUser.DeleteSubKeyTree(_verb, throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(_server, throwOnMissingSubKey: false);
        }
        else
        {
            // Publish the menu item only after Explorer can activate its handler.
            using var server = Registry.CurrentUser.CreateSubKey(_server + @"\LocalServer32");
            server.SetValue(null, Command(entry.Executable));
            server.SetValue("ServerExecutable", entry.Executable);
            using var verb = Registry.CurrentUser.CreateSubKey(_verb);
            verb.SetValue("MUIVerb", entry.Label);
            verb.SetValue("Icon", $"\"{entry.Executable}\",0");
            verb.SetValue("MultiSelectModel", "Player");
            using var target = verb.CreateSubKey("DropTarget");
            target.SetValue("Clsid", ClassId.ToString("B"));
        }
        NotifyShell();
    }

    private sealed record RegistrySnapshot((string Name, object Value, RegistryValueKind Kind)[] Values,
        (string Name, RegistrySnapshot Key)[] Children)
    {
        public static RegistrySnapshot? Read(RegistryKey parent, string name)
        {
            using var key = parent.OpenSubKey(name);
            if (key == null) return null;
            return new(key.GetValueNames().Select(n =>
                (n, key.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames)!, key.GetValueKind(n))).ToArray(),
                key.GetSubKeyNames().Select(n => (n, Read(key, n)!)).ToArray());
        }

        public static void Restore(RegistryKey parent, string name, RegistrySnapshot? saved)
        {
            parent.DeleteSubKeyTree(name, throwOnMissingSubKey: false);
            if (saved != null) saved.RestoreTo(parent, name);
        }

        private void RestoreTo(RegistryKey parent, string name)
        {
            using var key = parent.CreateSubKey(name);
            foreach (var (n, value, kind) in Values) key.SetValue(n, value, kind);
            foreach (var (n, child) in Children) child.RestoreTo(key, n);
        }
    }

    private void NotifyShell()
    {
        if (_notifyShell) SHChangeNotify(0x08000000, 0, 0, 0); // SHCNE_ASSOCCHANGED
    }

    [LibraryImport("shell32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);
}
