using System.Collections.Immutable;
using System.Globalization;
using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App.ViewModels;

internal sealed class FolderNode(FolderPriorityEditor editor, SearchRoot root, string path, FolderNode? parent) : ObservableObject
{
    private IReadOnlyList<FolderNode> _matching = [];
    internal FolderNode? Parent { get; } = parent;
    internal List<FolderNode> Branches { get; } = [];
    public string Path { get; } = path;
    public string Name { get; } = parent == null ? path : System.IO.Path.GetFileName(path);
    public bool IsRoot => Parent == null;
    public bool IsExpanded { get; set => SetProperty(ref field, value); } = parent == null;
    public int DuplicateCount { get; internal set; }
    public bool IsExplicit => !IsRoot && editor.Overrides.ContainsKey(Path);
    public SearchRoot Source => Resolve(editor.Overrides);

    // Walk only the requested path. An explicit value equal to the parent's
    // priority still stops inheritance. Never cross the owning search root.
    private SearchRoot Resolve(ImmutableDictionary<string, SearchRoot> overrides)
    {
        var node = this;
        while (node.Parent is { } parent)
        {
            if (overrides.TryGetValue(node.Path, out var own)) return own;
            node = parent;
        }
        return root;
    }

    internal void RefreshSource(ImmutableDictionary<string, SearchRoot> previous)
    {
        if (IsRoot) return;
        var before = Resolve(previous);
        if (before == Source) return;
        OnPropertyChanged(nameof(Source));
        if ((before.Path == Path) != IsExplicit) OnPropertyChanged(nameof(IsExplicit));
    }

    public IReadOnlyList<FolderNode> Children => editor.DuplicatesOnly ? _matching : Branches;

    internal static IReadOnlyList<FolderNode> WithDuplicates(List<FolderNode> folders) =>
        folders.TrueForAll(node => node.DuplicateCount > 0)
            ? folders
            : folders.Where(node => node.DuplicateCount > 0).ToArray();

    internal bool PrepareFilter()
    {
        _matching = WithDuplicates(Branches);
        return !ReferenceEquals(_matching, Branches);
    }

    internal void NotifyChildren() => OnPropertyChanged(nameof(Children));
}

/// <summary>Edits a draft over all remaining results, including filtered and collapsed rows.</summary>
internal sealed class FolderPriorityEditor : ObservableObject
{
    private static LocalizationService Strings => LocalizationService.Instance;
    private readonly FolderPriorities _original;
    private readonly List<FolderNode> _roots = [];
    private readonly IReadOnlyList<FolderNode> _matchingRoots;
    private readonly Dictionary<string, FolderNode> _folders = new(StringComparer.Ordinal);
    private string _input = "";

    internal static Task<FolderPriorityEditor> PrepareAsync(IEnumerable<(FoundFile File, bool IsDuplicate)> files,
        FolderPriorities priorities, CancellationToken token) =>
        Task.Run(() => new FolderPriorityEditor(files, priorities, token), token);

    // All nodes are still unbound here. Publish only the complete tree and its preview inputs.
    private FolderPriorityEditor(IEnumerable<(FoundFile File, bool IsDuplicate)> files,
        FolderPriorities priorities, CancellationToken token)
    {
        _original = priorities;
        Snapshot = new(priorities);
        Overrides = priorities.Overrides.ToImmutableDictionary(StringComparer.Ordinal);
        var nodes = new List<FolderNode>();
        var copies = new List<FoundFile>();
        var roots = new Dictionary<string, FolderNode>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        foreach (var (file, isDuplicate) in files)
        {
            token.ThrowIfCancellationRequested();
            var root = priorities.BaseFor(file.Root);
            if (!roots.TryGetValue(root.Path, out var current))
            {
                current = new(this, root, root.Path, null);
                roots.Add(root.Path, current);
                _roots.Add(current);
                nodes.Add(current);
            }

            // Stop at the first known directory. All its ancestors are already indexed.
            foreach (var path in FolderPriorities.Subfolders(file))
            {
                if (_folders.TryGetValue(path, out var existing))
                {
                    current = existing;
                    break;
                }
                pending.Push(path);
            }
            while (pending.TryPop(out var path))
            {
                var child = new FolderNode(this, root, path, current);
                _folders.Add(path, child);
                nodes.Add(child);
                current.Branches.Add(child);
                current = child;
            }
            if (isDuplicate)
            {
                current.DuplicateCount++;
                copies.Add(file);
            }
        }
        Copies = copies;

        // Every parent precedes its children. A reverse pass counts the whole subtree once.
        for (var index = nodes.Count - 1; index >= 0; index--)
        {
            token.ThrowIfCancellationRequested();
            var node = nodes[index];
            if (node.Parent != null) node.Parent.DuplicateCount += node.DuplicateCount;
            node.Branches.Sort(CompareNames);
            if (node.PrepareFilter()) FilteredParents.Add(node);
        }
        _roots.Sort(CompareNames);
        _matchingRoots = FolderNode.WithDuplicates(_roots);
        Inactive = InactivePaths(Overrides);
        token.ThrowIfCancellationRequested();
    }

