using System.Windows;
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

    private void PublishCandidates(IReadOnlyList<SizeCandidateGroup> groups)
    {
        if (_overview is not { IsReady: false }) return;
        _overview.Prepare(groups);
        if (groups.Count > 0 && !_candidateDismissed) ShowCandidates(activate: false);
    }

    private void ShowCandidates(bool activate)
    {
        if (_overview is null) return;
        if (_candidateWindow == null)
        {
            var window = new CandidateOverviewWindow(_preferences.CloseCandidateOverviewAfterScan, SaveAutoClose)
            {
                DataContext = _overview,
                Owner = this,
                ShowActivated = activate
            };
            window.Closed += (_, _) => { _candidateWindow = null; _candidateDismissed = true; };
            _candidateWindow = window;
            window.Show();
        }
        else if (activate)
        {
            if (_candidateWindow.WindowState == WindowState.Minimized) _candidateWindow.WindowState = WindowState.Normal;
            _candidateWindow.Activate();
        }
    }

    private bool SaveAutoClose(bool enabled)
    {
        if (enabled == _preferences.CloseCandidateOverviewAfterScan) return true;
        var next = _preferences with { CloseCandidateOverviewAfterScan = enabled };
        if (!TrySave(next)) return false;
        _preferences = next;
        return true;
    }
}
