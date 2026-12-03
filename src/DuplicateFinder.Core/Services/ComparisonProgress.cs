using DuplicateFinder.Core.Models;

namespace DuplicateFinder.Core.Services;

/// <summary>Counts classified candidates across every group in a comparison pass.</summary>
internal sealed class ComparisonProgress(IProgress<ScanProgress> target, string stage, int total) : IProgress<int>
{
    private int _completed;
    private string _path = "";
    private int _classes, _classesTried;
    private double _fileBytes, _comparedBytes;
    private int _lastPercent;

    internal void BeginFile(FoundFile file, bool namedStreams, int classes)
    {
        _path = file.Path;
        _classes = classes;
        _fileBytes = namedStreams ? file.Manifest!.Sum(stream => (double)stream.Length) : file.Size.GetValueOrDefault();
        _lastPercent = 0;
        target.Report(new(stage, _path, _completed, total));
    }

    internal void BeginAttempt(int remainingClasses)
    {
        // If a reference disappears, its replacement retries the same class.
        _classesTried = _classes - remainingClasses;
        _comparedBytes = 0;
    }

    public void Report(int matchedBytes)
    {
        if (_fileBytes <= 0) return;
        _comparedBytes += matchedBytes;
        var fraction = (_classesTried + Math.Min(1, _comparedBytes / _fileBytes)) / _classes;
        var percent = (int)(100 * fraction);
        // Bound notifications on large files. A retried reference must not rewind the bar.
        if (percent <= _lastPercent || percent >= 100) return;
        _lastPercent = percent;
        target.Report(new(stage, _path, _completed, total) { FileFraction = fraction });
    }

    internal void FinishFile() => target.Report(new(stage, _path, ++_completed, total));
}
