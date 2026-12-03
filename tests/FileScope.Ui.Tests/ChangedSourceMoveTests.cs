using System.IO;
using System.Security.Cryptography;
using FileScope.App.Presentation;
using FileScope.App.ViewModels;
using FileScope.Core.Checksums;
using FileScope.Core.Files;
using FileScope.Core.Models;
using FileScope.Core.Services;
using FileScope.Core.Signatures;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    [TestMethod]
    public Task ChangedSourceClearsTheOldHashFromTheGridAndExportUntilReanalysis() => WpfTestHost.RunAsync((_, strings) =>
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var source = Path.Combine(directory.FullName, "sample.bin");
            File.WriteAllBytes(source, "AAAA"u8.ToArray());
            using var options = CreateOptions(strings);
            var reports = new RecordingMoveReports();
            var analysis = new FileAnalysisService(new StreamChecksumService(new ChecksumStrategyFactory()), new WindowsAuthenticodeInspector());
            using var vm = CreateMainViewModel(analysis, new EmptyPicker(), strings, options, fileMover: new FileMoveService(), moveReports: reports);
            vm.InspectCertificates = true;
            vm.OnlineRevocation = false;
            vm.ChecksumOptions.Single(o => o.Algorithm == ChecksumAlgorithm.SHA256).IsSelected = true;
            vm.DropFilesCommand.Execute(new[] { source });
            PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 1);
            var row = vm.Rows.Single();
            Assert.AreEqual(Convert.ToHexString(SHA256.HashData("AAAA"u8)), row.SHA256);
            var replacement = Path.Combine(directory.FullName, "replacement.bin");
            File.WriteAllBytes(replacement, "BBBB"u8.ToArray());
            File.Move(replacement, source, overwrite: true);

            vm.SetSelectedRows([row]);
            Assert.IsTrue(vm.MoveSelectedCommand.CanExecute(null));
            vm.MoveSelectedCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy && reports.Results != null);
            Assert.AreEqual(FileMoveOutcome.SourceChanged, reports.Results!.Single().Outcome);
            Assert.AreEqual(source, row.FullPath);
            Assert.AreEqual(RowStatus.Failed, row.State);
            Assert.AreEqual(strings["Error_SourceChanged"], row.Diagnostic);
            Assert.IsEmpty(row.SHA256);
            Assert.IsFalse(vm.MoveSelectedCommand.CanExecute(null));
            var hashColumn = ColumnOption.CreateDefaults(strings).Single(column => column.Id == "SHA256");
            Assert.IsEmpty(ResultExportProjection.Capture([row], [hashColumn]).Rows.Single().Single());

            vm.ReanalyseCommand.Execute(null);
            PumpUntil(() => !vm.IsBusy);
            Assert.AreEqual(Convert.ToHexString(SHA256.HashData("BBBB"u8)), row.SHA256);
            Assert.AreEqual(RowStatus.Completed, row.State);
        }
        finally { directory.Delete(recursive: true); }
    });
}
