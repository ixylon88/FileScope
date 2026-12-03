using System.IO;
using System.Reflection;
using System.Windows;
using FileScope.App;
using FileScope.App.Behaviors;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    [TestMethod]
    public Task DraggingASelectionReadsItsPathsOnlyOnAnAcceptedDrop() => WpfTestHost.RunAsync((_, strings) =>
    {
        using var release = new ManualResetEventSlim();
        var scanner = new ClassifyingScanner(_ =>
        {
            if (!release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException();
            return false;
        });
        var analysis = new ImmediateAnalysis();
        using var vm = CreateMainViewModel(analysis, new EmptyPicker(), strings, CreateOptions(strings), scanner);
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        string[] paths = [Path.Combine(Path.GetTempPath(), "one.bin"), Path.Combine(Path.GetTempPath(), "two.bin")];
        var data = new CountingFileDrop(paths);

        try
        {
            for (var i = 0; i < 20; i++)
                Assert.AreEqual(DragDropEffects.Copy, Raise(UIElement.PreviewDragOverEvent));
            Assert.AreEqual(DragDropEffects.None, Raise(UIElement.PreviewDropEvent, DragDropEffects.Move));
            data.OffersFiles = false;
            Assert.AreEqual(DragDropEffects.None, Raise(UIElement.PreviewDragOverEvent));
            Assert.AreEqual(DragDropEffects.None, Raise(UIElement.PreviewDropEvent));
            Assert.AreEqual(0, data.Reads);

            data.OffersFiles = true;
            Assert.AreEqual(DragDropEffects.Copy, Raise(UIElement.PreviewDropEvent));
            WpfTestHost.PumpUntil(() => !FileDropBehavior.GetCanAcceptFiles(window));
            Assert.AreEqual(DragDropEffects.None, Raise(UIElement.PreviewDragOverEvent));
            Assert.AreEqual(DragDropEffects.None, Raise(UIElement.PreviewDropEvent));
            Assert.AreEqual(1, data.Reads);
        }
        finally { release.Set(); }

        WpfTestHost.PumpUntil(() => !vm.IsBusy);
        Assert.AreEqual(paths.Length, analysis.Calls);
        CollectionAssert.AreEqual(paths, vm.Rows.Select(row => row.FullPath).ToArray());

        DragDropEffects Raise(RoutedEvent routedEvent, DragDropEffects allowed = DragDropEffects.Copy)
        {
            // WPF creates DragEventArgs internally. Raise its actual preview events on the bound window.
            var args = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), BindingFlags.Instance | BindingFlags.NonPublic,
                null, [data, DragDropKeyStates.LeftMouseButton, allowed, window, new Point()], null)!;
            args.RoutedEvent = routedEvent;
            window.RaiseEvent(args);
            Assert.IsTrue(args.Handled);
            return args.Effects;
        }
    });

    private sealed class CountingFileDrop(string[] paths) : IDataObject
    {
        internal int Reads { get; private set; }
        internal bool OffersFiles { get; set; } = true;

        public bool GetDataPresent(string format) => OffersFiles && format == DataFormats.FileDrop;
        public object GetData(string format) { Reads++; return paths; }
        public bool GetDataPresent(string format, bool autoConvert) => GetDataPresent(format);
        public object GetData(string format, bool autoConvert) => GetData(format);
        public string[] GetFormats(bool autoConvert) => GetFormats();
        public string[] GetFormats() => OffersFiles ? [DataFormats.FileDrop] : [];
        public object GetData(Type format) => throw new NotSupportedException();
        public bool GetDataPresent(Type format) => false;
        public void SetData(string format, object data, bool autoConvert) => throw new NotSupportedException();
        public void SetData(string format, object data) => throw new NotSupportedException();
        public void SetData(Type format, object data) => throw new NotSupportedException();
        public void SetData(object data) => throw new NotSupportedException();
    }
}
