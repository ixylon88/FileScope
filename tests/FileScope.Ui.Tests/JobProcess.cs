using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FileScope.Core.Files;
using FileScope.TestSupport;

namespace FileScope.Ui.Tests;

/// <summary>The filtered test host runs the actual App, including OnStartup, resources and first-render recovery.</summary>
internal static class JobProcess
{
    private const string ChildProfile = "FILESCOPE_JOB_TEST_PROFILE";
    private const string ChildAction = "FILESCOPE_JOB_TEST_ACTION";
    private enum Launch { Interrupt, ReadRestart, Later, Acknowledge }

    internal static Task RunAsync(Type suite, bool duplicates, bool? afterTransfer, Action<JobFixture> saveSettings,
        Func<JobFixture, Action, ApplicationUnderTest> create, Action<Window, JobFixture> start,
        [CallerMemberName] string method = "")
    {
        if (Environment.GetEnvironmentVariable(ChildProfile) is { } name)
        {
            Assert.AreEqual(Path.GetFileName(name), name);
            Assert.StartsWith("FileScope-job-", name);
            var child = new JobFixture(Path.Combine(Path.GetTempPath(), name), duplicates);
            var launch = Enum.Parse<Launch>(Environment.GetEnvironmentVariable(ChildAction)!);
            return RunApplicationAsync(child, launch, create, start);
        }

        return JobFixture.RunAsync(duplicates, async files =>
        {
            saveSettings(files);
            await LaunchAsync(suite, method, files, Launch.Interrupt, afterTransfer.HasValue);
            var pending = FileOperationJournal.PendingFiles(files.Journals);
            if (afterTransfer == null)
            {
                Assert.IsEmpty(pending);
                await LaunchAsync(suite, method, files, Launch.ReadRestart);
                Assert.IsEmpty(FileOperationJournal.PendingFiles(files.Journals));
                files.CheckFiles(0);
                return;
            }

            var path = pending.Single();
            var moved = afterTransfer.Value ? 2 : 1;
            await CheckInterruptedBatchAsync(replaced: false);
            await TestDirectory.RetrySharingViolationAsync(() => files.ReplaceMovedFile(moved));
            string other;
            using (var journal = new FileOperationJournal(files.Journals))
            {
                journal.Prepare([Path.Combine(files.Root, "other")]);
                other = journal.FileName;
            }

            var unchanged = File.ReadAllText(other);
            await LaunchAsync(suite, method, files, Launch.Later);
            await CheckInterruptedBatchAsync(replaced: true);
            Assert.AreEqual(unchanged, File.ReadAllText(other));

            await LaunchAsync(suite, method, files, Launch.Acknowledge);
            files.CheckFiles(moved, replaced: true);
            Assert.AreEqual(other, FileOperationJournal.PendingFiles(files.Journals).Single());
            Assert.AreEqual(unchanged, File.ReadAllText(other));

            async Task CheckInterruptedBatchAsync(bool replaced)
            {
                using var journal = await TestDirectory.ClaimJournalAfterExitAsync(path);
                files.CheckJournal(journal, JournalState.Unconfirmed);
                await TestDirectory.RetrySharingViolationAsync(() => files.CheckFiles(moved, replaced));
            }
        });
    }

