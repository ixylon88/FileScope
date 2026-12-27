using System.Globalization;
using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App.ViewModels;

internal sealed class FolderNode(SearchRoot source, string path, FolderNode? parent) : ObservableObject
{
    internal FolderNode? Parent { get; } = parent;
    internal List<FolderNode> Branches { get; } = [];
    public string Path { get; } = path;
    public string Name { get; } = parent == null ? path : System.IO.Path.GetFileName(path);
    public bool IsRoot => Parent == null;
    public bool IsExpanded { get; set => SetProperty(ref field, value); } = parent == null;
    public int DuplicateCount { get; internal set; }
    public bool IsExplicit => !IsRoot && Source.Path == Path;
    public SearchRoot Source
    {
        get;
        internal set
        {
            if (SetProperty(ref field, value)) OnPropertyChanged(nameof(IsExplicit));
        }
    } = source;
    public IReadOnlyList<FolderNode> Children { get; internal set => SetProperty(ref field, value); } = [];

    internal void Filter(bool duplicatesOnly) =>
        Children = duplicatesOnly ? Branches.Where(node => node.DuplicateCount > 0).ToArray() : Branches;
}

/// <summary>Edits a draft over all remaining results, including filtered and collapsed rows.</summary>
internal sealed class FolderPriorityEditor : ObservableObject
{
    private static LocalizationService Strings => LocalizationService.Instance;
    private readonly List<FolderNode> _nodes = [];
    private readonly List<FolderNode> _roots = [];
    private readonly Dictionary<string, FolderNode> _folders = new(StringComparer.Ordinal);
    private string _input = "";

    internal static Task<FolderPriorityEditor> PrepareAsync(IEnumerable<(FoundFile File, bool IsDuplicate)> files,
        FolderPriorities priorities, CancellationToken token) =>
        Task.Run(() => new FolderPriorityEditor(files, priorities, token), token);

    // All nodes are still unbound here. Publish only the complete tree and its preview inputs.
    private FolderPriorityEditor(IEnumerable<(FoundFile File, bool IsDuplicate)> files,
        FolderPriorities priorities, CancellationToken token)
    {
        Draft = priorities;
        var copies = new List<FoundFile>();
        var roots = new Dictionary<string, FolderNode>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        foreach (var (file, isDuplicate) in files)
        {
            token.ThrowIfCancellationRequested();
            var root = Draft.BaseFor(file.Root);
            if (!roots.TryGetValue(root.Path, out var current))
            {
                current = new(root, root.Path, null);
                roots.Add(root.Path, current);
                _roots.Add(current);
                _nodes.Add(current);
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
                var child = new FolderNode(current.Source, path, current);
                _folders.Add(path, child);
                _nodes.Add(child);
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
        for (var index = _nodes.Count - 1; index >= 0; index--)
        {
            token.ThrowIfCancellationRequested();
            var node = _nodes[index];
            if (node.Parent != null) node.Parent.DuplicateCount += node.DuplicateCount;
            node.Branches.Sort(CompareNames);
        }
        _roots.Sort(CompareNames);
        Filter(token);
        RefreshSources(token);
        token.ThrowIfCancellationRequested();
    }

    private static int CompareNames(FolderNode a, FolderNode b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);

    internal IReadOnlyList<FoundFile> Copies { get; }
    internal FolderPriorities Draft { get; private set; }
    public IReadOnlyList<FolderNode> Roots { get; private set => SetProperty(ref field, value); } = [];
    public bool DuplicatesOnly
    {
        get;
        set { if (SetProperty(ref field, value)) Filter(); }
    } = true;

    private void Filter(CancellationToken token = default)
    {
        if (DuplicatesOnly && Selected?.DuplicateCount == 0) Selected = null;
        foreach (var node in _nodes)
        {
            token.ThrowIfCancellationRequested();
            node.Filter(DuplicatesOnly);
        }
        Roots = DuplicatesOnly ? _roots.Where(node => node.DuplicateCount > 0).ToArray() : _roots;
    }

    public FolderNode? Selected
    {
        get;
        set
        {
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
            var entries = Draft.Overrides.Values.Where(entry => entry.Path != node.Path);
            if (value.Length > 0) entries = entries.Append(new(node.Path, priority));
            SetDraft(entries);
        }
    }

    public string ProfileSummary => Strings.Format("PrioritySummary", Draft.Overrides.Count - Inactive.Count, Inactive.Count);
    public IReadOnlyList<string> Inactive { get; private set; } = [];

    internal void Load(IEnumerable<SearchRoot> entries)
    {
        SetDraft(entries);
        ShowSelection();
    }

    private void SetDraft(IEnumerable<SearchRoot> entries)
    {
        Draft = Draft.WithOverrides(entries);
        RefreshSources();
        OnPropertyChanged(nameof(ProfileSummary));
        OnPropertyChanged(nameof(Inactive));
        OnPropertyChanged(nameof(Origin));
        OnPropertyChanged(nameof(Draft));
    }

    private void RefreshSources(CancellationToken token = default)
    {
        foreach (var node in _nodes)
        {
            token.ThrowIfCancellationRequested();
            if (node.Parent != null) node.Source = Draft.Overrides.GetValueOrDefault(node.Path, node.Parent.Source);
        }
        Inactive = Draft.Overrides.Keys.Where(path => !_folders.ContainsKey(path)).Order(StringComparer.Ordinal).ToArray();
    }

    private void ShowSelection()
    {
        Valid = true;
        _input = Selected is { IsExplicit: true } node ? node.Source.Priority.ToString(Strings.Culture) : "";
        OnPropertyChanged(nameof(PriorityText));
        OnPropertyChanged(nameof(Origin));
    }
}
