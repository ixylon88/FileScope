using System.IO;
using System.Windows;
using System.Windows.Input;
using FileScope.Core.Abstractions;
using FileScope.Core.Checksums;
using FileScope.Core.Files;
using FileScope.TestSupport;

namespace FileScope.Ui.Tests;

/// <summary>Pause inside a worker call even if the dispatcher has already requested cancellation.</summary>
internal sealed class JobGate : IDisposable
{
    private readonly ManualResetEventSlim _release = new();
    private int _entered;
    private int _returned;
    internal bool Entered => Volatile.Read(ref _entered) != 0;
    internal bool Returned => Volatile.Read(ref _returned) != 0;
    internal void Release() => _release.Set();

    internal void Hold()
    {
        if (Interlocked.Exchange(ref _entered, 1) != 0) return;
        if (!_release.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Job was never released.");
        Volatile.Write(ref _returned, 1);
    }

    public void Dispose()
    {
        Release();
        _release.Dispose();
    }
}

/// <summary>Block after a real checksum update, independently of the scanner's progress throttle.</summary>
internal sealed class JobChecksums(Action pause) : IChecksumStrategyFactory
{
    public IChecksumStrategy Create(ChecksumAlgorithm algorithm) =>
        new PausedChecksum(new ChecksumStrategyFactory().Create(algorithm), pause);

    private sealed class PausedChecksum(IChecksumStrategy inner, Action pause) : IChecksumStrategy
    {
        public ChecksumAlgorithm Algorithm => inner.Algorithm;
        public void Append(ReadOnlySpan<byte> data)
        {
            inner.Append(data);
            pause();
        }

        public string Complete() => inner.Complete();
        public void Dispose() => inner.Dispose();
    }
}

internal sealed class JobSignatures(Action<RevocationMode>? inspect = null) : ISignatureInspector
{
    public SignatureResult Inspect(FileStream file, string fullPath, RevocationMode revocationMode,
        CancellationToken cancellationToken = default)
    {
        inspect?.Invoke(revocationMode);
        return new(SignatureStatus.UnsupportedFormat, revocationMode);
    }
}

/// <summary>Every byte, including both equally preferred copies, belongs to this one test.</summary>
internal sealed class JobFixture(string root, bool duplicates)
{
    private const string Replacement = "A new file at the old name.";
    internal string Root => root;
    internal string Settings => Path.Combine(root, "settings.json");
    internal string Journals => Path.Combine(root, "operations");
    internal string Input => Path.Combine(root, "input");
    internal string[] Keepers => duplicates ? [Path.Combine(root, "one"), Path.Combine(root, "two")] : [];
    internal string[] Sources => [Path.Combine(Input, "A.bin"), Path.Combine(Input, "B.bin"), Path.Combine(Input, "C.bin")];
    internal string? Folder => duplicates ? null : "format";
    internal string Target => duplicates ? Path.Combine(root, "test-bin") : Path.Combine(Input, Folder!);
    internal string Destination(string source) => Path.Combine(Target, Path.GetFileName(source));

    internal static void PressEscape(Window window)
    {
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, Key.Escape)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        window.RaiseEvent(key);
        if (!key.Handled)
        {
            key.RoutedEvent = Keyboard.KeyDownEvent;
            window.RaiseEvent(key);
        }
        Assert.IsTrue(key.Handled);
    }

    internal static async Task RunAsync(bool duplicates, Func<JobFixture, Task> test)
    {
        var directory = Directory.CreateTempSubdirectory("FileScope-job-").FullName;
        try
        {
            var fixture = new JobFixture(directory, duplicates);
            Directory.CreateDirectory(fixture.Input);
            if (duplicates) Directory.CreateDirectory(fixture.Target);
            foreach (var keeper in fixture.Keepers) Directory.CreateDirectory(keeper);
            foreach (var source in fixture.Sources)
            {
                File.WriteAllText(source, Contents(source));
                foreach (var keeper in fixture.Keepers) File.Copy(source, Path.Combine(keeper, Path.GetFileName(source)));
            }
            await test(fixture);
        }
        finally { await TestDirectory.DeleteAsync(directory); }
    }

    // Different sizes make three independent duplicate groups. Each comparison needs multiple buffers.
    private static string Contents(string path) => new(Path.GetFileName(path)[0], 1024 * 1024 + Path.GetFileName(path)[0]);

    internal void CheckFiles(int moved, bool replaced = false)
    {
        var sources = Sources;
        for (var i = 0; i < sources.Length; i++)
        {
            var source = sources[i];
            var target = Destination(source);
            var newFile = replaced && i == moved - 1;
            Assert.AreEqual(i >= moved || newFile, File.Exists(source), source);
            Assert.AreEqual(i < moved, File.Exists(target), target);
            if (newFile) Assert.AreEqual(Replacement, File.ReadAllText(source));
            var contents = Contents(source);
            Assert.IsTrue(contents == File.ReadAllText(i < moved ? target : source), source);
            foreach (var keeper in Keepers)
                Assert.IsTrue(contents == File.ReadAllText(Path.Combine(keeper, Path.GetFileName(source))), keeper);
        }

        if (Directory.Exists(Target)) Assert.HasCount(moved, Directory.GetFiles(Target));
    }

    internal void ReplaceMovedFile(int moved) => File.WriteAllText(Sources[moved - 1], Replacement);

    internal void CheckJournal(FileOperationJournal journal, JournalState second)
    {
        var report = journal.ReadReport();
        Assert.AreEqual(Folder, report.DestinationFolder);
        CollectionAssert.AreEqual(Sources, report.Entries.Select(entry => entry.Source).ToArray());
        CollectionAssert.AreEqual(new[] { JournalState.Moved, second, JournalState.Pending },
            report.Entries.Select(entry => entry.State).ToArray());
    }
}
