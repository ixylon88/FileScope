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

    internal FolderPriorityEditor(ResultsViewModel results)
    {
        Draft = results.Priorities;
        var roots = new Dictionary<string, FolderNode>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        foreach (var row in results.Rows)
        {
            var root = Draft.BaseFor(row.File.Root);
            if (!roots.TryGetValue(root.Path, out var current))
            {
                current = new(root, root.Path, null);
                roots.Add(root.Path, current);
                _roots.Add(current);
                _nodes.Add(current);
            }

            // Stop at the first known directory. All its ancestors are already indexed.
            foreach (var path in FolderPriorities.Subfolders(row.File))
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
            if (row.CurrentGroup > 0) current.DuplicateCount++;
        }

        // Every parent precedes its children. A reverse pass counts the whole subtree once.
        for (var index = _nodes.Count - 1; index >= 0; index--)
        {
            var node = _nodes[index];
            if (node.Parent != null) node.Parent.DuplicateCount += node.DuplicateCount;
            node.Branches.Sort(CompareNames);
        }
        _roots.Sort(CompareNames);
        Filter();
        RefreshSources();
    }

    private static int CompareNames(FolderNode a, FolderNode b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);

    internal FolderPriorities Draft { get; private set; }
    public IReadOnlyList<FolderNode> Roots { get; private set => SetProperty(ref field, value); } = [];
    public bool DuplicatesOnly
    {
        get;
        set { if (SetProperty(ref field, value)) Filter(); }
    } = true;

    private void Filter()
    {
        if (DuplicatesOnly && Selected?.DuplicateCount == 0) Selected = null;
        foreach (var node in _nodes) node.Filter(DuplicatesOnly);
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

    public string ProfileSummary
    {
        get
        {
            var active = Draft.Overrides.Keys.Count(_folders.ContainsKey);
            return Strings.Format("PrioritySummary", active, Draft.Overrides.Count - active);
        }
    }

    public IEnumerable<string> Inactive => Draft.Overrides.Keys.Where(path => !_folders.ContainsKey(path)).Order(StringComparer.Ordinal);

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

    private void RefreshSources()
    {
        foreach (var node in _nodes)
            if (node.Parent != null) node.Source = Draft.Overrides.GetValueOrDefault(node.Path, node.Parent.Source);
    }

    private void ShowSelection()
    {
        Valid = true;
        _input = Selected is { IsExplicit: true } node ? node.Source.Priority.ToString(Strings.Culture) : "";
        OnPropertyChanged(nameof(PriorityText));
        OnPropertyChanged(nameof(Origin));
    }
}
