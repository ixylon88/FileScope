using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    [TestMethod]
    public async Task TwoExplorerActivationsDeliverSeparateSelectionsWhileAnOrdinaryWindowStaysOpen()
    {
        var id = Guid.NewGuid();
        var classes = $@"Software\Classes\CLSID\{id:B}";
        var directory = Directory.CreateTempSubdirectory("FileScope Explorer activation ");
        var host = Path.Combine(AppContext.BaseDirectory, "ExplorerSelectionHost.exe");
        Assert.IsTrue(File.Exists(host), host);
        using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, "FileScope.ExplorerTest." + id.ToString("N"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(75));
        using var ordinary = Process.Start(new ProcessStartInfo(host)
        {
            UseShellExecute = false, ArgumentList = { id.ToString(), directory.FullName }
        })!;
        try
        {
            using (var server = Registry.CurrentUser.CreateSubKey(classes + @"\LocalServer32"))
            {
                server.SetValue("ServerExecutable", host);
                server.SetValue(null, $"\"{host}\" {ExplorerSelection.Argument} {id} \"{directory.FullName}\"");
            }
            await WaitForReportsAsync(1);
            var first = new[] { @"C:\Archiv & Büro\Probe.bin", @"C:\" + string.Join('\\', Enumerable.Repeat("long directory name", 20)) + @"\first.bin" };
            var second = new[] { @"C:\第二个目录\文件.bin", @"C:\zweiter Ordner" };
            await Task.WhenAll(Task.Run(() => Invoke(first)), Task.Run(() => Invoke(second))).WaitAsync(timeout.Token);
            var reports = await WaitForReportsAsync(3);
            var ordinaryReport = Path.Combine(directory.FullName, ordinary.Id.ToString(CultureInfo.InvariantCulture) + ".json");
            Assert.AreEqual("[]", await File.ReadAllTextAsync(ordinaryReport, timeout.Token));
            Assert.IsFalse(ordinary.HasExited);
            var selections = new List<string[]>();
            foreach (var report in reports.Where(path => path != ordinaryReport))
                selections.Add(JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(report, timeout.Token))!);
            Assert.HasCount(2, selections);
            Assert.IsTrue(selections.Any(s => s.SequenceEqual(first)) && selections.Any(s => s.SequenceEqual(second)));
        }
        finally
        {
            stop.Set();
            Registry.CurrentUser.DeleteSubKeyTree(classes, throwOnMissingSubKey: false);
            await ordinary.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            directory.Delete(true);
        }

        async Task<string[]> WaitForReportsAsync(int count)
        {
            while (true)
            {
                var error = Directory.GetFiles(directory.FullName, "*.error").FirstOrDefault();
                if (error != null) Assert.Fail(await File.ReadAllTextAsync(error, timeout.Token));
                var paths = Directory.GetFiles(directory.FullName, "*.json");
                if (paths.Length >= count) return paths;
                await Task.Delay(50, timeout.Token);
            }
        }

        void Invoke(string[] paths)
        {
            var instance = Activator.CreateInstance(Type.GetTypeFromCLSID(id, throwOnError: true)!)!;
            try
            {
                var target = (IExplorerDropTarget)instance;
                var files = new StringCollection();
                files.AddRange(paths);
                var data = new DataObject();
                data.SetFileDropList(files);
                uint effect = 1;
                Marshal.ThrowExceptionForHR(target.DragEnter(data, 0, 0, ref effect));
                Marshal.ThrowExceptionForHR(target.Drop(data, 0, 0, ref effect));
            }
            finally { if (Marshal.IsComObject(instance)) Marshal.ReleaseComObject(instance); }
        }
    }
}