    private static int CompareNames(FolderNode a, FolderNode b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);

    internal IReadOnlyList<FoundFile> Copies { get; }
    internal ImmutableDictionary<string, SearchRoot> Overrides { get; private set; }
    internal Lazy<FolderPriorities> Snapshot { get; private set; }
    internal FolderPriorities Draft => Snapshot.Value;

    // Both views are fixed for the lifetime of the draft. A single flag switches
    // every getter, including collapsed folders awaiting a binding notification.
    internal List<FolderNode> FilteredParents { get; } = [];
    public IReadOnlyList<FolderNode> Roots => DuplicatesOnly ? _matchingRoots : _roots;
    public bool DuplicatesOnly
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            if (value && Selected?.DuplicateCount == 0) Selected = null;
            if (!ReferenceEquals(_matchingRoots, _roots)) OnPropertyChanged(nameof(Roots));
            OnPropertyChanged();
        }
    } = true;

    public FolderNode? Selected
    {
        get;
        set
        {
            // An old container can still receive input between two notification batches.
            if (DuplicatesOnly && value?.DuplicateCount == 0) value = null;
            if (!SetProperty(ref field, value)) return;
            OnPropertyChanged(nameof(CanEdit));
            ShowSelection();
        }
    }
    public bool CanEdit => Selected is { IsRoot: false };
    public bool Valid { get; private set => SetProperty(ref field, value); } = true;
    public string Origin => Selected == null ? Strings["PickFolder"] :
        Selected.IsRoot ? Strings.Format("RootPriority", Selected.Source.Priority) :
        Selected.IsExplicit ? Strings.Format("OwnPriority", Selected.Source.Priority) :
        Strings.Format("InheritedPriority", Selected.Source.Priority, Selected.Source.Path);

    // Empty restores inheritance. Typing the parent's number still creates an explicit boundary.
    public string PriorityText
    {
        get => _input;
        set
        {
            if (Selected is not { IsRoot: false } node || !SetProperty(ref _input, value)) return;
            var priority = 0;
            Valid = value.Length == 0 || int.TryParse(value, NumberStyles.Integer, Strings.Culture, out priority);
            if (!Valid) return;
            var entries = value.Length == 0 ? Overrides.Remove(node.Path) : Overrides.SetItem(node.Path, new(node.Path, priority));
            if (!ReferenceEquals(entries, Overrides)) SetDraft(entries);
        }
    }

    public string ProfileSummary => Strings.Format("PrioritySummary", Overrides.Count - Inactive.Count, Inactive.Count);
    public IReadOnlyList<string> Inactive { get; private set; }

    private string[] InactivePaths(ImmutableDictionary<string, SearchRoot> entries) =>
        entries.Keys.Where(path => !_folders.ContainsKey(path)).Order(StringComparer.Ordinal).ToArray();

    // Only replacing the profile can change the set of paths outside this tree.
    internal (ImmutableDictionary<string, SearchRoot> Entries, string[] Inactive) PrepareProfile(IEnumerable<SearchRoot> folders)
    {
        var entries = folders.ToImmutableDictionary(folder => folder.Path, StringComparer.Ordinal);
        return (entries, InactivePaths(entries));
    }

    internal void Load((ImmutableDictionary<string, SearchRoot> Entries, string[] Inactive) profile)
    {
        Inactive = profile.Inactive;
        SetDraft(profile.Entries);
        OnPropertyChanged(nameof(Inactive));
        ShowSelection();
    }

    private void SetDraft(ImmutableDictionary<string, SearchRoot> entries)
    {
        // Keep each edit independent of later input. The preview worker freezes
        // only the surviving draft after the existing delay.
        var original = _original;
        Overrides = entries;
        Snapshot = new(() => original.WithOverrides(entries.Values));
        OnPropertyChanged(nameof(ProfileSummary));
        OnPropertyChanged(nameof(Origin));
        OnPropertyChanged(nameof(Draft));
    }

    private void ShowSelection()
    {
        Valid = true;
        _input = Selected is { IsExplicit: true } node ? node.Source.Priority.ToString(Strings.Culture) : "";
        OnPropertyChanged(nameof(PriorityText));
        OnPropertyChanged(nameof(Origin));
    }
}
