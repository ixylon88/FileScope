using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App;

public partial class MainWindow
{
    private CandidateOverviewViewModel? _overview;
    private CandidateOverviewWindow? _candidateWindow;
    private bool _candidateDismissed;

    public RelayCommand CandidateOverviewCommand => field ??= new(() => ShowCandidates(activate: true), () => _overview != null);

    private void SetOverview(CandidateOverviewViewModel? overview)
    {
        _overview = overview;
        if (_candidateWindow != null) _candidateWindow.DataContext = overview;
        CandidateOverviewCommand.NotifyCanExecuteChanged();
    }

    private async Task<ScanResult> ScanWithOverviewAsync(CandidateOverviewViewModel overview, CancellationToken token)
    {
        var roots = GetScanRoots();
        var options = _preferences.Search;
        var progress = new CandidateProgress(_progress);
        using var work = CancellationTokenSource.CreateLinkedTokenSource(token);
        var scan = ScanAsync();
        var overviewReady = PrepareOverviewAsync();
        await Task.WhenAll(scan, overviewReady);
        return await scan;

        async Task<ScanResult> ScanAsync()
        {
            try
            {
                var result = await Task.Run(() => _scanner.ScanAsync(roots, options, progress, work.Token), work.Token);
                work.Token.ThrowIfCancellationRequested();
                // Some scanners deliver candidates only with the final result.
                progress.CandidatesReady(result.CandidateGroups);
                _progress.Take();
                DisplayProgress(new(ScanStage.DisplayResults, "", 0, 0));
                return result;
            }
            catch { work.Cancel(); throw; }
        }

        async Task PrepareOverviewAsync()
        {
            try
            {
                var groups = await progress.Candidates.WaitAsync(work.Token);
                await overview.PrepareAsync(groups, work.Token);
                work.Token.ThrowIfCancellationRequested();
                if (overview.HasGroups && !_candidateDismissed) ShowCandidates(activate: false);
            }
            catch { work.Cancel(); throw; }
        }
    }

    // Retain the first size selection for this run even if it finishes before the next progress tick.
    private sealed class CandidateProgress(IProgress<ScanProgress> status) : IScanCandidateProgress
    {
        private readonly TaskCompletionSource<IReadOnlyList<SizeCandidateGroup>> _candidates =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task<IReadOnlyList<SizeCandidateGroup>> Candidates => _candidates.Task;
        public void CandidatesReady(IReadOnlyList<SizeCandidateGroup> groups) => _candidates.TrySetResult(groups);
        public void Report(ScanProgress update) => status.Report(update);
    }

    private void ShowCandidates(bool activate)
    {
        if (_overview is null) return;
        if (_candidateWindow is { } existing)
        {
            if (activate) existing.BringForward();
            return;
        }

        var window = new CandidateOverviewWindow(_preferences.CloseCandidateOverviewAfterScan, SaveAutoCloseAsync)
        {
            DataContext = _overview,
            Owner = this,
            ShowActivated = activate
        };
        window.Closed += (_, _) =>
        {
            _candidateWindow = null;
            _candidateDismissed = true;
        };
        _candidateWindow = window;
        window.Show();
    }

    private Task<bool> SaveAutoCloseAsync(bool enabled) => _writes.EnqueueAsync(async () =>
    {
        if (enabled == _preferences.CloseCandidateOverviewAfterScan) return true;
        var next = _preferences with { CloseCandidateOverviewAfterScan = enabled };
        if (!await TrySaveAsync(_preferences, next)) return false;
        _preferences = next;
        return true;
    });
}
