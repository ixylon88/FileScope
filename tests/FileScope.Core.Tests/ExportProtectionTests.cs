using FileScope.Core.Export;
using FileScope.TestSupport;

namespace FileScope.Core.Tests;

public sealed partial class CoreTests
{
    private static readonly ResultExportTable ExportTable = new([new("Name", "Name")], [["exported row"]]);

    [TestMethod]
    [DataRow(false, ResultExportFormat.Csv)]
    [DataRow(true, ResultExportFormat.Json)]
    public async Task ExportProtectsSourcesAcrossDirectoryAliases(bool loadThroughAlias, ResultExportFormat format)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_directory, "archive")).FullName;
        var alias = Path.Combine(_directory, "another name");
        using var junction = await TestDirectory.CreateDirectoryAliasAsync(alias, folder);
        var name = format == ResultExportFormat.Csv ? "input.csv" : "input.json";
        var original = Path.Combine(folder, name);
        var aliasPath = Path.Combine(alias, name);
        File.WriteAllText(original, "original data");
        var exporter = new ResultExporter([new CsvExportStrategy(), new JsonExportStrategy()]);
        var options = new ResultExportOptions(format)
        {
            SourcePaths = [Path.Combine(folder, "missing.csv"), "invalid\0name", loadThroughAlias ? aliasPath : original]
        };

        await Assert.ThrowsExactlyAsync<ExportSourceConflictException>(() =>
            exporter.ExportAsync(loadThroughAlias ? original : aliasPath, ExportTable, options));
        Assert.AreEqual("original data", File.ReadAllText(original));
        Assert.IsEmpty(Directory.GetFiles(folder, ".filescope-export-*.tmp"));

        var different = Path.Combine(_directory, name);
        File.WriteAllText(different, "previous report");
        await exporter.ExportAsync(different, ExportTable, options);
        Assert.Contains("exported row", File.ReadAllText(different));
        Assert.AreEqual("original data", File.ReadAllText(original));
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task AnApprovedReportReplacedWithALinkToASourceDuringExportIsProtected()
    {
        var source = CreatePlainFile();
        var report = Path.Combine(_directory, "existing.json");
        File.WriteAllText(report, "previous report");
        var options = new ResultExportOptions(ResultExportFormat.Json) { SourcePaths = [source] };
        var exporter = new ResultExporter([new BeforeCommit(() =>
        {
            File.Delete(report);
            Assert.IsTrue(LinkTestNative.CreateHardLinkW(report, source, IntPtr.Zero));
        })]);

        await Assert.ThrowsExactlyAsync<ExportSourceConflictException>(() => exporter.ExportAsync(report, ExportTable, options));
        Assert.AreEqual("abc", File.ReadAllText(report));
        Assert.IsEmpty(Directory.GetFiles(_directory, ".filescope-export-*.tmp"));
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task ExportRecognizesAWindowsHardLinkWithADifferentFilename()
    {
        var original = CreatePlainFile();
        var destination = Path.Combine(_directory, "report.json");
        Assert.IsTrue(LinkTestNative.CreateHardLinkW(destination, original, IntPtr.Zero));
        var options = new ResultExportOptions(ResultExportFormat.Json) { SourcePaths = [original] };
        var exporter = new ResultExporter([new JsonExportStrategy()]);

        await Assert.ThrowsExactlyAsync<ExportSourceConflictException>(() => exporter.ExportAsync(destination, ExportTable, options));
        Assert.AreEqual("abc", File.ReadAllText(destination));
        Assert.AreEqual("abc", File.ReadAllText(original));
    }

    [TestMethod]
    [DataRow(false, DisplayName = "A new file appears while the export is being written")]
    [DataRow(true, DisplayName = "A new file appears after the picker and before the exporter starts")]
    public async Task NewExportDestinationKeepsAnotherWritersFile(bool appearedBeforeWriting)
    {
        var destination = Path.Combine(_directory, "report.json");
        var options = new ResultExportOptions(ResultExportFormat.Json) { AllowOverwrite = !appearedBeforeWriting };
        if (appearedBeforeWriting) File.WriteAllText(destination, "other writer");
        var exporter = new ResultExporter([new BeforeCommit(() =>
        {
            if (!appearedBeforeWriting) File.WriteAllText(destination, "other writer");
        })]);

        await Assert.ThrowsExactlyAsync<ExportDestinationChangedException>(() => exporter.ExportAsync(destination, ExportTable, options));
        Assert.AreEqual("other writer", File.ReadAllText(destination));
        Assert.IsEmpty(Directory.GetFiles(_directory, ".filescope-export-*.tmp"));
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task AReportReplacedByAnotherWriterDuringSerializationIsRetained()
    {
        var path = Path.Combine(_directory, "report.json");
        File.WriteAllText(path, "old report");
        var exporter = new ResultExporter([new BeforeCommit(() =>
        {
            File.Move(path, path + ".old");
            File.WriteAllText(path, "new external report");
        })]);
        await Assert.ThrowsExactlyAsync<ExportDestinationChangedException>(() =>
            exporter.ExportAsync(path, ExportTable, new(ResultExportFormat.Json)));
        Assert.AreEqual("new external report", File.ReadAllText(path));
        Assert.IsEmpty(Directory.GetFiles(_directory, ".filescope-export-*.tmp"));
    }

    [TestMethod]
    [DataRow(false, DisplayName = "In-place edit while writing the temporary report")]
    [DataRow(true, DisplayName = "In-place edit after approval while preparing the table")]
    public async Task AnApprovedReportEditedInPlaceKeepsTheOtherWritersBytes(bool beforeSerialization)
    {
        var path = Path.Combine(_directory, "report.json");
        File.WriteAllText(path, "first");
        var timestamp = File.GetLastWriteTimeUtc(path);
        var options = new ResultExportOptions(ResultExportFormat.Json)
        {
            ApprovedVersion = await ExportDestinationVersion.CaptureAsync(path)
        };
        void Edit()
        {
            File.WriteAllText(path, "other");
            File.SetLastWriteTimeUtc(path, timestamp);
        }
        if (beforeSerialization) Edit();
        var exporter = new ResultExporter([new BeforeCommit(() => { if (!beforeSerialization) Edit(); })]);

        await Assert.ThrowsExactlyAsync<ExportDestinationChangedException>(() => exporter.ExportAsync(path, ExportTable, options));
        Assert.AreEqual("other", File.ReadAllText(path));
        Assert.IsEmpty(Directory.GetFiles(_directory, ".filescope-export-*.tmp"));
    }

    private sealed class BeforeCommit(Action action) : IResultExportStrategy
    {
        public ResultExportFormat Format => ResultExportFormat.Json;
        public async Task WriteAsync(Stream destination, ResultExportTable table, ResultExportOptions options, CancellationToken token)
        {
            await new JsonExportStrategy().WriteAsync(destination, table, options, token);
            action();
        }
    }
}
