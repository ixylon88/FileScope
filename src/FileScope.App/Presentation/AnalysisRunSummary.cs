using System.Globalization;
using FileScope.Core.Models;

namespace FileScope.App.Presentation;

/// <summary>A frozen summary of the results returned by one analysis batch.</summary>
public sealed record AnalysisRunSummary(TimeSpan Elapsed, int ProcessedFiles, decimal TotalBytes, int UnknownSizeFiles)
{
    public static AnalysisRunSummary Capture(TimeSpan elapsed, IEnumerable<FileAnalysisResult> results)
    {
        var totals = new Totals();
        foreach (var result in results) totals.Add(result);
        return totals.Snapshot(elapsed);
    }

    // Accumulate during publication. Cancellation must not count results
    // left over from an earlier run or require another pass over the grid.
    internal sealed class Totals
    {
        private int _processed;
        private int _unknown;
        private decimal _bytes;

        internal void Add(FileAnalysisResult result)
        {
            _processed++;
            if (result.Length is >= 0) _bytes += result.Length.Value;
            else _unknown++;
        }

        // Decimal preserves exact integral totals even when their sum exceeds Int64.
        // These are logical file sizes per result, not measured physical I/O bytes.
        internal AnalysisRunSummary Snapshot(TimeSpan elapsed) => new(elapsed, _processed, _bytes, _unknown);
    }

    public string Format(LocalizationService strings)
    {
        var duration = Elapsed.ToString(Elapsed.Days > 0 ? @"d\.hh\:mm\:ss\.fff" : @"hh\:mm\:ss\.fff",
            CultureInfo.InvariantCulture);
        var text = strings.Format("RunSummary", duration, TotalBytes);
        return UnknownSizeFiles > 0 ? $"{text} {strings.Format("RunSummaryUnknownSizes", UnknownSizeFiles)}" : text;
    }
}
