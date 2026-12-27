using System.IO;
using System.Windows;
using System.Windows.Controls;
using FileScope.App;
using FileScope.App.ViewModels;
using FileScope.Core.Abstractions;
using FileScope.Core.Checksums;
using FileScope.Core.Models;
using FileScope.Core.Services;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    [TestMethod]
    public Task OnlineSignatureProgressStaysVisibleWithDiagnosticDetails() =>
        JobFixture.RunAsync(false, files => WpfTestHost.RunAsync((_, strings) =>
        {
            var paths = files.Sources[..2];
            using var gate = new JobGate();
            var analysis = new FileAnalysisService(new StreamChecksumService(new ChecksumStrategyFactory()),
                new DiagnosticThenPausedSignatures(paths[0], gate));
            using var options = CreateOptions(strings);
            strings.SetCulture("de");
            using var vm = CreateMainViewModel(analysis, new EmptyPicker(), strings, options);
            vm.InspectCertificates = true;
            vm.InspectCatalogs = false;
            vm.InspectFileProperties = false;
            vm.InspectPeHeader = false;
            vm.OnlineRevocation = true;

            var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
            window.Width = window.MinWidth;
            window.Show();
            var status = (TextBlock)window.FindName("OperationStatusText");
            var wait = (ProgressBar)window.FindName("OperationWaitIndicator");
            var total = (ProgressBar)window.FindName("OperationProgress");
            var file = (TextBlock)window.FindName("OperationFileText");
            var summary = strings.Format("DiagnosticSummary", 1);

            try
            {
                vm.DropFilesCommand.Execute(paths);
                PumpUntil(() => gate.Entered && vm.Rows[1].Stage == AnalysisStage.CheckingSignature);
                Assert.AreEqual(RowStatus.Completed, vm.Rows[0].State);
                Assert.AreEqual(1, vm.DiagnosticRowCount);
                Assert.Contains(summary, status.Text);
                Assert.Contains(strings["CheckingSignatureOnline"], status.Text);
                Assert.AreEqual(Path.GetFileName(paths[1]), file.Text);
                Assert.IsTrue(total.IsVisible && !total.IsIndeterminate);
                Assert.AreEqual(97.5d, total.Value, "One file finished and the second reached the 95% inspection stage.");

                // A visible control can still be pushed outside the window by the longer status text.
                Assert.IsTrue(wait.IsVisible && wait.IsIndeterminate);
                var content = (FrameworkElement)window.Content;
                var bounds = new Rect(wait.TranslatePoint(new Point(), content), wait.RenderSize);
                Assert.AreEqual(new Size(115, 8), bounds.Size);
                Assert.IsTrue(new Rect(content.RenderSize).Contains(bounds));
                Assert.IsTrue(status.TranslatePoint(new Point(status.ActualWidth, 0), content).X <= bounds.Left);
                Assert.IsTrue(bounds.Right <= file.TranslatePoint(new Point(), content).X);
            }
            finally
            {
                gate.Release();
                PumpUntil(() => !vm.IsBusy);
            }

            Assert.AreEqual(RowStatus.Completed, vm.Rows[1].State);
            Assert.AreEqual(RevocationMode.Online, vm.Rows[1].SignatureMode);
            Assert.AreEqual(100d, total.Value);
            Assert.AreEqual(Visibility.Hidden, total.Visibility);
            Assert.AreEqual(Visibility.Collapsed, wait.Visibility);
            Assert.IsFalse(wait.IsIndeterminate);
            Assert.Contains(summary, status.Text);
        }));

    private sealed class DiagnosticThenPausedSignatures(string firstPath, JobGate gate) : ISignatureInspector
    {
        public SignatureResult Inspect(FileStream file, string fullPath, RevocationMode revocationMode,
            CancellationToken cancellationToken = default)
        {
            if (string.Equals(fullPath, firstPath, StringComparison.OrdinalIgnoreCase))
                return new(SignatureStatus.Untrusted, revocationMode, Diagnostic: "Untrusted test signer.");

            gate.Hold();
            return new(SignatureStatus.NoEmbeddedSignature, revocationMode);
        }
    }
}
