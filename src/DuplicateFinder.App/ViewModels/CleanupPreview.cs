using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App.ViewModels;

/// <summary>Both choices refer to the same keepers, including those hidden by the filter.</summary>
internal sealed record CleanupPreview(CleanupPlan Filtered, CleanupPlan All)
{
    internal int ComparisonCount { get; private init; }
    internal int AllGroups { get; private init; }
    internal int FilteredGroups { get; private init; }

    internal static Task<CleanupPreview> PrepareAsync(IEnumerable<FoundFile> files, FoundFile[]? visible,
        FolderPriorities priorities, CleanupRule rule, int comparisonCount, CancellationToken token) =>
        Task.Run(() =>
        {
            var all = CleanupPlan.Create(CancellableFiles(), rule: rule, priorities: priorities);
            token.ThrowIfCancellationRequested();
            var filtered = all;
            if (visible != null && all.Items.Count > 0)
            {
                var inView = visible.ToHashSet();
                filtered = all with { Items = all.Items.Where(item => inView.Contains(item.File)).ToArray() };
            }
            token.ThrowIfCancellationRequested();
            var groups = all.Groups;
            return new CleanupPreview(filtered, all)
            {
                ComparisonCount = comparisonCount,
                AllGroups = groups,
                FilteredGroups = ReferenceEquals(filtered, all) ? groups : filtered.Groups
            };

            IEnumerable<FoundFile> CancellableFiles()
            {
                foreach (var file in files)
                {
                    token.ThrowIfCancellationRequested();
                    yield return file;
                }
            }
        }, token);
}
