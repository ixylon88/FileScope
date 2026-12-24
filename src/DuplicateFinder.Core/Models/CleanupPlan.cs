namespace DuplicateFinder.Core.Models;

public enum CleanupRule { AllStreams, MainStreamOnly }

public sealed record CleanupItem(FoundFile File, FoundFile? Keeper)
{
    public CleanupRule Rule { get; internal init; }
    internal FolderPriorities Priorities { get; init; } = FolderPriorities.Default;
    internal ReadOnlyMemory<FoundFile> AlternateKeepers { get; init; }
}

public sealed record CleanupPlan(IReadOnlyList<CleanupItem> Items, CleanupRule Rule = CleanupRule.AllStreams)
{
    public int Groups => Items.Select(i => i.File.Group).Distinct().Count();

    // Both numbers identify byte-verified classes across the scan. Zero is never a match.
    internal static int ClassOf(FoundFile file, CleanupRule rule) => rule switch
    {
        CleanupRule.AllStreams => file.Variant,
        CleanupRule.MainStreamOnly => file.Group,
        _ => throw new ArgumentOutOfRangeException(nameof(rule))
    };

    public static CleanupPlan Create(IEnumerable<FoundFile> scan, Func<FoundFile, bool>? inScope = null,
        CleanupRule rule = CleanupRule.AllStreams, FolderPriorities? priorities = null)
    {
        priorities ??= FolderPriorities.Default;
        bool Eligible(FoundFile file) => rule == CleanupRule.MainStreamOnly
            ? file.NotFound?.Path != file.Path
            : file.Diagnostic == null && file.Streams != StreamComparison.Unknown;

        var items = new List<(CleanupItem Item, int Priority)>();
        var confirmed = scan.Where(file => ClassOf(file, rule) > 0)
            .Select(file => (File: file, priorities.Resolve(file).Priority));
        foreach (var copies in confirmed.GroupBy(copy => ClassOf(copy.File, rule)))
        {
            var priority = copies.Max(copy => copy.Priority);
            FoundFile[]? keepers = null;
            foreach (var (file, rank) in copies)
            {
                if (rank >= priority || file.IsHardLink || !Eligible(file) || inScope?.Invoke(file) == false)
                {
                    continue;
                }

                keepers ??= copies.Where(copy => copy.Priority == priority && Eligible(copy.File)).Select(copy => copy.File).ToArray();
                if (keepers.Length == 0) break;

                items.Add((new(file, keepers[0]) { Rule = rule, Priorities = priorities, AlternateKeepers = keepers.AsMemory(1) }, rank));
            }
        }

        return new(items.OrderBy(i => i.Priority).ThenBy(i => i.Item.File.Path, StringComparer.Ordinal).Select(i => i.Item).ToArray(), rule);
    }
}

public sealed record RecycleResult(FoundFile File, bool Moved, string? Reason, bool Unconfirmed = false)
{
    public MissingPath? NotFound { get; init; }
    public IReadOnlyList<string> MissingCopies { get; init; } = [];
    public IReadOnlyList<string> ChangedCopies { get; init; } = [];
}