    private static async Task LaunchAsync(Type suite, string method, JobFixture files, Launch launch, bool writes = false)
    {
        var host = new ProcessStartInfo(Path.ChangeExtension(suite.Assembly.Location, ".exe"))
        {
            WorkingDirectory = files.Root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        host.ArgumentList.Add("--filter");
        host.ArgumentList.Add($"FullyQualifiedName={suite.FullName}.{method}");
        host.Environment[ChildProfile] = Path.GetFileName(files.Root);
        host.Environment[ChildAction] = launch.ToString();
        using var process = Process.Start(host)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            if (launch == Launch.Interrupt)
            {
                // The worker publishes its PID only at the requested call. Never kill by name or by a supplied PID.
                var marker = Path.Combine(files.Root, "paused");
                while (!File.Exists(marker) && !process.HasExited) await Task.Delay(25, timeout.Token);
                if (File.Exists(marker))
                {
                    Assert.AreEqual(process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), File.ReadAllText(marker));
                    if (writes)
                    {
                        using var active = FileOperationJournal.OpenPending(FileOperationJournal.PendingFiles(files.Journals).Single());
                        Assert.IsNull(active, "The paused app must still own the operation.");
                    }
                    process.Kill();
                    await process.WaitForExitAsync(timeout.Token);
                    await Task.WhenAll(output, error);
                    return;
                }
            }

            await process.WaitForExitAsync(timeout.Token);
            var log = await output + await error;
            Assert.AreEqual(0, process.ExitCode, $"{launch}: {log}");
            Assert.AreNotEqual(Launch.Interrupt, launch, log);
            Assert.IsTrue(File.Exists(Path.Combine(files.Root, launch.ToString())), log);
        }
        finally
        {
            if (!process.HasExited) process.Kill();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    private static Task RunApplicationAsync(JobFixture files, Launch launch,
        Func<JobFixture, Action, ApplicationUnderTest> create, Action<Window, JobFixture> start)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var app = create(files, Pause);
                app.InitializeComponent();
                var dialogs = 0;
                Exception? failure = null;
                var finished = false;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
                timer.Tick += InspectStartup;
                timer.Start();
                app.Run();
                if (failure != null) throw new InvalidOperationException($"Failed during {launch}.", failure);
                Assert.IsTrue(finished, "The application exited before the startup check.");
                File.WriteAllText(Path.Combine(files.Root, launch.ToString()), "ok");
                completion.SetResult();

                void InspectStartup(object? sender, EventArgs args)
                {
                    if (app.MainWindow is not { IsVisible: true } window || app.StartupRecovery is not { } recovery) return;
                    try
                    {
                        if (!recovery.IsCompleted)
                        {
                            if (window.OwnedWindows.OfType<ReportDialog>().SingleOrDefault(w => w.IsVisible) is { } dialog)
                                InspectReport(files, launch, dialog, ++dialogs);
                            return;
                        }

                        timer.Stop();
                        recovery.GetAwaiter().GetResult();
                        Assert.AreEqual(launch is Launch.Later or Launch.Acknowledge ? 3 : 0, dialogs);
                        Assert.AreEqual(1, app.Windows.Count);
                        if (launch == Launch.Interrupt)
                        {
                            start(window, files);
                            return;
                        }

                        finished = true;
                        window.Close();
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                        timer.Stop();
                        app.Shutdown(1);
                    }
                }
            }
            catch (Exception ex) { completion.TrySetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;

        void Pause()
        {
            var marker = Path.Combine(files.Root, "paused");
            File.WriteAllText(marker + ".tmp", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            File.Move(marker + ".tmp", marker);
            using var block = new ManualResetEventSlim();
            block.Wait(TimeSpan.FromSeconds(50));
            throw new TimeoutException("The parent missed the interruption point.");
        }
    }

    private static void InspectReport(JobFixture files, Launch launch, ReportDialog dialog, int visit)
    {
        Assert.IsTrue(launch is Launch.Later or Launch.Acknowledge);
        var strings = LocalizationService.Instance;
        var list = (ListBox)dialog.FindName("Lines");
        var lines = list.Items.Cast<string>().ToArray();
        var sources = files.Sources;
        if (visit is 1 or 3)
        {
            Assert.AreEqual(strings["JournalInbox"], dialog.Title);
            Assert.HasCount(visit == 3 && launch == Launch.Acknowledge ? 1 : 2, lines);
            Assert.IsTrue(lines.Any(line => line.EndsWith(Path.Combine(files.Root, "other"), StringComparison.Ordinal)));
            if (visit == 3)
            {
                dialog.CloseCommand.Execute(null);
                return;
            }

            list.SelectedItem = lines.Single(line => line.EndsWith(sources[0], StringComparison.Ordinal));
            dialog.ConfirmCommand.Execute(null);
            return;
        }

        Assert.AreEqual(2, visit);
        Assert.AreEqual(strings["JournalTitle"], dialog.Title);
        var moved = strings[files.Folder == null ? "JournalMoved" : "MoveOutcome_Moved"];
        string Entry(int i) => sources[i] + (files.Folder == null ? "" : " → " + files.Destination(sources[i]));
        CollectionAssert.AreEqual(new[]
        {
            $"{moved} · {Entry(0)}", $"Ausgang unklar · {Entry(1)}", $"{strings["JournalPending"]} · {sources[2]}"
        }, lines);
        if (launch == Launch.Later) dialog.CloseCommand.Execute(null);
        else dialog.ConfirmCommand.Execute(null);
    }
}
