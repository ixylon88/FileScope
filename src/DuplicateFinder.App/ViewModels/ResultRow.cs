using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App.ViewModels;

public sealed class ResultRow(FoundFile file, HashFormat hashFormat = HashFormat.HexUpper) : ObservableObject, IDeferredFileDetails
{
    private static LocalizationService Strings => LocalizationService.Instance;
    private FileHashDisplay _hashes = new(file.Hashes, hashFormat);
    private LocalizedTextCache _details;
    private Task? _hardLinkCheck;

    public FoundFile File { get; } = file;
    // Only the indexed values are shared. A retained grid row must not keep the
    // other rows, their view or the window alive. Scan indices survive removals.
    internal struct Values
    {
        internal SearchRoot Source;
        internal SearchHit? Hint;
    }

    internal sealed class Presentation(int count)
    {
        internal HashFormat Format { get; set; }
        internal Values[] Items { get; set; } = new Values[count];
        internal HashSet<int> MixedGroups { get; set; } = [];
    }

    internal Presentation? State { get; set; }
    public SearchRoot PrioritySource => State?.Items[ScanIndex].Source ?? File.Root;
    public SearchHit? MatchHint
    {
        get => State?.Items[ScanIndex].Hint;
        internal set => SetProperty(ref State!.Items[ScanIndex].Hint, value);
    }

    internal void NotifyChanges(Values previous)
    {
        if (previous.Source != PrioritySource)
        {
            OnPropertyChanged(nameof(PrioritySource));
            OnPropertyChanged(nameof(Details));
        }
        if (previous.Hint != MatchHint) OnPropertyChanged(nameof(MatchHint));
    }

    public bool IsComparisonCopy => MatchHint == SearchHit.Comparison;
    internal int ScanIndex { get; set; }
    internal ResultTable.MarkedRows? Marks { get; set; }
    public bool Marked
    {
        get => Marks?.Flags[ScanIndex] ?? field;
        set
        {
            if (Marks is not { } marks) SetProperty(ref field, value);
            else if (SetProperty(ref marks.Flags[ScanIndex], value)) marks.Update(this, value);
        }
    }

    internal void NotifyMarkChanged() => OnPropertyChanged(nameof(Marked));

    private RecycleResult? _recycleFailure;
    internal RecycleResult? RecycleFailure
    {
        get => _recycleFailure;
        set
        {
            if (_recycleFailure == value) return;
            _recycleFailure = value;
            _details.Clear();
            NotifyFailureChanged();
        }
    }

    private void NotifyFailureChanged()
    {
        OnPropertyChanged(nameof(Diagnostic));
        OnPropertyChanged(nameof(Details));
    }

    public string? Diagnostic => FormatDiagnostic(RecycleFailure, Strings);

    internal string? FormatDiagnostic(RecycleResult? failure, LocalizationService strings)
    {
        var error = failure != null
            ? FileDiagnosticText.Format(failure.NotFound, failure.Reason, strings)
            : FileDiagnosticText.Format(File.NotFound, File.Diagnostic, strings);
        var catalog = CatalogPresentation.IncompleteDiagnostic(File.Catalogs, strings);
        if (catalog is null) return error;

        return error is null ? catalog : $"{error} — {catalog}";
    }

    private ResultGroup? _group;
    public ResultGroup? Group
    {
        get => _group;
        internal set
        {
            if (_group == value) return;
            _group = value;
            _details.Clear();
            NotifyGroupChanged();
        }
    }

    private void NotifyGroupChanged()
    {
        OnPropertyChanged(nameof(Group));
        OnPropertyChanged(nameof(CurrentGroup));
        OnPropertyChanged(nameof(Streams));
        OnPropertyChanged(nameof(Details));
    }

    // Bindings can read any survivor during the grid reset. Install its new
    // values first, then notify existing bindings in dispatcher batches.
    internal void PublishRemoval(SearchEntry next)
    {
        _group = next.Group;
        _recycleFailure = next.Failure;
        _details.Clear();
    }

    internal void NotifyRemoval(SearchEntry previous)
    {
        if (previous.Group != Group) NotifyGroupChanged();
        if (previous.Failure != RecycleFailure) NotifyFailureChanged();
    }

    public int CurrentGroup => Group?.Number ?? 0;
    public string Streams => Strings["Streams_" + (CurrentGroup == 0 ? StreamComparison.Unmatched : File.Streams)];
    public StatusTone SignatureTone => SignatureGroup.ToneFor(File.Embedded.Status);
    public string Signature => FormatSignature(Strings);
    internal string FormatSignature(LocalizationService strings) =>
        SignatureGroup.From(File.Embedded.Status, File.Embedded.RevocationMode)?.Format(strings) ?? strings["Signature_CheckFailed"];
    public string Sha256 => DisplayHashes.Formatted.GetValueOrDefault(ChecksumAlgorithm.SHA256, "");
    public string ModifiedText => Strings.FormatModificationTime(File.ModifiedUtc);
    public CatalogPresentation CatalogResult { get; } = CatalogPresentation.From(file.Catalogs);
    public IEnumerable<SignatureBadgeItem> CatalogBadges => CatalogResult.Badges(Strings);
    public string Catalog => CatalogResult.Summary(Strings);

