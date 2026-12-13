using FileScope.Core.Files;

namespace DuplicateFinder.Core.Models;

public enum CleanupRule { AllStreams, MainStreamOnly }

public sealed record CleanupItem(FoundFile File, FoundFile? Keeper)
{
    public CleanupRule Rule { get; internal init; }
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
        CleanupRule rule = CleanupRule.AllStreams)
    {
        bool Eligible(FoundFile file) => rule == CleanupRule.MainStreamOnly
            ? file.NotFound?.Path != file.Path
            : file.Diagnostic == null && file.Streams != StreamComparison.Unknown;

        var items = new List<CleanupItem>();
        var confirmed = scan.Where(file => ClassOf(file, rule) > 0);
        foreach (var copies in confirmed.GroupBy(file => ClassOf(file, rule)))
        {
            var priority = copies.Max(f => f.Root.Priority);
            FoundFile[]? keepers = null;
            foreach (var file in copies)
            {
                if (file.Root.Priority >= priority || file.IsHardLink || !Eligible(file) || inScope?.Invoke(file) == false)
                {
                    continue;
                }

                keepers ??= copies.Where(f => f.Root.Priority == priority && Eligible(f)).ToArray();
                if (keepers.Length == 0) break;

                items.Add(new(file, keepers[0]) { Rule = rule, AlternateKeepers = keepers.AsMemory(1) });
            }
        }

        return new(items.OrderBy(i => i.File.Root.Priority).ThenBy(i => i.File.Path, StringComparer.Ordinal).ToArray(), rule);
    }
}

public sealed record RecycleResult(FoundFile File, bool Moved, string? Reason, bool Unconfirmed = false)
{
    public MissingPath? NotFound { get; init; }
    public IReadOnlyList<string> MissingCopies { get; init; } = [];
    public IReadOnlyList<string> ChangedCopies { get; init; } = [];
}
