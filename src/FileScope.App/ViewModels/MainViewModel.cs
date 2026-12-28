using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Threading;
using FileScope.App.Services;
using FileScope.Core.Abstractions;
using FileScope.Core.Models;
using FileScope.Core.Files;
using FileScope.Core.Signatures;
using FileScope.Core.Export;
using FileScope.App.Presentation;

namespace FileScope.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly IFileAnalysisService _analysis;
    private readonly IFilePickerService _picker;
    private readonly IFolderScanner _folderScanner;
    private readonly IResultExporter _exporter;
    private readonly IConfirmationService _confirmation;
    private readonly IFileMoveService _fileMover;
    private readonly IFileMoveReportService _moveReports;
    private readonly string _journalDirectory;
    private FileRowViewModel[] _selectedRows = [];
    private HashSet<FileRowViewModel>? _listedRows;
    private readonly FileShellCommands<FileRowViewModel> _fileActions;
    private readonly LocalizationService _strings;
    private HashSet<string> _paths = new(StringComparer.Ordinal);
    private readonly HashSet<string> _catalogPaths = new(StringComparer.Ordinal);
    private readonly HashSet<FileRowViewModel> _multipleSignatures = [];
    private readonly HashSet<FileRowViewModel> _diagnosticRows = [];
    private bool _disposed;
    private int _processed, _batchTotal, _skipped;
    private string _searchText = "";
    private string _query = "";
    private FileNameFilter? _intakeFilter = new("");
    private string? _intakeFilterErrorKey;
    private int _intakeExcluded;
    private AnalysisProgressBuffer? _analysisDisplay;
    private DispatcherTimer? _displayTimer;
    private CurrentAnalysis? _displayedAnalysis;
    private AnalysisOptions? _runningOptions;
    private bool _applyingAnalysisPreferences;
    private readonly HashSet<FileRowViewModel> _realizedRows = [];
    private bool _refreshingRowPresentation;
    private bool _diagnosticDisplayDirty;
    private const int IntakeBatchSize = 128;
    private const int MaxAppendUpdates = 8;
    private const int RowBatchSize = 512;
    // One place to tune display cadence. The worker never waits for this timer.
    public static TimeSpan StatusUpdateInterval { get; } = TimeSpan.FromMilliseconds(100);
    private FilterOption<RowStatus?> _stateFilter;
    private FilterOption<SignatureFilter> _signatureFilter;

    internal WindowJob? ActiveJob { get; private set; }
    private readonly ResultRows _rows = [];
    public ObservableCollection<FileRowViewModel> Rows => _rows;
    public ListCollectionView RowsView { get; }
    public IReadOnlyList<ChecksumOption> ChecksumOptions { get; }
    public OptionsViewModel Options { get; }
    public IReadOnlyList<FilterOption<RowStatus?>> StateFilters { get; }
    public IReadOnlyList<FilterOption<SignatureFilter>> SignatureFilters { get; }

    public AsyncRelayCommand BrowseCommand => field ??= new(BrowseAsync, OnCommandError, _ => CanAddFiles);
    public AsyncRelayCommand AddFolderCommand => field ??= new(_ => AddFolderAsync(), OnCommandError, _ => CanAddFiles);
    public AsyncRelayCommand ExportCommand => field ??= new(_ => ExportAsync(), OnCommandError, _ => CanExport);
    public AsyncRelayCommand DropFilesCommand => field ??= new(DropFilesAsync, OnCommandError, CanDropFiles);
    public AsyncRelayCommand ReanalyseCommand => field ??= new(_ => RunBatchAsync(Rows), OnCommandError, _ => IsIdle && HasRows);
    public RelayCommand CancelCommand => field ??= new(Cancel, () => CanCancel);
    public AsyncRelayCommand ClearCommand => field ??= new(_ => ClearAsync(), OnCommandError, _ => CanClear);
    public RelayCommand ResetFiltersCommand => field ??= new(ResetFilters, () => IsIdle);

    public AsyncRelayCommand OpenFileCommand => _fileActions.Open;
    public AsyncRelayCommand OpenWithCommand => _fileActions.OpenWith;
    public RelayCommand CopyFolderPathCommand => _fileActions.CopyFolderPath;
    public RelayCommand CopyFilePathCommand => _fileActions.CopyFilePath;
    public AsyncRelayCommand ShowFilePropertiesCommand => _fileActions.Properties;
    public AsyncRelayCommand ShowInExplorerCommand => _fileActions.Explorer;
    public AsyncRelayCommand MoveSelectedCommand => field ??= new(_ => MoveSelectedAsync(), OnCommandError, _ => CanMoveSelected);

    public MainViewModel(IFileAnalysisService analysis, IFilePickerService picker, LocalizationService strings,
        OptionsViewModel options, IFolderScanner folderScanner, IResultExporter exporter, IConfirmationService confirmation,
        IFileShellService fileShell, IFileMoveService fileMover, IFileMoveReportService moveReports, string journalDirectory)
    {
        _analysis = analysis;
        _picker = picker;
        _folderScanner = folderScanner;
        _exporter = exporter;
        _confirmation = confirmation;
        _fileMover = fileMover;
        _moveReports = moveReports;
        _journalDirectory = journalDirectory;
        _strings = strings;
        Options = options;
        _rows.Presentation.Format = options.SelectedHashFormat.Value;
        // Restore before attaching change handlers: initialization must not save
        // defaults over the loaded choices or write a partially restored state.
        ChecksumOptions = Array.AsReadOnly(
        [
            new ChecksumOption(ChecksumAlgorithm.MD5, "MD5"),
            new ChecksumOption(ChecksumAlgorithm.SHA1, "SHA-1"),
            new ChecksumOption(ChecksumAlgorithm.SHA256, "SHA-256"),
            new ChecksumOption(ChecksumAlgorithm.SHA384, "SHA-384"),
            new ChecksumOption(ChecksumAlgorithm.SHA512, "SHA-512")
        ]);
        ApplyAnalysisPreferences(options.AnalysisPreferences);
        StateFilters = Array.AsReadOnly(
        [
            new FilterOption<RowStatus?>(null, "AllStates", strings),
            new FilterOption<RowStatus?>(RowStatus.Queued, "Row_Queued", strings),
            new FilterOption<RowStatus?>(RowStatus.Running, "Row_Running", strings),
            new FilterOption<RowStatus?>(RowStatus.Completed, "Row_Completed", strings),
            new FilterOption<RowStatus?>(RowStatus.Failed, "Row_Failed", strings),
            new FilterOption<RowStatus?>(RowStatus.Cancelled, "Row_Cancelled", strings)
        ]);
        SignatureFilters = SignatureFilter.Options(strings);
        _stateFilter = StateFilters[0];
        _signatureFilter = SignatureFilters[0];
        Rows.CollectionChanged += (_, _) =>
        {
            _listedRows = null;
            if (IsIdle && _query.Length > 0) RefreshView();
        };
        RowsView = (ListCollectionView)CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = MatchesFilters;

        _fileActions = new(fileShell, () => IsIdle ? SingleSelectedRow : null,
            () => IsIdle ? _selectedRows.Where(ContainsRow) : [], row => row.FullPath,
            row => !_disposed && ContainsRow(row), NotifyFileActionErrorChanged, OnCommandError);
        strings.CultureChanged += OnCultureChanged;
        options.AnalysisRestored += ApplyAnalysisPreferences;
        options.HashFormatChanged += OnHashFormatChanged;
        options.ExportSelectionChanged += OnExportSelectionChanged;
        foreach (var option in ChecksumOptions) option.PropertyChanged += OnChecksumOptionChanged;
    }

    public bool IsBusy
    {
        get;
        private set
        {
            if (!SetProperty(ref field, value)) return;
            if (value && IsFiltering)
            {
                _refreshViewWhenIdle = true;
                CancelPendingFilter();
            }
            else if (!value && _refreshViewWhenIdle)
            {
                _refreshViewWhenIdle = false;
                RefreshView();
            }
            OnPropertyChanged(nameof(IsIdle));
            OnPropertyChanged(nameof(CanAddFiles));
            OnPropertyChanged(nameof(CanChooseOnlineRevocation));
            NotifyCommands();
        }
    }
    public bool IsIdle => !IsBusy && !_disposed;
    public bool CanAddFiles => IsIdle && _intakeFilter is not null;
    public bool ClearBeforeOpeningFolder
    {
        get;
        set { if (SetProperty(ref field, value)) SaveAnalysisPreferences(); }
    }

    private bool CanExport => IsIdle && HasRows && Options.HasExportColumns;
    private bool CanCancel => IsBusy && ActiveJob?.IsCancellationRequested == false;
    private bool CanClear => IsIdle && (HasRows || _catalogPaths.Count > 0);
    private bool CanDropFiles(object? parameter) => CanAddFiles && parameter is string[] { Length: > 0 };
    public bool HasRows => Rows.Count > 0;
    public bool ShowEmptyState => Rows.Count == 0;
    public bool ShowNoMatches => HasRows && RowsView.Count == 0;
    public bool InspectCertificates
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            OnPropertyChanged(nameof(CanChooseOnlineRevocation));
            OnPropertyChanged(nameof(ShowSignatureSelectorColumn));
            SaveAnalysisPreferences();
        }
    }

    public bool InspectCatalogs
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            OnPropertyChanged(nameof(CanChooseOnlineRevocation));
            SaveAnalysisPreferences();
        }
    }

    public bool ShowSignatureSelectorColumn => InspectCertificates && _multipleSignatures.Count > 0;
    public int DiagnosticRowCount => _diagnosticRows.Count;
    public bool ShowDiagnosticColumn => DiagnosticRowCount > 0;
    public bool OnlineRevocation
    {
        get;
        set { if (SetProperty(ref field, value)) SaveAnalysisPreferences(); }
    }
    public bool CanChooseOnlineRevocation => (InspectCertificates || InspectCatalogs) && IsIdle;
    public bool InspectFileProperties
    {
        get;
        set { if (SetProperty(ref field, value)) SaveAnalysisPreferences(); }
    }
    public bool InspectPeHeader
    {
        get;
        set { if (SetProperty(ref field, value)) SaveAnalysisPreferences(); }
    }
    public bool ShowMD5Column => IsChecksumSelected(ChecksumAlgorithm.MD5);
    public bool ShowSHA1Column => IsChecksumSelected(ChecksumAlgorithm.SHA1);
    public bool ShowSHA256Column => IsChecksumSelected(ChecksumAlgorithm.SHA256);
    public bool ShowSHA384Column => IsChecksumSelected(ChecksumAlgorithm.SHA384);
    public bool ShowSHA512Column => IsChecksumSelected(ChecksumAlgorithm.SHA512);
    public bool IsCheckingSignature
    {
        get;
        private set { if (SetProperty(ref field, value)) OnPropertyChanged(nameof(ShowWaitIndicator)); }
    }
    public bool IsFileOperation
    {
        get;
        private set { if (SetProperty(ref field, value)) OnPropertyChanged(nameof(ShowWaitIndicator)); }
    }
    public bool ShowWaitIndicator => IsCheckingSignature || IsFileOperation;
    public double Progress { get; private set => SetProperty(ref field, value); }
    public string CurrentFile { get; private set => SetProperty(ref field, value); } = "";
    public string LastError { get; private set => SetProperty(ref field, value); } = "";
    public bool HasError => LastError.Length != 0;
    public bool HasFileActionError => _fileActions.HasError;
    public string FileActionError => _fileActions.GetErrorText(_strings);

    private void NotifyFileActionErrorChanged()
    {
        OnPropertyChanged(nameof(FileActionError));
        OnPropertyChanged(nameof(HasFileActionError));
    }
    public AnalysisRunSummary? LastRunSummary
    {
        get;
        private set
        {
            if (SetProperty(ref field, value)) OnPropertyChanged(nameof(StatusText));
        }
    }
    private string _statusKey = "Ready";
    public string StatusText
    {
        get
        {
            var status = _strings.Format(_statusKey, _processed, _batchTotal, _skipped);
            if (_statusKey is "Processing" or "Cancelling" && _displayedAnalysis is { } current && _runningOptions is { } options)
                status += " · " + AnalysisStageText.Format(current.Progress.Stage, options.RevocationMode, _strings);
            if (LastRunSummary is { } summary && _statusKey is "CompletedSummary" or "CancelledSummary")
                status += " · " + summary.Format(_strings);
            if (_intakeExcluded > 0 && _statusKey is "CompletedSummary" or "CancelledSummary" or "IntakeNoMatches"
                or "DuplicatesSkipped" or "IntakeCancelled")
            {
                status += " · " + _strings.Format("IntakeExcludedSummary", _intakeExcluded);
            }
            return ShowDiagnosticColumn ? $"{status} · {_strings.Format("DiagnosticSummary", DiagnosticRowCount)}" : status;
        }
    }
    public string Statistics => _strings.Format("Statistics", RowsView.Count, Rows.Count);
    public XmlLanguage UiLanguage => XmlLanguage.GetLanguage(_strings.Culture.IetfLanguageTag);
    public FileRowViewModel? SelectedRow { get; set => SetProperty(ref field, value); }
    public FileRowViewModel? SingleSelectedRow => _selectedRows.Length == 1 && ContainsRow(_selectedRows[0]) ? _selectedRows[0] : null;
    public bool CanMoveSelected => GetMoveStatus() is not null;
    public string MoveSelectedMenu => GetMoveStatus() is { } status
        ? _strings.Format("MoveSelectedMenu", SignatureMoveSelection.FolderName(status, _strings)) : "";

    // Ctrl+A can select every row. Build the membership index once per table change.
    private bool ContainsRow(FileRowViewModel row) => (_listedRows ??= Rows.ToHashSet()).Contains(row);

    private SignatureStatus? GetMoveStatus() =>
        IsIdle && !IsFiltering && _selectedRows.All(ContainsRow) ? SignatureMoveSelection.GetStatus(_selectedRows) : null;

    public void SetSelectedRows(IEnumerable<FileRowViewModel> rows)
    {
        _selectedRows = rows.Where(ContainsRow).Distinct().ToArray();
        NotifyMoveSelectionChanged();
    }

    private void NotifyMoveSelectionChanged()
    {
        OnPropertyChanged(nameof(SingleSelectedRow));
        OnPropertyChanged(nameof(CanMoveSelected));
        OnPropertyChanged(nameof(MoveSelectedMenu));
        _fileActions.NotifyCanExecuteChanged();
        MoveSelectedCommand.NotifyCanExecuteChanged();
    }

    public string IntakePattern
    {
        get;
        set
        {
            if (!IsIdle || !SetProperty(ref field, value)) return;

            try
            {
                _intakeFilter = new FileNameFilter(value);
                _intakeFilterErrorKey = null;
                IntakeFilterErrorDetails = "";
            }
            catch (ArgumentException ex)
            {
                SetIntakeFilterError("IntakeRegexInvalid", ex.Message);
                return;
            }

            NotifyIntakeFilterChanged();
        }
    } = "";

    public bool HasIntakeFilterError => _intakeFilterErrorKey is not null;
    public string IntakeFilterError => _intakeFilterErrorKey is { } key ? _strings[key] : "";
    public string IntakeFilterErrorDetails { get; private set; } = "";

    private void SetIntakeFilterError(string key, string details)
    {
        _intakeFilter = null;
        _intakeFilterErrorKey = key;
        IntakeFilterErrorDetails = details;

        NotifyIntakeFilterChanged();
    }

    private void NotifyIntakeFilterChanged()
    {
        OnPropertyChanged(nameof(HasIntakeFilterError));
        OnPropertyChanged(nameof(IntakeFilterError));
        OnPropertyChanged(nameof(IntakeFilterErrorDetails));
        OnPropertyChanged(nameof(CanAddFiles));

        NotifyCommands();
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!IsIdle || value == _searchText) return;

            var query = value.Trim();
            var refresh = query != _query;
            _query = query;
            _searchText = value;
            OnPropertyChanged();
            if (refresh) RefreshView(debounce: true);
        }
    }
    public FilterOption<RowStatus?> StateFilter
    {
        get => _stateFilter;
        set { if (IsIdle && value is not null && SetProperty(ref _stateFilter, value) && !IsFiltering) PublishView(); }
    }
    public FilterOption<SignatureFilter> SignatureFilterOption
    {
        get => _signatureFilter;
        set { if (IsIdle && value is not null && SetProperty(ref _signatureFilter, value) && !IsFiltering) PublishView(); }
    }

    // DataGrid recycles containers. Only realized cells and the separate
    // details panel have live bindings when a presentation change arrives.
    internal void SetRowRealized(FileRowViewModel row, bool realized)
    {
        if (realized) _realizedRows.Add(row);
        else _realizedRows.Remove(row);
    }

    private void NotifyBoundRows(Action<FileRowViewModel> notify)
    {
        var selected = SingleSelectedRow;
        // A notification can itself cause a layout change.
        var bound = _realizedRows.ToArray();
        foreach (var row in bound) notify(row);
        if (selected != null && !bound.Contains(selected)) notify(selected);
    }

    private void OnHashFormatChanged(object? sender, EventArgs args)
    {
        _rows.Presentation.Format = Options.SelectedHashFormat.Value;
        RefreshRowPresentation(language: false);
    }

    private void RefreshRowPresentation(bool language)
    {
        _refreshingRowPresentation = true;
        try { NotifyBoundRows(row => row.RefreshPresentation(language)); }
        finally { _refreshingRowPresentation = false; }

        // State and signature filters use stable codes. Re-evaluate text and
        // sort keys that can depend on the displayed language or encoding.
        if (_query.Length != 0 || RowsView.SortDescriptions.Count != 0 || RowsView.CustomSort != null
            || RowsView.GroupDescriptions.Count != 0)
        {
            RefreshView(deferSort: true);
        }
        else
        {
            OnPropertyChanged(nameof(Statistics));
            NotifyMoveSelectionChanged();
        }
    }

    private bool IsChecksumSelected(ChecksumAlgorithm algorithm) =>
        ChecksumOptions.Single(option => option.Algorithm == algorithm).IsSelected;

    private void OnChecksumOptionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (sender is not ChecksumOption option || args.PropertyName != nameof(ChecksumOption.IsSelected)) return;
        var property = option.Algorithm switch
        {
            ChecksumAlgorithm.MD5 => nameof(ShowMD5Column),
            ChecksumAlgorithm.SHA1 => nameof(ShowSHA1Column),
            ChecksumAlgorithm.SHA256 => nameof(ShowSHA256Column),
            ChecksumAlgorithm.SHA384 => nameof(ShowSHA384Column),
            ChecksumAlgorithm.SHA512 => nameof(ShowSHA512Column),
            _ => throw new ArgumentOutOfRangeException(nameof(sender), option.Algorithm, "The value of member 'Algorithm' exceeded the expected range.")
        };
        OnPropertyChanged(property);
        SaveAnalysisPreferences();
    }

    private void ApplyAnalysisPreferences(AnalysisPreferences selection)
    {
        _applyingAnalysisPreferences = true;
        try
        {
            ClearBeforeOpeningFolder = selection.ClearBeforeOpeningFolder;
            foreach (var option in ChecksumOptions)
            {
                option.IsSelected = option.Algorithm switch
                {
                    ChecksumAlgorithm.MD5 => selection.MD5,
                    ChecksumAlgorithm.SHA1 => selection.SHA1,
                    ChecksumAlgorithm.SHA256 => selection.SHA256,
                    ChecksumAlgorithm.SHA384 => selection.SHA384,
                    ChecksumAlgorithm.SHA512 => selection.SHA512,
                    _ => throw new InvalidOperationException($"Unknown checksum algorithm: {option.Algorithm}.")
                };
            }

            InspectCertificates = selection.InspectCertificates;
            InspectCatalogs = selection.InspectCatalogs;
            OnlineRevocation = selection.OnlineRevocation;
            InspectFileProperties = selection.InspectFileProperties;
            InspectPeHeader = selection.InspectPeHeader;
        }
        finally { _applyingAnalysisPreferences = false; }
    }

    private void SaveAnalysisPreferences()
    {
        if (_applyingAnalysisPreferences) return;
        Options.SaveAnalysisPreferences(new AnalysisPreferences
        {
            ClearBeforeOpeningFolder = ClearBeforeOpeningFolder,
            MD5 = IsChecksumSelected(ChecksumAlgorithm.MD5),
            SHA1 = IsChecksumSelected(ChecksumAlgorithm.SHA1),
            SHA256 = IsChecksumSelected(ChecksumAlgorithm.SHA256),
            SHA384 = IsChecksumSelected(ChecksumAlgorithm.SHA384),
            SHA512 = IsChecksumSelected(ChecksumAlgorithm.SHA512),
            InspectCertificates = InspectCertificates,
            InspectCatalogs = InspectCatalogs,
            OnlineRevocation = OnlineRevocation,
            InspectFileProperties = InspectFileProperties,
            InspectPeHeader = InspectPeHeader
        });
    }

    private Task BrowseAsync(object? parameter)
    {
        var paths = parameter as string[] ?? _picker.PickFiles(_strings["OpenTitle"], _strings["AllFiles"]);
        return paths.Length == 0 ? Task.CompletedTask : AddFilesAsync(paths);
    }

    private Task DropFilesAsync(object? parameter) => DiscoverAsync((string[])parameter!, classifySelection: true);

    private Task AddFolderAsync()
    {
        if (!CanAddFiles) return Task.CompletedTask;
        var folder = _picker.PickFolder(_strings["AddFolderTitle"]);
        return folder == null ? Task.CompletedTask : DiscoverAsync([folder], classifySelection: false, replace: ClearBeforeOpeningFolder);
    }

    private async Task DiscoverAsync(string[] paths, bool classifySelection, bool replace = false)
    {
        if (!CanAddFiles) return;
        var filter = _intakeFilter;
        var previousStatus = _statusKey;
        var previousError = LastError;
        var previousProgress = Progress;
        var token = BeginFileOperation(classifySelection ? "PreparingFiles" : "ScanningFolder").Token;
        FolderScanResult result;
        var searchedFolders = false;
        try
        {
            var (folders, files) = classifySelection
                ? await Task.Run(() => ClassifySelection(paths, token), token)
                : (paths, Array.Empty<string>());
            token.ThrowIfCancellationRequested();

            if (folders.Length == 0)
            {
                result = new(files, [], 0);
            }
            else
            {
                if (classifySelection && !ConfirmFolders(folders))
                {
                    SetStatus(previousStatus);
                    LastError = previousError;
                    OnPropertyChanged(nameof(HasError));
                    Progress = previousProgress;
                    return;
                }
                token.ThrowIfCancellationRequested();
                searchedFolders = true;
                CurrentFile = folders[0];
                SetStatus("ScanningFolder");
                result = await Task.Run(() => ScanFolders(folders, files, token), token);
                token.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            SetStatus(searchedFolders ? "FolderScanCancelled" : "IntakeCancelled");
            return;
        }
        finally { EndFileOperation(); }
        if (_disposed) return;
        var warning = result.Issues.Count == 0 && result.SkippedDirectoryLinks == 0 ? ""
            : _strings.Format("FolderScanWarning", result.Issues.Count, result.SkippedDirectoryLinks);
        if (result.Issues.Count > 0)
        {
            var issue = result.Issues[0];
            warning += $"\n{issue.Path}: {FileDiagnosticText.Format(issue.NotFound, issue.Message, _strings, issue.Path)}";
        }
        await AddFilesAsync(result.Files, warning, filter, replace && (result.Files.Count > 0 || result.Issues.Count == 0));
        if (searchedFolders && result.Files.Count == 0 && result.Issues.Count == 0) SetStatus("FolderEmpty");
    }

    private (string[] Folders, string[] Files) ClassifySelection(string[] paths, CancellationToken token)
    {
        var files = new List<string>();
        var folders = new HashSet<string>(FileSystemPathComparer.ForScan());
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            if (_folderScanner.IsDirectory(path)) folders.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
            else files.Add(path); // Missing files receive the usual row-level diagnostic.
        }
        return (folders.ToArray(), files.ToArray());
    }

    private bool ConfirmFolders(string[] folders)
    {
        const int previewCount = 5;
        var preview = string.Join(Environment.NewLine, folders.Take(previewCount));
        if (folders.Length > previewCount)
            preview += Environment.NewLine + _strings.Format("DropFoldersMore", folders.Length - previewCount);
        return _confirmation.Confirm(_strings.Format("DropFoldersMessage", folders.Length, preview), _strings["DropFoldersTitle"]);
    }

    private FolderScanResult ScanFolders(string[] folders, string[] directFiles,
        CancellationToken token)
    {
        var files = new List<string>();
        var completedDirectories = FolderScanner.TrackOverlappingRoots(folders);
        // A direct selection can also be returned by a folder, and an incomplete subtree may be retried.
        var seen = directFiles.Length != 0 || completedDirectories != null
            ? new HashSet<string>(FileSystemPathComparer.ForScan()) : null;
        foreach (var path in directFiles)
        {
            if (!string.IsNullOrWhiteSpace(path) && seen!.Add(NormalizeFilePath(path))) files.Add(path);
        }
        var issues = new List<FolderScanIssue>();
        var skippedLinks = 0;
        foreach (var folder in folders)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var result = _folderScanner.Scan(folder, completedDirectories, token);
                if (seen == null) files.AddRange(result.Files);
                else files.AddRange(result.Files.Where(seen.Add));
                issues.AddRange(result.Issues);
                skippedLinks += result.SkippedDirectoryLinks;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // A dropped folder may disappear or become inaccessible after confirmation.
                // Retain other roots and directly dropped files, while reporting the omission.
                issues.Add(new FolderScanIssue(folder, ex.Message) { NotFound = MissingPath.From(ex, folder) });
            }
        }
        token.ThrowIfCancellationRequested();
        return new FolderScanResult(files.AsReadOnly(), issues.AsReadOnly(), skippedLinks);
    }

    private async Task ExportAsync()
    {
        if (!IsIdle || !HasRows || !Options.HasExportColumns) return;
        var path = _picker.PickExportDestination(_strings["ExportTitle"], _strings["CsvFiles"], _strings["JsonFiles"]);
        if (path is null) return;
        // A manually typed filename must never replace an analyzed source file.
        if (_paths.Contains(Path.GetFullPath(path)))
        {
            LastError = _strings["ExportSourceConflict"];
            OnPropertyChanged(nameof(HasError));
            return;
        }
        if (!ResultExportFormats.TryFromPath(path, out var format))
        {
            LastError = _strings["ExportUnsupportedExtension"];
            OnPropertyChanged(nameof(HasError));
            return;
        }
        var token = BeginFileOperation("ExportingResults").Token;
        CurrentFile = path;
        try
        {
            var approvedVersion = Task.Run(() => ExportDestinationVersion.CaptureAsync(path, token), token);
            // Capture appearance and selected columns together before yielding control.
            var prepareTable = ResultExportProjection.Prepare(Rows, Options.Columns);
            var delimiter = Options.SelectedCsvDelimiter.Value;
            var sourcePaths = _paths.ToArray();
            _processed = await Task.Run(async () =>
            {
                var version = await approvedVersion.ConfigureAwait(false);
                var table = prepareTable(token);
                var options = new ResultExportOptions(format, delimiter)
                {
                    AllowOverwrite = version != null,
                    ApprovedVersion = version,
                    SourcePaths = sourcePaths
                };
                await _exporter.ExportAsync(path, table, options, token).ConfigureAwait(false);
                return table.Rows.Count;
            }, token);
            SetStatus("ResultsExported");
        }
        catch (IOException ex) when (ex is ExportSourceConflictException or ExportDestinationChangedException)
        {
            LastError = _strings[ex is ExportSourceConflictException ? "ExportSourceConflict" : "ExportDestinationChanged"];
            OnPropertyChanged(nameof(HasError));
            SetStatus("ExportCancelled");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { SetStatus("ExportCancelled"); }
        finally { EndFileOperation(); }
    }

    private async Task MoveSelectedAsync()
    {
        if (GetMoveStatus() is not { } status) return;

        // Capture selection, language and paths once; no view models leave the UI thread.
        var selected = _selectedRows.ToDictionary(row => row.FullPath, StringComparer.Ordinal);
        var paths = selected.Keys.ToArray();
        var folder = SignatureMoveSelection.FolderName(status, _strings);
        var verification = new FileMoveVerification(selected.ToDictionary(pair => pair.Key, pair => pair.Value.Result!.FileVersion,
            StringComparer.Ordinal), SignatureMoveSelection.FolderNames(status, _strings));
        var listedPaths = _paths.ToArray();
        var move = BeginFileOperation("MovingFiles");
        using var journal = new FileOperationJournal(_journalDirectory);
        IReadOnlyList<FileMoveResult> results;
        try
        {
            // The service records cancellation per file, preserving completed moves.
            results = await Task.Run(() => _fileMover.MoveToSubfolder(paths, folder, listedPaths.ToHashSet(FileSystemPathComparer.ForScan()), verification, journal, move.Token));
            foreach (var result in results)
            {
                var row = selected[result.SourcePath];
                if (result.Outcome == FileMoveOutcome.SourceChanged)
                {
                    row.Complete(FileAnalysisResult.Failure(row.FullPath, AnalysisError.SourceChanged, null));
                }
                if (result.Outcome != FileMoveOutcome.Moved || result.DestinationPath is null) continue;
                _paths.Remove(row.FullPath);
                if (_catalogPaths.Remove(row.FullPath)) _catalogPaths.Add(result.DestinationPath);
                row.Relocate(result.DestinationPath, result.DestinationVersion);
                _paths.Add(row.FullPath);
            }
            SetStatus("MovesFinished");
        }
        finally { EndFileOperation(); }
        // An unseen report stays in the journal for the next launch.
        if (_disposed || move.CloseRequested) return;
        RefreshView();
        await _moveReports.ShowAsync(results, journal);
    }

    private WindowJob BeginFileOperation(string status)
    {
        ActiveJob = new WindowJob();
        LastError = "";
        OnPropertyChanged(nameof(HasError));
        Progress = 0;
        IsFileOperation = true;
        IsBusy = true;
        SetStatus(status);
        return ActiveJob;
    }

    private void EndFileOperation()
    {
        ActiveJob?.Dispose();
        ActiveJob = null;
        IsFileOperation = false;
        IsBusy = false;
        CurrentFile = "";
        NotifyCommands();
    }

    private void OnExportSelectionChanged(object? sender, EventArgs args) => ExportCommand.NotifyCanExecuteChanged();

    private async Task AddFilesAsync(IEnumerable<string> paths, string warning = "", FileNameFilter? filter = null, bool replace = false)
    {
        if (!IsIdle) return;

        filter ??= _intakeFilter;
        if (filter is null) return;

        var token = BeginFileOperation("PreparingFiles").Token;
        LastError = warning;
        OnPropertyChanged(nameof(HasError));
        var added = new List<FileRowViewModel>();
        var catalogs = new List<string>();
        var nextPaths = replace ? new HashSet<string>(StringComparer.Ordinal) : _paths;
        var existing = replace ? [] : _paths.ToArray();
        _skipped = 0;
        _intakeExcluded = 0;
        var cancelled = false;
        var published = 0;
        try
        {
            // Case-only aliases may require a directory or file handle. Finish all such lookups before publishing rows.
            var prepared = await Task.Run(() =>
            {
                var (matches, excluded) = filter.Apply(CollectCatalogs(paths, catalogs), token);
                var seen = new HashSet<string>(existing, FileSystemPathComparer.ForScan());
                var accepted = new List<string>(matches.Count);
                foreach (var path in matches)
                {
                    token.ThrowIfCancellationRequested();
                    var normalized = NormalizeFilePath(path);
                    if (seen.Add(normalized)) accepted.Add(normalized);
                }
                return (accepted, excluded, skipped: matches.Count - accepted.Count);
            }, token);
            // Input cadence is independent of grid updates. A reset makes WPF
            // reapply filters and sorting to existing rows too, so bound the
            // number of resets even for very large additions.
            var count = prepared.accepted.Count;
            var publishSize = count <= IntakeBatchSize ? 1 :
                Math.Max(IntakeBatchSize, 1 + (count - 1) / MaxAppendUpdates);
            foreach (var normalized in prepared.accepted)
            {
                token.ThrowIfCancellationRequested();
                var row = new FileRowViewModel(normalized, _strings, _rows.Presentation.Format)
                {
                    Presentation = _rows.Presentation
                };
                nextPaths.Add(row.FullPath);
                SubscribeRow(row);
                added.Add(row);

                var publish = !replace && (added.Count - published == publishSize || added.Count == count);
                if (publish)
                {
                    _rows.AppendFrom(added, published);
                    published = added.Count;
                }
                if (added.Count < count && (added.Count % IntakeBatchSize == 0 || (publish && publishSize > 1)))
                {
                    if (replace || publish) NotifyRowsChanged();
                    await Dispatcher.Yield(DispatcherPriority.Background);
                }
            }
            token.ThrowIfCancellationRequested();
            // Keep the old results until folder discovery and cancellable intake have both succeeded.
            if (replace)
            {
                await ReplaceRowsAsync(added, nextPaths, token);
                LastError = warning;
                OnPropertyChanged(nameof(HasError));
            }
            _intakeExcluded = prepared.excluded;
            _skipped = prepared.skipped;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            cancelled = true;
            if (!replace)
            {
                for (var i = 0; i < added.Count; i++)
                {
                    if (i > 0 && i % RowBatchSize == 0) await Dispatcher.Yield(DispatcherPriority.Background);
                    if (_disposed || ActiveJob?.CloseRequested == true) break;
                    if (i < published)
                    {
                        added[i].Cancel();
                    }
                    else
                    {
                        // A retry must be able to add every unpublished path.
                        UnsubscribeRow(added[i]);
                        _paths.Remove(added[i].FullPath);
                    }
                }
            }
            SetStatus("IntakeCancelled");
        }
        catch (RegexMatchTimeoutException ex)
        {
            SetIntakeFilterError("IntakeRegexTimeout", ex.Message);
            SetStatus("IntakeFilterStopped");
            return;
        }
        finally { EndFileOperation(); RefreshAfterStateChange(); }
        if (cancelled || _disposed) return;
        _catalogPaths.UnionWith(catalogs);
        ClearCommand.NotifyCanExecuteChanged();

        if (added.Count == 0)
        {
            SetStatus(_skipped > 0 ? "DuplicatesSkipped" : _intakeExcluded > 0 ? "IntakeNoMatches" : "Ready");
            return;
        }

        await RunBatchAsync(added, warning, _intakeExcluded);
    }

    private void SubscribeRow(FileRowViewModel row)
    {
        row.PropertyChanged += OnRowPropertyChanged;
        row.SignaturesChanged += OnSignaturesChanged;
        row.SignatureSelectionChanged += OnSignatureSelectionChanged;
    }

    private static string NormalizeFilePath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        { return path; } // The core service reports the invalid path as a row.
    }

    // A filename filter limits result rows. A .cat outside that filter can still identify an admitted file.
    private static IEnumerable<string> CollectCatalogs(IEnumerable<string> paths, List<string> catalogs)
    {
        foreach (var path in paths)
        {
            if (path is null) continue;
            if (CatalogSearch.IsCatalogPath(path))
            {
                try { catalogs.Add(Path.GetFullPath(path)); }
                catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
                { /* Invalid inputs still reach normal row-level diagnostics. */ }
            }
            yield return path;
        }
    }

    private async Task RunBatchAsync(IReadOnlyList<FileRowViewModel> batch, string warning = "", int intakeExcluded = 0)
    {
        if (!IsIdle || batch.Count == 0) return;
        _intakeExcluded = intakeExcluded;
        // Time this analysis batch only; folder discovery, file intake and exports are separate operations.
        var timer = Stopwatch.StartNew();
        LastRunSummary = null;
        var options = new AnalysisOptions(ChecksumOptions.Where(x => x.IsSelected).Select(x => x.Algorithm),
            InspectCertificates, OnlineRevocation ? RevocationMode.Online : RevocationMode.OfflineCache,
            InspectFileProperties, InspectPeHeader, InspectCatalogs ? new CatalogSearch(_catalogPaths) : null);
        ActiveJob = new WindowJob();
        var token = ActiveJob.Token;
        _processed = 0;
        _batchTotal = batch.Count;
        LastError = warning;
        OnPropertyChanged(nameof(HasError));
        IsBusy = true;
        Progress = 0;
        _runningOptions = options;
        var paths = new string[batch.Count];
        var buffer = new AnalysisProgressBuffer();
        var totals = new AnalysisRunSummary.Totals();
        var pendingDisplay = Task.CompletedTask;
        var cancelled = false;
        var prepared = 0;
        _analysisDisplay = buffer;
        // Preserve filtered/sorted membership until the single final refresh.
        SetStatus("Processing");
        _displayTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = StatusUpdateInterval };
        _displayTimer.Tick += OnDisplayTick;
        try
        {
            try
            {
                // Capture paths and reset previous results in one pass. Newly
                // added rows are already queued and have no values to clear.
                for (; prepared < batch.Count; prepared++)
                {
                    if (prepared > 0 && prepared % RowBatchSize == 0)
                    {
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        token.ThrowIfCancellationRequested();
                    }
                    var row = batch[prepared];
                    paths[prepared] = row.FullPath;
                    if (row.State != RowStatus.Queued) row.Reset();
                }

                _displayTimer.Start();
                // No per-file dispatcher round trips. The worker owns the whole loop.
                await Task.Run(() => AnalyzeBatchAsync(paths, options, buffer, token), token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                cancelled = true;
            }

            // Serialize the last timer delivery with the final drain. Even
            // after cancellation every completed analysis belongs to this run.
            _displayTimer.Stop();
            await pendingDisplay;
            await PublishDisplayAsync();
            if (cancelled)
            {
                for (var index = _processed; index < batch.Count; index++)
                {
                    if (index > _processed && (index - _processed) % RowBatchSize == 0)
                    {
                        await Dispatcher.Yield(DispatcherPriority.Background);
                    }
                    if (_disposed || ActiveJob.CloseRequested) break;
                    var row = batch[index];
                    if (index >= prepared) row.Reset();
                    row.Cancel();
                }
            }
            SetStatus(cancelled ? "CancelledSummary" : "CompletedSummary");
        }
        finally
        {
            _displayTimer.Stop();
            _displayTimer.Tick -= OnDisplayTick;
            _displayTimer = null;
            buffer.Close();
            _analysisDisplay = null;
            _displayedAnalysis = null;
            _runningOptions = null;
            timer.Stop();
            LastRunSummary = totals.Snapshot(timer.Elapsed);
            ActiveJob.Dispose();
            ActiveJob = null;
            IsBusy = false;
            IsCheckingSignature = false;
            CurrentFile = "";
            FlushDiagnosticDisplay();
            RefreshAfterStateChange();
        }

        void OnDisplayTick(object? sender, EventArgs args)
        {
            // A previous delivery may be yielding to input. Never let a
            // later timer tick overtake its remaining results.
            if (pendingDisplay.IsCompletedSuccessfully) pendingDisplay = PublishDisplayAsync();
        }

        async Task PublishDisplayAsync()
        {
            if (_disposed || ActiveJob?.CloseRequested == true) return;
            var update = buffer.Drain();
            for (var index = 0; index < update.Completed.Count; index++)
            {
                if (index > 0 && index % RowBatchSize == 0)
                {
                    Progress = 100.0 * _processed / _batchTotal;
                    FlushDiagnosticDisplay();
                    OnPropertyChanged(nameof(StatusText));
                    await Dispatcher.Yield(DispatcherPriority.Background);
                    if (_disposed || ActiveJob?.CloseRequested == true) return;
                }
                var completed = update.Completed[index];
                batch[completed.Index].Complete(completed.Result);
                totals.Add(completed.Result);
                _processed++;
            }
            var current = update.Current;
            var changed = _displayedAnalysis != current || update.Completed.Count > 0;
            if (current is not null && changed)
            {
                var row = batch[current.Index];
                if (row.State != RowStatus.Running) row.Start(options.RevocationMode);
                var p = current.Progress;
                var fraction = p.TotalBytes == 0 ? 1.0 : Math.Clamp((double)p.BytesRead / p.TotalBytes, 0, 1);
                var percent = p.Stage switch
                {
                    AnalysisStage.OpeningFile => 0,
                    AnalysisStage.Reading => fraction * (options.InspectSignature || options.InspectFileProperties || options.InspectPeHeader || options.Catalogs is not null ? 90 : 100),
                    AnalysisStage.ReadingMetadata or AnalysisStage.ReadingPeHeader or AnalysisStage.CheckingSignature or AnalysisStage.CheckingCatalogs => 95,
                    _ => 0
                };
                row.SetProgress(p, percent);
                CurrentFile = row.FileName;
                IsCheckingSignature = p.Stage is AnalysisStage.CheckingSignature or AnalysisStage.CheckingCatalogs;
                Progress = 100.0 * (_processed + percent / 100.0) / _batchTotal;
            }
            else if (current is null && changed)
            {
                Progress = 100.0 * _processed / _batchTotal;
                IsCheckingSignature = false;
            }
            _displayedAnalysis = current;
            FlushDiagnosticDisplay();
            if (changed) OnPropertyChanged(nameof(StatusText));
        }
    }

    private async Task AnalyzeBatchAsync(string[] paths, AnalysisOptions options,
        AnalysisProgressBuffer buffer, CancellationToken token)
    {
        for (var index = 0; index < paths.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var progress = buffer.Start(index);
            FileAnalysisResult result;
#pragma warning disable CA1031 // A failed file must not discard the remaining batch.
            try
            {
                result = await _analysis.AnalyzeAsync(paths[index], options, progress, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                result = FileAnalysisResult.Failure(paths[index], AnalysisError.AnalysisFailure, ex.Message);
            }
#pragma warning restore CA1031
            buffer.Complete(index, result);
        }
    }

    private void Cancel()
    {
        ActiveJob?.Cancel();
        SetStatus("Cancelling");
        NotifyCommands();
    }

    private async Task ClearAsync()
    {
        // Clear is only enabled while idle. Keep the previous session intact
        // until its subscriptions have been detached successfully.
        var previousStatus = _statusKey;
        ActiveJob = new WindowJob();
        var token = ActiveJob.Token;
        IsFileOperation = true;
        IsBusy = true;
        SetStatus("Clearing");
        try { await ReplaceRowsAsync([], new(StringComparer.Ordinal), token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { SetStatus(previousStatus); }
        finally { EndFileOperation(); }
    }

    private async Task ReplaceRowsAsync(List<FileRowViewModel> replacement, HashSet<string> paths, CancellationToken token)
    {
        // The live collection, filter, selection and path index stay unchanged
        // throughout preparation. Restore subscriptions if cancellation wins.
        var detached = 0;
        try
        {
            for (; detached < Rows.Count; detached++)
            {
                if (detached > 0 && detached % RowBatchSize == 0)
                {
                    await Dispatcher.Yield(DispatcherPriority.Background);
                    token.ThrowIfCancellationRequested();
                }
                UnsubscribeRow(Rows[detached]);
            }
            token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            while (!_disposed && detached > 0)
            {
                SubscribeRow(Rows[--detached]);
                if (detached > 0 && detached % RowBatchSize == 0) await Dispatcher.Yield(DispatcherPriority.Background);
            }
            throw;
        }

        _fileActions.ClearError();
        LastRunSummary = null;
        _multipleSignatures.Clear();
        OnPropertyChanged(nameof(ShowSignatureSelectorColumn));
        _diagnosticRows.Clear();
        NotifyDiagnosticsChanged();
        _paths = paths;
        _rows.Presentation.Matches = null;
        _catalogPaths.Clear();
        SetSelectedRows([]);
        SelectedRow = null;
        _processed = _batchTotal = _skipped = _intakeExcluded = 0;
        Progress = 0;
        LastError = "";
        OnPropertyChanged(nameof(HasError));
        ResetFilters();
        _rows.ReplaceWith(replacement);
        SetStatus("Cleared");
        NotifyRowsChanged();
        Options.RequestColumnSizing();
    }

    private sealed class ResultRows : ObservableCollection<FileRowViewModel>
    {
        internal ResultPresentation Presentation { get; } = new();

        protected override void InsertItem(int index, FileRowViewModel item)
        {
            item.Presentation = Presentation;
            base.InsertItem(index, item);
        }

        protected override void SetItem(int index, FileRowViewModel item)
        {
            item.Presentation = Presentation;
            base.SetItem(index, item);
        }

        internal void ReplaceWith(List<FileRowViewModel> replacement)
        {
            CheckReentrancy();
            var items = (List<FileRowViewModel>)Items;
            items.Clear();
            items.AddRange(replacement);
            NotifyReset();
        }

        internal void AppendFrom(List<FileRowViewModel> rows, int start)
        {
            var count = rows.Count - start;
            if (count == 1)
            {
                Add(rows[start]);
                return;
            }

            // ListCollectionView accepts a single Add or a Reset. Keep this
            // collection and existing rows so selection and the current item survive.
            CheckReentrancy();
            ((List<FileRowViewModel>)Items).AddRange(rows.GetRange(start, count));
            NotifyReset();
        }

        private void NotifyReset()
        {
            OnPropertyChanged(new(nameof(Count)));
            OnPropertyChanged(new("Item[]"));
            OnCollectionChanged(new(NotifyCollectionChangedAction.Reset));
        }
    }

    private void OnSignaturesChanged(object? sender, EventArgs args)
    {
        if (sender is not FileRowViewModel row) return;
        var wasVisible = ShowSignatureSelectorColumn;
        if (row.HasMultipleSignatures) _multipleSignatures.Add(row);
        else _multipleSignatures.Remove(row);
        if (wasVisible != ShowSignatureSelectorColumn) OnPropertyChanged(nameof(ShowSignatureSelectorColumn));
    }

    private void OnSignatureSelectionChanged(object? sender, EventArgs args)
    {
        NotifyMoveSelectionChanged();
        RefreshAfterStateChange();
    }

    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (sender is not FileRowViewModel row || (args.PropertyName is not (null or "" or nameof(FileRowViewModel.Diagnostic)))) return;
        // A display-only notification changes neither diagnostic membership nor the selection.
        if (_refreshingRowPresentation) return;
        if (IsIdle && _selectedRows.Contains(row)) NotifyMoveSelectionChanged();
        // Diagnostic or all-property notifications cover result, reset and signature changes.
        // Track all loaded rows, independent of filters, without rescanning a large table.
        var changed = string.IsNullOrWhiteSpace(row.Diagnostic)
            ? _diagnosticRows.Remove(row) : _diagnosticRows.Add(row);
        if (changed) NotifyDiagnosticsChanged();
    }

    private void NotifyDiagnosticsChanged()
    {
        _diagnosticDisplayDirty = true;
        if (_analysisDisplay is null) FlushDiagnosticDisplay();
    }

    private void FlushDiagnosticDisplay()
    {
        if (!_diagnosticDisplayDirty) return;
        _diagnosticDisplayDirty = false;
        OnPropertyChanged(nameof(DiagnosticRowCount));
        OnPropertyChanged(nameof(ShowDiagnosticColumn));
        OnPropertyChanged(nameof(StatusText));
    }

    private void UnsubscribeRow(FileRowViewModel row)
    {
        row.PropertyChanged -= OnRowPropertyChanged;
        row.SignaturesChanged -= OnSignaturesChanged;
        row.SignatureSelectionChanged -= OnSignatureSelectionChanged;
    }

    private bool MatchesFilters(object item)
    {
        if (item is not FileRowViewModel row) return false;
        if (StateFilter.Value is RowStatus status && row.State != status) return false;
        var matchesSignature = SignatureFilterOption.Value.Matches(row.SignatureState, row.SignatureMode, row.CatalogResult);
        return matchesSignature && (_rows.Presentation.Matches?.ContainsKey(row) ?? true);
    }

    private void RefreshAfterStateChange()
    {
        if (_analysisDisplay is not null) return;
        // Refresh sorted/filtered values after a result arrives. No refresh is
        // needed in the common unfiltered/unsorted view, avoiding repeated scans.
        if (StateFilter.Value is not null || SignatureFilterOption.Value != SignatureFilter.All
            || _query.Length != 0 || RowsView.SortDescriptions.Count != 0)
        {
            RefreshView();
        }
        else
        {
            NotifyRowsChanged();
        }
    }

    private void RefreshView(bool debounce = false, bool deferSort = false)
    {
        if (_disposed || _analysisDisplay is not null) return;
        if (IsBusy)
        {
            _refreshViewWhenIdle = _query.Length > 0 || deferSort;
            return;
        }
        if (_query.Length > 0 || (deferSort && Rows.Count > RowBatchSize))
        {
            StartFilter(debounce);
            return;
        }
        CancelPendingFilter();
        PublishTextMatches(null);
    }

    private void PublishView()
    {
        RowsView.Refresh();
        NotifyRowsChanged();
    }
    private void ResetFilters()
    {
        _searchText = "";
        _query = "";
        _stateFilter = StateFilters[0];
        _signatureFilter = SignatureFilters[0];
        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(StateFilter));
        OnPropertyChanged(nameof(SignatureFilterOption));
        RefreshView();
    }
    private void NotifyRowsChanged()
    {
        OnPropertyChanged(nameof(Statistics));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowNoMatches));
        NotifyCommands();
    }
    private void SetStatus(string key) { _statusKey = key; OnPropertyChanged(nameof(StatusText)); }
    private void NotifyCommands()
    {
        BrowseCommand.NotifyCanExecuteChanged();
        AddFolderCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
        DropFilesCommand.NotifyCanExecuteChanged();
        ReanalyseCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        ClearCommand.NotifyCanExecuteChanged();
        ResetFiltersCommand.NotifyCanExecuteChanged();
        NotifyMoveSelectionChanged();
    }
    private void OnCommandError(Exception exception)
    {
        LastError = exception.Message;
        OnPropertyChanged(nameof(HasError));
        SetStatus("UnexpectedError");
    }
    private void OnCultureChanged(object? sender, EventArgs args)
    {
        OnPropertyChanged(nameof(FileActionError));
        OnPropertyChanged(nameof(IntakeFilterError));
        foreach (var option in StateFilters) option.RefreshLanguage();
        foreach (var option in SignatureFilters) option.RefreshLanguage();
        OnPropertyChanged(nameof(UiLanguage));
        OnPropertyChanged(nameof(StatusText));
        RefreshRowPresentation(language: true);
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelPendingFilter();
        _realizedRows.Clear();
        _rows.Presentation.Matches = null;
        _displayTimer?.Stop();
        _analysisDisplay?.Close();
        _strings.CultureChanged -= OnCultureChanged;
        Options.AnalysisRestored -= ApplyAnalysisPreferences;
        Options.HashFormatChanged -= OnHashFormatChanged;
        Options.ExportSelectionChanged -= OnExportSelectionChanged;
        foreach (var row in Rows) UnsubscribeRow(row);
        Options.Dispose();
        foreach (var option in ChecksumOptions) option.PropertyChanged -= OnChecksumOptionChanged;
        ActiveJob?.Cancel();
    }
}