    // Bindings can read the new source as soon as the view resets, before
    // the first batch of property notifications reaches this row.
    private SearchRoot? _detailsSource;
    public string Details
    {
        get
        {
            var hashes = DisplayHashes;
            if (_detailsSource != PrioritySource)
            {
                _details.Clear();
                _detailsSource = PrioritySource;
            }
            return _details[Strings.Culture] ??= BuildDetails(hashes);
        }
    }

    public Task LoadDetailsAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (File.NeedsHardLinkCheck && (_hardLinkCheck == null || _hardLinkCheck.IsCompleted))
            _hardLinkCheck = CheckHardLinkAsync();
        return _hardLinkCheck?.WaitAsync(token) ?? Task.CompletedTask;
    }

    private async Task CheckHardLinkAsync()
    {
        // The worker belongs to this row even when the user selects another row before it finishes.
        if (!await Task.Run(File.CheckHardLinkForDetails).ConfigureAwait(true)) return;
        _details.Clear();
        OnPropertyChanged(nameof(Details));
    }

    private string BuildDetails(FileHashDisplay hashes)
    {
        var sourceLabel = PrioritySource.Path == File.Root.Path ? Strings["Folder"] : Strings["Priority"];
        var lines = new List<string> { File.Path, $"{sourceLabel} · {PrioritySource.Path} ({PrioritySource.Priority})" };
        if (File.ModifiedUtc.HasValue) lines.Add($"{Strings["Modified"]} · {ModifiedText}");
        lines.Add($"{Streams} · {Strings["Variant"]} {File.Variant}");
        lines.Add($"{Strings["SignatureFilterLabel"]} · {Signature}");

        if (File.IsHardLink) lines.Add(Strings["HardLink"]);
        if (FileDiagnosticText.Format(File.NotFound, File.Diagnostic, Strings, File.Path) is { } scanError) lines.Add(scanError);
        if (RecycleFailure is { } failure && FileDiagnosticText.Format(failure.NotFound, failure.Reason, Strings, File.Path) is { } recycleError)
            lines.Add(recycleError);
        if (File.Embedded.Diagnostic != null) lines.Add(File.Embedded.Diagnostic);
        lines.AddRange(File.Embedded.Signatures.Select(FormatSigner));

        lines.Add($"{Strings["Column_Catalog"]} · {Catalog}");
        if (File.Catalogs is { } lookup) lines.AddRange(CatalogPresentation.Details(lookup, Strings));

        lines.AddRange(hashes.Formatted.Select(pair => $"{pair.Key}  {pair.Value}"));
        return string.Join(Environment.NewLine, lines);
    }

    private string FormatSigner(EmbeddedSignature signer)
    {
        var status = SignatureGroup.From(signer.Status, File.Embedded.RevocationMode)?.Format(Strings);
        var thumbprint = DigestFormatter.Format(signer.Certificate?.ThumbprintSha256, _hashes.Format);
        return $"{signer.Index} · {status} · {signer.Certificate?.Publisher} · {thumbprint}";
    }

    private bool HasHashText => File.Hashes.Count != 0 || File.Embedded.Signatures.Count != 0;

    // A row outside the viewport picks up the table format on its next read.
    // Previously captured searches keep their own immutable display value.
    private FileHashDisplay DisplayHashes
    {
        get
        {
            if (State is { } state && state.Format != _hashes.Format)
            {
                _hashes = new(File.Hashes, state.Format);
                if (_detailsSource != null && HasHashText) _details.Clear();
            }
            return _hashes;
        }
    }

    // A running filter can outlive a recycle result or a change of hash format.
    internal readonly record struct SearchEntry(ResultRow Row, ResultGroup Group, RecycleResult? Failure, FileHashDisplay Hashes,
        bool MixedPriorities, bool MarkedGroup);
    internal SearchEntry ForSearch() => new(this, Group!, RecycleFailure, DisplayHashes,
        State!.MixedGroups.Contains(CurrentGroup), CurrentGroup > 0 && Group!.MarkedCount > 0);

    internal void RefreshAppearance(bool language)
    {
        // LocalizedTextCache already keys details by culture.
        if (language)
        {
            OnPropertyChanged(string.Empty);
        }
        else if (HasHashText)
        {
            OnPropertyChanged(nameof(Sha256));
            OnPropertyChanged(nameof(Details));
        }
    }
}
