using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace FileScope.Ui.Tests;

// Alternate direct file-name matches with rows that match only the preview.
// Hold the old search on its last eligible row until the new view has won.
internal sealed class LargeAppearanceChecks(bool language, string hex) : IDisposable
{
    private readonly ManualResetEventSlim _entered = new();
    private readonly ManualResetEventSlim _release = new();
    internal string Query { get; } = language
        ? LocalizationService.Instance.GetString("Signature_NoEmbeddedSignature", CultureInfo.GetCultureInfo("de"))
        : "-pBQUDe";
    internal SearchSource Source => language ? SearchSource.Signature : SearchSource.Checksum;
    internal string ExpectedHash(bool preview) => preview && !language ? DigestFormatter.Format(hex, HashFormat.Base64Url) : hex;
    internal PausedResultHashes LastRow => field ??= new(Dispatcher.CurrentDispatcher, _entered, _release)
    {
        [ChecksumAlgorithm.SHA256] = hex
    };

    internal void Run(string product, DataGrid grid, IReadOnlyList<INotifyPropertyChanged> rows,
        Func<bool> filtering, Action<string> search, Action<Action<Window>> open, Action<bool, bool> verify,
        bool requireBoundedUpdates = false)
    {
        var selected = grid.SelectedItem;
        Assert.IsNotNull(selected);
        var changes = new List<NotifyCollectionChangedAction>();
        void Changed(object? sender, NotifyCollectionChangedEventArgs args) => changes.Add(args.Action);
        var items = (INotifyCollectionChanged)grid.Items;
        items.CollectionChanged += Changed;
        try
        {
            try
            {
                Assert.IsFalse(_entered.IsSet);
                search(Query);
                WpfTestHost.PumpUntil(() => _entered.IsSet || !filtering(), timeoutSeconds: 60);
                Assert.IsTrue(_entered.IsSet && filtering());
                open(dialog =>
                {
                    WpfTestHost.CheckAtInputPriority(() =>
                    {
                        Assert.IsTrue(filtering());
                        Assert.IsEmpty(changes);
                        Preview(dialog);
                    });
                    Wait();
                    Assert.AreEqual(NotifyCollectionChangedAction.Reset, changes.Single());
                    LastRow.ReleaseAndWaitForCallback();
                    Assert.AreEqual(NotifyCollectionChangedAction.Reset, changes.Single());
                    Check(true, true);
                });
            }
            finally { _release.Set(); }

            Wait();
            Check(false, true);
            // Time ordinary previews independently of the paused search and dialog startup.
            Measure(true);
            search("");
            Wait();
            Measure(false);
        }
        finally { items.CollectionChanged -= Changed; }

        void Wait() => WpfTestHost.PumpUntil(() => !filtering(), timeoutSeconds: 60);

        void Check(bool preview, bool text)
        {
            Assert.AreEqual(preview && language ? "de" : "en", LocalizationService.Instance.Culture.Name);
            Assert.AreSame(selected, grid.SelectedItem);
            Assert.HasCount(1, grid.SelectedItems);
            verify(preview, text);
        }

        void Measure(bool text)
        {
            open(dialog =>
            {
                var notifications = 0;
                void Notified(object? sender, PropertyChangedEventArgs args) => notifications++;
                PropertyChangedEventHandler observe = Notified;
                foreach (var row in rows) row.PropertyChanged += observe;
                changes.Clear();
                var clock = new Stopwatch();
                try
                {
                    var input = grid.Dispatcher.InvokeAsync(() => (clock.Elapsed, notifications, changes.Count, filtering()),
                        DispatcherPriority.Input);
                    clock.Start();
                    Preview(dialog);
                    var returned = clock.Elapsed;
                    Wait();
                    clock.Stop();
                    Assert.IsTrue(input.Task.IsCompletedSuccessfully);
                    var (elapsed, notified, resets, busy) = input.Result;
                    if (requireBoundedUpdates)
                    {
                        Assert.AreEqual(0, resets, "Input precedes any reset for the new query.");
                        Assert.AreEqual(text, busy);
                        Assert.AreEqual(text ? 1 : 0, changes.Count);
                        Assert.IsTrue(notifications > 0 && notifications < rows.Count,
                            $"Expected notifications for bound rows only, got {notifications} for {rows.Count} rows.");
                    }
                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"{product} appearance {rows.Count} files, {(language ? "language" : "format")}, text {text}, " +
                        $"return {returned.TotalMilliseconds:F1} ms, input {elapsed.TotalMilliseconds:F1} ms, " +
                        $"notifications {notified}/{notifications}, resets {resets}/{changes.Count}, filtering {busy}, " +
                        $"idle {clock.Elapsed.TotalMilliseconds:F1} ms, visible {grid.Items.Count}."));
                }
                finally
                {
                    foreach (var row in rows) row.PropertyChanged -= observe;
                }
                Assert.IsTrue(changes.Count <= 1 && changes.All(change => change == NotifyCollectionChangedAction.Reset));
                if (text) Assert.HasCount(1, changes);
                Check(true, text);
            });
            Wait();
            Check(false, text);
        }
    }

    private void Preview(Window dialog)
    {
        var header = OptionsHeaderChecks.From(dialog);
        if (language)
        {
            var selector = header.LanguageSelector;
            selector.SelectedItem = selector.Items.Cast<LanguageOption>().Single(item => item.CultureName == "de");
        }
        else
        {
            var selector = header.HashFormatSelector;
            selector.SelectedItem = selector.Items.Cast<FilterOption<HashFormat>>().Single(item => item.Value == HashFormat.Base64Url);
        }
    }

    public void Dispose()
    {
        _entered.Dispose();
        _release.Dispose();
    }
}
