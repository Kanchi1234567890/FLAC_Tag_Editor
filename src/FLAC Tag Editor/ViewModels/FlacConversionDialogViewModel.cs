using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Interfaces;

namespace FLAC_Tag_Editor.ViewModels;

/// <summary>
/// 非FLAC音声・動画ファイルの FLAC 変換ダイアログ ViewModel（Avalonia 型非依存）。
/// FFmpeg パス検証、対象ファイル追加・除外・D&amp;D、変換オプション永続化、並列変換＋ReplayGain＋安全削除の進捗制御を担う。
/// </summary>
public sealed partial class FlacConversionDialogViewModel : ViewModelBase, IWindowCloseGuard, IDisposable
{
    private const string BrowseFfmpegDialogTitle = "FFmpeg 実行ファイル (ffmpeg.exe) を選択";
    private const string BrowseOutputFolderDialogTitle = "FLAC の出力先フォルダを選択";
    private const string AddConvertibleFilesDialogTitle = "FLACへ変換する音声・動画ファイルを選択";
    private const string AddConvertibleFolderDialogTitle = "FLACへ変換するフォルダを選択";
    private const string EmptyItemsStatusText = "変換する音声・動画ファイルまたはフォルダを追加してください";
    private const string ReadyStatusText = "オプションを確認し、「変換開始」をクリックしてください";
    private const string MissingCustomOutputDirStatusText = "出力先フォルダを指定してください";
    private const int SettingsSaveDebounceMs = 250;

    private readonly IFlacConversionService? _conversionService;
    private readonly IMediaPathClassifierService? _mediaPathClassifierService;
    private readonly IFileDialogService? _fileDialogService;
    private readonly IAppSettingsService? _appSettingsService;
    private readonly AsyncSaveCoordinator<FlacConversionSettingsSnapshot> _settingsSaveCoordinator;

    private readonly List<string> _sessionConvertedPaths = [];
    private readonly HashSet<string> _sessionConvertedPathSet = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _validationCts;
    private CancellationTokenSource? _conversionCts;
    private Task? _runningConversionTask;
    private FlacConversionItemViewModel[] _activeBatchRows = [];
    private bool _isApplyingSettings;
    private bool _hasExecutedBatch;
    private int _sessionConvertedCount;
    private int _sessionSkippedCount;
    private int _sessionFailedCount;
    private int _sessionDeletedSourceCount;
    private bool _disposed;

    public event Action<FlacConversionDialogResult?>? CloseRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCustomFfmpegPath))]
    [NotifyCanExecuteChangedFor(nameof(ClearFfmpegPathCommand))]
    private string _ffmpegPath = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FfmpegStatusBadgeText))]
    private bool _isFfmpegAvailable;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BrowseFfmpegCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearFfmpegPathCommand))]
    [NotifyCanExecuteChangedFor(nameof(ValidateFfmpegCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartConversionCommand))]
    private bool _isValidatingFfmpeg;

    [ObservableProperty]
    private string _ffmpegStatusDetailText = "FFmpeg を確認中...";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedItemCommand))]
    private FlacConversionItemViewModel? _selectedItem;

    [ObservableProperty]
    private FlacCompressionLevelOption _selectedCompressionLevelOption =
        FlacCompressionLevelOption.AllOptions.First(o => o.Level == FlacConversionRules.DefaultCompressionLevel);

    [ObservableProperty]
    private FlacBitDepthOption _selectedBitDepthOption = FlacBitDepthOption.AllOptions[0];

    [ObservableProperty]
    private FlacSampleRateOption _selectedSampleRateOption = FlacSampleRateOption.AllOptions[0];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditCustomOutputOptions))]
    [NotifyPropertyChangedFor(nameof(HasCustomOutputDirectoryError))]
    [NotifyCanExecuteChangedFor(nameof(BrowseOutputDirectoryCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartConversionCommand))]
    private bool _isSameAsSourceOutput = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditCustomOutputOptions))]
    [NotifyPropertyChangedFor(nameof(HasCustomOutputDirectoryError))]
    [NotifyCanExecuteChangedFor(nameof(BrowseOutputDirectoryCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartConversionCommand))]
    private bool _isCustomDirectoryOutput;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCustomOutputDirectoryError))]
    [NotifyCanExecuteChangedFor(nameof(StartConversionCommand))]
    private string _customOutputDirectory = string.Empty;

    [ObservableProperty]
    private bool _preserveSubfolderStructure = true;

    [ObservableProperty]
    private FlacConflictModeOption _selectedConflictModeOption = FlacConflictModeOption.AllOptions[0];

    [ObservableProperty]
    private bool _preserveMetadata = true;

    [ObservableProperty]
    private bool _preserveArtwork = true;

    [ObservableProperty]
    private FlacParallelismOption _selectedParallelismOption = FlacParallelismOption.AllOptions[0];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditReplayGainOptions))]
    [NotifyPropertyChangedFor(nameof(CanEditReplayGainGrouping))]
    private bool _applyReplayGain;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditReplayGainGrouping))]
    private bool _isReplayGainTrackAndAlbumMode = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditReplayGainGrouping))]
    private bool _isReplayGainTrackOnlyMode;

    [ObservableProperty]
    private ReplayGainAlbumGroupingOption _selectedReplayGainAlbumGroupingOption =
        ReplayGainAlbumGroupingOption.AllOptions[0];

    /// <summary>
    /// 変換成功後に元ファイルを削除するか（誤操作防止のためダイアログ起動時は常に OFF にリセット）。
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditSourceDeletionMode))]
    [NotifyPropertyChangedFor(nameof(IsPermanentDeleteSelected))]
    private bool _deleteSourceAfterConversion;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPermanentDeleteSelected))]
    private FlacSourceDeletionModeOption _selectedSourceDeletionModeOption =
        FlacSourceDeletionModeOption.AllOptions[0];

    [ObservableProperty]
    private bool _autoAppendToTrackList = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditOptions))]
    [NotifyPropertyChangedFor(nameof(CanEditCustomOutputOptions))]
    [NotifyPropertyChangedFor(nameof(CanEditReplayGainOptions))]
    [NotifyPropertyChangedFor(nameof(CanEditReplayGainGrouping))]
    [NotifyPropertyChangedFor(nameof(CanEditSourceDeletionMode))]
    [NotifyCanExecuteChangedFor(nameof(BrowseFfmpegCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearFfmpegPathCommand))]
    [NotifyCanExecuteChangedFor(nameof(ValidateFfmpegCommand))]
    [NotifyCanExecuteChangedFor(nameof(BrowseOutputDirectoryCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddFilesCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(DropItemsCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveItemCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedItemCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearItemsCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartConversionCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelConversionCommand))]
    private bool _isConverting;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddFilesCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(DropItemsCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartConversionCommand))]
    private bool _isAddingItems;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _progressCountText = string.Empty;

    [ObservableProperty]
    private string _currentStatusText = EmptyItemsStatusText;

    [ObservableProperty]
    private string _resultSummaryText = string.Empty;

    /// <summary>
    /// XAML デザインプレビュー用コンストラクタ。
    /// </summary>
    public FlacConversionDialogViewModel()
    {
        _settingsSaveCoordinator = new AsyncSaveCoordinator<FlacConversionSettingsSnapshot>(null);
        IsFfmpegAvailable = true;
        FfmpegStatusDetailText = @"自動検出: C:\ffmpeg\bin\ffmpeg.exe (ffmpeg version 7.1)";

        var sampleAudio = new FlacConversionItemViewModel(
            new ConvertibleMediaItem(@"C:\Music\Source\01 - Opening.wav", MediaSourceKind.ConvertibleAudio),
            RemoveItem);
        var sampleVideo = new FlacConversionItemViewModel(
            new ConvertibleMediaItem(@"C:\Videos\Live\02 - Encore.mp4", MediaSourceKind.ConvertibleVideo),
            RemoveItem);
        Items.Add(sampleAudio);
        Items.Add(sampleVideo);
        RefreshPlannedOutputs();
        CurrentStatusText = ReadyStatusText;
        ResultSummaryText = TargetCountSummaryText;
    }

    public FlacConversionDialogViewModel(
        FlacConversionDialogContext context,
        IFlacConversionService conversionService,
        IMediaPathClassifierService mediaPathClassifierService,
        IFileDialogService fileDialogService,
        IAppSettingsService appSettingsService)
    {
        ArgumentNullException.ThrowIfNull(context);
        _conversionService = conversionService ?? throw new ArgumentNullException(nameof(conversionService));
        _mediaPathClassifierService = mediaPathClassifierService ?? throw new ArgumentNullException(nameof(mediaPathClassifierService));
        _fileDialogService = fileDialogService ?? throw new ArgumentNullException(nameof(fileDialogService));
        _appSettingsService = appSettingsService ?? throw new ArgumentNullException(nameof(appSettingsService));

        _settingsSaveCoordinator = new AsyncSaveCoordinator<FlacConversionSettingsSnapshot>(
            PersistSettingsSnapshotAsync,
            debounceMilliseconds: SettingsSaveDebounceMs);

        _isApplyingSettings = true;
        try
        {
            FfmpegPath = context.InitialFfmpegPath ?? string.Empty;
            DeleteSourceAfterConversion = false;
        }
        finally
        {
            _isApplyingSettings = false;
        }

        AddConvertibleItemsInternal(context.InitialItems, updateStatusMessage: false);
        CurrentStatusText = Items.Count > 0 ? ReadyStatusText : EmptyItemsStatusText;
        ResultSummaryText = TargetCountSummaryText;
    }

    public ObservableCollection<FlacConversionItemViewModel> Items { get; } = new();

    public IReadOnlyList<FlacCompressionLevelOption> CompressionLevelOptions => FlacCompressionLevelOption.AllOptions;

    public IReadOnlyList<FlacBitDepthOption> BitDepthOptions => FlacBitDepthOption.AllOptions;

    public IReadOnlyList<FlacSampleRateOption> SampleRateOptions => FlacSampleRateOption.AllOptions;

    public IReadOnlyList<FlacConflictModeOption> ConflictModeOptions => FlacConflictModeOption.AllOptions;

    public IReadOnlyList<FlacParallelismOption> ParallelismOptions => FlacParallelismOption.AllOptions;

    public IReadOnlyList<ReplayGainAlbumGroupingOption> ReplayGainAlbumGroupingOptions => ReplayGainAlbumGroupingOption.AllOptions;

    public IReadOnlyList<FlacSourceDeletionModeOption> SourceDeletionModeOptions => FlacSourceDeletionModeOption.AllOptions;

    public bool HasItems => Items.Count > 0;

    public bool HasCustomFfmpegPath => !string.IsNullOrWhiteSpace(FfmpegPath);

    public bool CanEditOptions => !IsConverting;

    public bool CanEditCustomOutputOptions => !IsConverting && IsCustomDirectoryOutput;

    public bool HasCustomOutputDirectoryError =>
        IsCustomDirectoryOutput && string.IsNullOrWhiteSpace(CustomOutputDirectory);

    public bool CanEditReplayGainOptions => !IsConverting && ApplyReplayGain;

    public bool CanEditReplayGainGrouping =>
        !IsConverting && ApplyReplayGain && IsReplayGainTrackAndAlbumMode;

    public bool CanEditSourceDeletionMode => !IsConverting && DeleteSourceAfterConversion;

    public bool IsPermanentDeleteSelected =>
        DeleteSourceAfterConversion
        && SelectedSourceDeletionModeOption.Mode == FlacSourceDeletionMode.PermanentDelete;

    public string FfmpegStatusBadgeText => IsValidatingFfmpeg
        ? "確認中"
        : (IsFfmpegAvailable ? "利用可能" : "未検出");

    public string TargetCountSummaryText
    {
        get
        {
            if (Items.Count == 0)
            {
                return "対象: 0 件";
            }

            var videoCount = Items.Count(i => i.IsVideo);
            var audioCount = Items.Count - videoCount;
            return videoCount > 0
                ? $"対象: {Items.Count} 件（音声 {audioCount} / 動画 {videoCount}）"
                : $"対象: {Items.Count} 件（音声 {audioCount}）";
        }
    }

    public bool ShouldInterceptClose => IsConverting;

    private bool CanBrowseOrValidateFfmpeg => !IsConverting && !IsValidatingFfmpeg;

    private bool CanClearFfmpegPath => !IsConverting && !IsValidatingFfmpeg && HasCustomFfmpegPath;

    private bool CanBrowseOutputDirectory => !IsConverting && IsCustomDirectoryOutput;

    private bool CanModifyItems => !IsConverting && !IsAddingItems;

    private bool CanRemoveSelectedItem =>
        !IsConverting && SelectedItem is { CanRemove: true };

    private bool CanClearItems => !IsConverting && Items.Count > 0;

    private bool CanStartConversion =>
        !IsConverting
        && !IsAddingItems
        && !IsValidatingFfmpeg
        && Items.Count > 0
        && !HasCustomOutputDirectoryError
        && Items.Any(i => i.Status != FlacConversionItemStatus.Converted || !i.IsSourceDeleted);

    private bool CanCancelConversion => IsConverting;

    /// <summary>
    /// <c>settings.toml</c> から変換オプションおよび FFmpeg パスを読み込み、FFmpeg の検証を開始する。
    /// 「元ファイルを削除する」は安全のため常に OFF (<c>false</c>) へ初期化される。
    /// </summary>
    public async Task LoadSettingsAsync(CancellationToken cancellationToken = default)
    {
        if (_appSettingsService is not null && !_disposed)
        {
            try
            {
                var loadResult = await _appSettingsService.LoadAsync(cancellationToken);
                ApplyLoadedSettings(loadResult.Settings);
            }
            catch
            {
                // 設定読み込みエラー時は既定値のまま続行
            }
        }

        // 誤削除防止のため起動・オープン時は常に OFF
        DeleteSourceAfterConversion = false;
        RefreshPlannedOutputs();
        UpdateIdleStatusForCurrentState();

        _ = ValidateFfmpegInternalAsync(savePathToSettings: false);
    }

    /// <summary>
    /// ダイアログ終了時にメイン画面へ返す結果モデルを構築する。
    /// 一度も変換が実行されていない場合は <c>null</c> を返す。
    /// </summary>
    public FlacConversionDialogResult? BuildDialogResult()
    {
        if (!_hasExecutedBatch && _sessionConvertedPaths.Count == 0)
        {
            return null;
        }

        var pathsToAppend = AutoAppendToTrackList
            ? _sessionConvertedPaths.ToList()
            : [];

        return new FlacConversionDialogResult(
            ConvertedFlacPathsToAppend: pathsToAppend,
            TotalConvertedCount: _sessionConvertedCount,
            TotalSkippedCount: _sessionSkippedCount,
            TotalFailedCount: _sessionFailedCount,
            TotalDeletedSourceCount: _sessionDeletedSourceCount,
            AutoAppendEnabled: AutoAppendToTrackList);
    }

    public async Task<bool> ConfirmCloseAsync()
    {
        if (IsConverting)
        {
            CancelConversion();
            var runningTask = _runningConversionTask;
            if (runningTask is not null)
            {
                try
                {
                    await runningTask;
                }
                catch
                {
                    // キャンセル終了例外は無視
                }
            }
        }

        _settingsSaveCoordinator.FlushSync();
        return true;
    }

    [RelayCommand(CanExecute = nameof(CanBrowseOrValidateFfmpeg))]
    private async Task BrowseFfmpegAsync()
    {
        if (_fileDialogService is null)
        {
            return;
        }

        var selectedPath = await _fileDialogService.OpenFfmpegExecutableAsync(BrowseFfmpegDialogTitle);
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return;
        }

        FfmpegPath = selectedPath;
        await ValidateFfmpegInternalAsync(savePathToSettings: true);
    }

    [RelayCommand(CanExecute = nameof(CanClearFfmpegPath))]
    private async Task ClearFfmpegPathAsync()
    {
        FfmpegPath = string.Empty;
        await ValidateFfmpegInternalAsync(savePathToSettings: true);
    }

    [RelayCommand(CanExecute = nameof(CanBrowseOrValidateFfmpeg))]
    private async Task ValidateFfmpegAsync()
    {
        await ValidateFfmpegInternalAsync(savePathToSettings: true);
    }

    [RelayCommand(CanExecute = nameof(CanBrowseOutputDirectory))]
    private async Task BrowseOutputDirectoryAsync()
    {
        if (_fileDialogService is null)
        {
            return;
        }

        var folder = await _fileDialogService.OpenFolderAsync(BrowseOutputFolderDialogTitle);
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        CustomOutputDirectory = folder;
    }

    [RelayCommand(CanExecute = nameof(CanModifyItems))]
    private async Task AddFilesAsync()
    {
        if (_fileDialogService is null || _mediaPathClassifierService is null)
        {
            return;
        }

        var paths = await _fileDialogService.OpenConvertibleMediaFilesAsync(AddConvertibleFilesDialogTitle);
        if (paths.Count == 0)
        {
            return;
        }

        await ClassifyAndAddPathsAsync(paths, includeSubdirectories: false);
    }

    [RelayCommand(CanExecute = nameof(CanModifyItems))]
    private async Task AddFolderAsync()
    {
        if (_fileDialogService is null || _mediaPathClassifierService is null)
        {
            return;
        }

        var folderPath = await _fileDialogService.OpenFolderAsync(AddConvertibleFolderDialogTitle);
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return;
        }

        await ClassifyAndAddPathsAsync([folderPath], includeSubdirectories: true);
    }

    [RelayCommand(CanExecute = nameof(CanModifyItems))]
    private async Task DropItemsAsync(IReadOnlyList<string>? droppedPaths)
    {
        if (_mediaPathClassifierService is null || droppedPaths is null || droppedPaths.Count == 0)
        {
            return;
        }

        await ClassifyAndAddPathsAsync(droppedPaths, includeSubdirectories: true);
    }

    [RelayCommand(CanExecute = nameof(CanModifyItems))]
    private void RemoveItem(FlacConversionItemViewModel? item)
    {
        if (IsConverting || item is null || !item.CanRemove)
        {
            return;
        }

        if (ReferenceEquals(SelectedItem, item))
        {
            SelectedItem = null;
        }

        if (Items.Remove(item))
        {
            NotifyItemsCollectionMutated();
        }
    }

    [RelayCommand(CanExecute = nameof(CanRemoveSelectedItem))]
    private void RemoveSelectedItem()
    {
        if (SelectedItem is { CanRemove: true } target)
        {
            RemoveItem(target);
        }
    }

    [RelayCommand(CanExecute = nameof(CanClearItems))]
    private void ClearItems()
    {
        if (IsConverting || Items.Count == 0)
        {
            return;
        }

        SelectedItem = null;
        Items.Clear();
        NotifyItemsCollectionMutated();
    }

    [RelayCommand(CanExecute = nameof(CanStartConversion))]
    private async Task StartConversionAsync()
    {
        if (_conversionService is null || IsConverting)
        {
            return;
        }

        if (HasCustomOutputDirectoryError)
        {
            CurrentStatusText = MissingCustomOutputDirStatusText;
            return;
        }

        var options = BuildConversionOptions();
        var distinctRootCount = CountDistinctSourceRoots(Items.Select(i => i.Item));

        var pendingOrRetryableRows = Items
            .Where(i => i.Status != FlacConversionItemStatus.Converted)
            .ToArray();

        if (pendingOrRetryableRows.Length == 0)
        {
            pendingOrRetryableRows = Items
                .Where(i => !i.IsSourceDeleted)
                .ToArray();
        }

        if (pendingOrRetryableRows.Length == 0)
        {
            CurrentStatusText = "変換可能な対象ファイルがありません";
            return;
        }

        foreach (var row in pendingOrRetryableRows)
        {
            row.ResetForRetry(options, distinctRootCount);
        }

        _settingsSaveCoordinator.Schedule(BuildSettingsSnapshot(), immediate: true);

        _conversionCts?.Cancel();
        _conversionCts?.Dispose();
        _conversionCts = new CancellationTokenSource();
        var cancellationToken = _conversionCts.Token;

        _activeBatchRows = pendingOrRetryableRows;
        ProgressPercent = 0;
        ProgressCountText = string.Empty;
        IsConverting = true;
        CurrentStatusText = "FFmpeg を確認中...";

        var task = RunConversionCoreAsync(pendingOrRetryableRows, options, cancellationToken);
        _runningConversionTask = task;

        try
        {
            await task;
        }
        finally
        {
            if (ReferenceEquals(_runningConversionTask, task))
            {
                _runningConversionTask = null;
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancelConversion))]
    private void CancelConversion()
    {
        if (!IsConverting)
        {
            return;
        }

        CurrentStatusText = "FLAC 変換をキャンセルしています...";
        _conversionCts?.Cancel();
    }

    [RelayCommand]
    private async Task CloseAsync()
    {
        if (IsConverting)
        {
            await ConfirmCloseAsync();
        }
        else
        {
            _settingsSaveCoordinator.FlushSync();
        }

        CloseRequested?.Invoke(BuildDialogResult());
    }

    partial void OnIsValidatingFfmpegChanged(bool value)
    {
        OnPropertyChanged(nameof(FfmpegStatusBadgeText));
    }

    partial void OnSelectedCompressionLevelOptionChanged(FlacCompressionLevelOption value)
    {
        ScheduleSettingsSave();
    }

    partial void OnSelectedBitDepthOptionChanged(FlacBitDepthOption value)
    {
        ScheduleSettingsSave();
    }

    partial void OnSelectedSampleRateOptionChanged(FlacSampleRateOption value)
    {
        ScheduleSettingsSave();
    }

    partial void OnIsSameAsSourceOutputChanged(bool value)
    {
        if (value && IsCustomDirectoryOutput)
        {
            IsCustomDirectoryOutput = false;
        }

        RefreshPlannedOutputs();
        UpdateIdleStatusForCurrentState();
        ScheduleSettingsSave();
    }

    partial void OnIsCustomDirectoryOutputChanged(bool value)
    {
        if (value && IsSameAsSourceOutput)
        {
            IsSameAsSourceOutput = false;
        }

        RefreshPlannedOutputs();
        UpdateIdleStatusForCurrentState();
        ScheduleSettingsSave();
    }

    partial void OnCustomOutputDirectoryChanged(string value)
    {
        RefreshPlannedOutputs();
        UpdateIdleStatusForCurrentState();
        ScheduleSettingsSave();
    }

    partial void OnPreserveSubfolderStructureChanged(bool value)
    {
        RefreshPlannedOutputs();
        ScheduleSettingsSave();
    }

    partial void OnSelectedConflictModeOptionChanged(FlacConflictModeOption value)
    {
        ScheduleSettingsSave();
    }

    partial void OnPreserveMetadataChanged(bool value)
    {
        ScheduleSettingsSave();
    }

    partial void OnPreserveArtworkChanged(bool value)
    {
        ScheduleSettingsSave();
    }

    partial void OnSelectedParallelismOptionChanged(FlacParallelismOption value)
    {
        ScheduleSettingsSave();
    }

    partial void OnApplyReplayGainChanged(bool value)
    {
        ScheduleSettingsSave();
    }

    partial void OnIsReplayGainTrackAndAlbumModeChanged(bool value)
    {
        if (value && IsReplayGainTrackOnlyMode)
        {
            IsReplayGainTrackOnlyMode = false;
        }

        ScheduleSettingsSave();
    }

    partial void OnIsReplayGainTrackOnlyModeChanged(bool value)
    {
        if (value && IsReplayGainTrackAndAlbumMode)
        {
            IsReplayGainTrackAndAlbumMode = false;
        }

        ScheduleSettingsSave();
    }

    partial void OnSelectedReplayGainAlbumGroupingOptionChanged(ReplayGainAlbumGroupingOption value)
    {
        ScheduleSettingsSave();
    }

    partial void OnSelectedSourceDeletionModeOptionChanged(FlacSourceDeletionModeOption value)
    {
        ScheduleSettingsSave();
    }

    partial void OnAutoAppendToTrackListChanged(bool value)
    {
        ScheduleSettingsSave();
    }

    public FlacConversionOptions BuildConversionOptions()
    {
        return new FlacConversionOptions
        {
            FfmpegPath = FfmpegPath.Trim(),
            CompressionLevel = SelectedCompressionLevelOption?.Level ?? FlacConversionRules.DefaultCompressionLevel,
            BitDepthMode = SelectedBitDepthOption?.Mode ?? FlacConversionBitDepthMode.Auto,
            SampleRateMode = SelectedSampleRateOption?.Mode ?? FlacConversionSampleRateMode.Original,
            OutputDirectoryMode = IsCustomDirectoryOutput
                ? FlacConversionOutputDirectoryMode.CustomDirectory
                : FlacConversionOutputDirectoryMode.SameAsSource,
            CustomOutputDirectory = CustomOutputDirectory.Trim(),
            PreserveSubfolderStructure = PreserveSubfolderStructure,
            ConflictMode = SelectedConflictModeOption?.Mode ?? FlacConversionConflictMode.Skip,
            PreserveMetadata = PreserveMetadata,
            PreserveArtwork = PreserveArtwork,
            MaxParallelism = SelectedParallelismOption?.MaxParallelism ?? 0,
            ApplyReplayGain = ApplyReplayGain,
            ReplayGainMode = IsReplayGainTrackOnlyMode
                ? ReplayGainCalculationMode.TrackOnly
                : ReplayGainCalculationMode.TrackAndAlbum,
            ReplayGainAlbumGrouping = SelectedReplayGainAlbumGroupingOption?.Mode
                                      ?? ReplayGainAlbumGroupingMode.ByAlbumTag,
            DeleteSourceAfterConversion = DeleteSourceAfterConversion,
            SourceDeletionMode = SelectedSourceDeletionModeOption?.Mode ?? FlacSourceDeletionMode.RecycleBin
        };
    }

    private async Task ClassifyAndAddPathsAsync(IReadOnlyList<string> inputPaths, bool includeSubdirectories)
    {
        if (_mediaPathClassifierService is null || IsConverting || IsAddingItems)
        {
            return;
        }

        IsAddingItems = true;
        CurrentStatusText = "追加された項目を確認中...";

        try
        {
            var classification = await _mediaPathClassifierService.ClassifyPathsAsync(
                inputPaths,
                includeSubdirectories);

            if (classification.ConvertibleItems.Count == 0)
            {
                CurrentStatusText = classification.HasFlacFiles
                    ? "選択された項目はすでに .flac ファイルです（変換不要）"
                    : "変換対象の非FLAC音声・動画ファイルが見つかりませんでした";
                return;
            }

            AddConvertibleItemsInternal(classification.ConvertibleItems, updateStatusMessage: true);
        }
        catch (Exception ex)
        {
            CurrentStatusText = $"項目追加エラー: {ex.Message}";
        }
        finally
        {
            IsAddingItems = false;
        }
    }

    private void AddConvertibleItemsInternal(
        IReadOnlyList<ConvertibleMediaItem> newItems,
        bool updateStatusMessage)
    {
        if (newItems.Count == 0)
        {
            return;
        }

        var existingSet = new HashSet<string>(
            Items.Select(i => NormalizeFullPath(i.SourceFilePath)),
            StringComparer.OrdinalIgnoreCase);

        var addedCount = 0;
        var duplicateCount = 0;

        foreach (var item in newItems)
        {
            if (string.IsNullOrWhiteSpace(item.FilePath))
            {
                continue;
            }

            var normalized = NormalizeFullPath(item.FilePath);
            if (!existingSet.Add(normalized))
            {
                duplicateCount++;
                continue;
            }

            Items.Add(new FlacConversionItemViewModel(item, RemoveItem));
            addedCount++;
        }

        NotifyItemsCollectionMutated();

        if (updateStatusMessage)
        {
            if (addedCount > 0 && duplicateCount > 0)
            {
                CurrentStatusText = $"{addedCount} 件の変換対象を追加しました（重複 {duplicateCount} 件スキップ）";
            }
            else if (addedCount > 0)
            {
                CurrentStatusText = $"{addedCount} 件の変換対象を追加しました";
            }
            else if (duplicateCount > 0)
            {
                CurrentStatusText = $"選択された {duplicateCount} 件はすでに一覧へ追加されています";
            }
        }
    }

    private void NotifyItemsCollectionMutated()
    {
        RefreshPlannedOutputs();
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(TargetCountSummaryText));
        if (!_hasExecutedBatch)
        {
            ResultSummaryText = TargetCountSummaryText;
        }

        ClearItemsCommand.NotifyCanExecuteChanged();
        StartConversionCommand.NotifyCanExecuteChanged();
        RemoveSelectedItemCommand.NotifyCanExecuteChanged();

        if (Items.Count == 0)
        {
            CurrentStatusText = EmptyItemsStatusText;
        }
        else if (string.Equals(CurrentStatusText, EmptyItemsStatusText, StringComparison.Ordinal))
        {
            UpdateIdleStatusForCurrentState();
        }
    }

    private void RefreshPlannedOutputs()
    {
        if (Items.Count == 0)
        {
            return;
        }

        var options = BuildConversionOptions();
        var distinctRootCount = CountDistinctSourceRoots(Items.Select(i => i.Item));
        foreach (var row in Items)
        {
            row.UpdatePlannedOutput(options, distinctRootCount);
        }
    }

    private void UpdateIdleStatusForCurrentState()
    {
        if (IsConverting)
        {
            return;
        }

        if (Items.Count == 0)
        {
            CurrentStatusText = EmptyItemsStatusText;
        }
        else if (HasCustomOutputDirectoryError)
        {
            CurrentStatusText = MissingCustomOutputDirStatusText;
        }
        else if (!_hasExecutedBatch)
        {
            CurrentStatusText = ReadyStatusText;
        }
    }

    private async Task RunConversionCoreAsync(
        FlacConversionItemViewModel[] targetRows,
        FlacConversionOptions options,
        CancellationToken cancellationToken)
    {
        try
        {
            var progress = new Progress<FlacConversionProgress>(OnProgressReported);
            var inputs = targetRows.Select(r => r.Item).ToList();

            var batchResult = await _conversionService!.ConvertAsync(
                inputs,
                options,
                progress,
                cancellationToken);

            _hasExecutedBatch = true;
            IsFfmpegAvailable = true;

            foreach (var itemResult in batchResult.ItemResults)
            {
                if (itemResult.ItemIndex >= 0 && itemResult.ItemIndex < targetRows.Length)
                {
                    targetRows[itemResult.ItemIndex].ApplyFinalResult(itemResult);
                }

                if (itemResult.HasOutputFlac && _sessionConvertedPathSet.Add(NormalizeFullPath(itemResult.OutputFlacPath!)))
                {
                    _sessionConvertedPaths.Add(itemResult.OutputFlacPath!);
                }
            }

            _sessionConvertedCount += batchResult.ConvertedCount;
            _sessionSkippedCount += batchResult.SkippedCount;
            _sessionFailedCount += batchResult.FailedCount;
            _sessionDeletedSourceCount += batchResult.DeletedSourceCount;

            ProgressPercent = 100.0;
            ResultSummaryText = BuildBatchResultSummary(batchResult);
            CurrentStatusText = BuildCompletionStatusText(batchResult);
        }
        catch (OperationCanceledException)
        {
            foreach (var row in targetRows)
            {
                if (row.Status == FlacConversionItemStatus.Converting)
                {
                    row.ApplyLiveProgress(FlacConversionItemStatus.Canceled, null, null);
                }
            }

            CurrentStatusText = "FLAC 変換をキャンセルしました";
            ResultSummaryText = "変換はキャンセルされました";
        }
        catch (Exception ex)
        {
            IsFfmpegAvailable = false;
            FfmpegStatusDetailText = ex.Message;
            CurrentStatusText = $"変換エラー: {ex.Message}";
        }
        finally
        {
            _activeBatchRows = [];
            IsConverting = false;
            StartConversionCommand.NotifyCanExecuteChanged();
        }
    }

    private void OnProgressReported(FlacConversionProgress progress)
    {
        if (_disposed || !IsConverting || progress.Phase == FlacConversionProgressPhase.Completed)
        {
            return;
        }

        ProgressPercent = progress.ProgressPercent;
        ProgressCountText = progress.TotalSteps > 0
            ? $"{progress.CompletedSteps} / {progress.TotalSteps} ({progress.ProgressPercent:0}%)"
            : string.Empty;
        CurrentStatusText = progress.StatusText;

        if (progress.ItemIndex is { } idx
            && idx >= 0
            && idx < _activeBatchRows.Length
            && progress.ItemStatus is { } itemStatus)
        {
            _activeBatchRows[idx].ApplyLiveProgress(
                itemStatus,
                progress.ItemOutputPath,
                progress.ItemDetailMessage);
        }
    }

    private string BuildCompletionStatusText(FlacConversionBatchResult batchResult)
    {
        if (batchResult.ConvertedCount > 0)
        {
            return AutoAppendToTrackList
                ? $"変換完了（成功 {batchResult.ConvertedCount} 件）—「閉じる」で現在のトラック一覧へ追加されます"
                : $"変換完了（成功 {batchResult.ConvertedCount} 件）";
        }

        if (batchResult.SkippedCount > 0 && batchResult.FailedCount == 0)
        {
            return $"同名の .flac ファイルが既に存在するため {batchResult.SkippedCount} 件すべてスキップされました";
        }

        return $"FLAC 変換に失敗しました（失敗 {batchResult.FailedCount} 件）";
    }

    private static string BuildBatchResultSummary(FlacConversionBatchResult batchResult)
    {
        var parts = new List<string>(4)
        {
            $"成功 {batchResult.ConvertedCount} 件"
        };

        if (batchResult.SkippedCount > 0)
        {
            parts.Add($"スキップ {batchResult.SkippedCount} 件");
        }

        if (batchResult.FailedCount > 0)
        {
            parts.Add($"失敗 {batchResult.FailedCount} 件");
        }

        if (batchResult.DeletedSourceCount > 0)
        {
            parts.Add($"元削除 {batchResult.DeletedSourceCount} 件");
        }

        return $"変換結果: {string.Join(" / ", parts)}";
    }

    private async Task ValidateFfmpegInternalAsync(bool savePathToSettings)
    {
        if (_conversionService is null || _disposed)
        {
            return;
        }

        _validationCts?.Cancel();
        _validationCts?.Dispose();
        _validationCts = new CancellationTokenSource();
        var cancellationToken = _validationCts.Token;

        var targetPath = FfmpegPath.Trim();
        IsValidatingFfmpeg = true;
        FfmpegStatusDetailText = "FFmpeg を確認中...";

        try
        {
            var result = await _conversionService.ValidateFfmpegAsync(targetPath, cancellationToken);
            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            IsFfmpegAvailable = result.IsAvailable;
            if (result.IsAvailable)
            {
                var sourceLabel = result.IsAutoDetected ? "自動検出" : "指定パス";
                var versionSuffix = string.IsNullOrWhiteSpace(result.VersionText)
                    ? string.Empty
                    : $" ({result.VersionText})";
                FfmpegStatusDetailText = $"{sourceLabel}: {result.ResolvedPath}{versionSuffix}";
            }
            else
            {
                FfmpegStatusDetailText = result.ErrorMessage ?? "FFmpeg が見つかりません。";
            }

            if (savePathToSettings)
            {
                ScheduleSettingsSave(immediate: true);
            }
        }
        catch (OperationCanceledException)
        {
            // 後続の検証リクエストに置き換わった場合は無視
        }
        catch (Exception ex)
        {
            IsFfmpegAvailable = false;
            FfmpegStatusDetailText = $"FFmpeg 確認エラー: {ex.Message}";
        }
        finally
        {
            if (!_disposed && !cancellationToken.IsCancellationRequested)
            {
                IsValidatingFfmpeg = false;
            }
        }
    }

    private void ApplyLoadedSettings(AppSettings settings)
    {
        _isApplyingSettings = true;
        try
        {
            if (string.IsNullOrWhiteSpace(FfmpegPath)
                && !string.IsNullOrWhiteSpace(settings.ReplayGain?.FfmpegPath))
            {
                FfmpegPath = settings.ReplayGain.FfmpegPath;
            }

            var conv = settings.FlacConversion ?? FlacConversionSettings.CreateDefault();
            var level = conv.GetNormalizedCompressionLevel();
            SelectedCompressionLevelOption = FlacCompressionLevelOption.AllOptions
                .FirstOrDefault(o => o.Level == level)
                ?? FlacCompressionLevelOption.AllOptions.First(o => o.Level == FlacConversionRules.DefaultCompressionLevel);

            var bitDepthMode = conv.GetParsedBitDepthMode();
            SelectedBitDepthOption = FlacBitDepthOption.AllOptions
                .FirstOrDefault(o => o.Mode == bitDepthMode)
                ?? FlacBitDepthOption.AllOptions[0];

            var sampleRateMode = conv.GetParsedSampleRateMode();
            SelectedSampleRateOption = FlacSampleRateOption.AllOptions
                .FirstOrDefault(o => o.Mode == sampleRateMode)
                ?? FlacSampleRateOption.AllOptions[0];

            var outputMode = conv.GetParsedOutputDirectoryMode();
            IsCustomDirectoryOutput = outputMode == FlacConversionOutputDirectoryMode.CustomDirectory;
            IsSameAsSourceOutput = !IsCustomDirectoryOutput;
            CustomOutputDirectory = conv.CustomOutputDirectory ?? string.Empty;
            PreserveSubfolderStructure = conv.PreserveSubfolderStructure;

            var conflictMode = conv.GetParsedConflictMode();
            SelectedConflictModeOption = FlacConflictModeOption.AllOptions
                .FirstOrDefault(o => o.Mode == conflictMode)
                ?? FlacConflictModeOption.AllOptions[0];

            PreserveMetadata = conv.PreserveMetadata;
            PreserveArtwork = conv.PreserveArtwork;

            var maxParallelism = conv.GetNormalizedMaxParallelism();
            SelectedParallelismOption = FlacParallelismOption.AllOptions
                .FirstOrDefault(o => o.MaxParallelism == maxParallelism)
                ?? FlacParallelismOption.AllOptions[0];

            ApplyReplayGain = conv.ApplyReplayGain;
            var rgMode = conv.GetParsedReplayGainMode();
            IsReplayGainTrackOnlyMode = rgMode == ReplayGainCalculationMode.TrackOnly;
            IsReplayGainTrackAndAlbumMode = !IsReplayGainTrackOnlyMode;

            var rgGrouping = conv.GetParsedReplayGainAlbumGrouping();
            SelectedReplayGainAlbumGroupingOption = ReplayGainAlbumGroupingOption.AllOptions
                .FirstOrDefault(o => o.Mode == rgGrouping)
                ?? ReplayGainAlbumGroupingOption.AllOptions[0];

            var deletionMode = conv.GetParsedSourceDeletionMode();
            SelectedSourceDeletionModeOption = FlacSourceDeletionModeOption.AllOptions
                .FirstOrDefault(o => o.Mode == deletionMode)
                ?? FlacSourceDeletionModeOption.AllOptions[0];

            // 元ファイル削除 ON/OFF は永続化せず常に OFF
            DeleteSourceAfterConversion = false;
            AutoAppendToTrackList = conv.AutoAppendToTrackList;
        }
        finally
        {
            _isApplyingSettings = false;
        }
    }

    private void ScheduleSettingsSave(bool immediate = false)
    {
        if (_isApplyingSettings || _disposed || _appSettingsService is null)
        {
            return;
        }

        _settingsSaveCoordinator.Schedule(BuildSettingsSnapshot(), immediate);
    }

    private FlacConversionSettingsSnapshot BuildSettingsSnapshot()
    {
        var conversionSettings = new FlacConversionSettings
        {
            CompressionLevel = SelectedCompressionLevelOption?.Level ?? FlacConversionRules.DefaultCompressionLevel,
            BitDepthMode = (SelectedBitDepthOption?.Mode ?? FlacConversionBitDepthMode.Auto).ToString(),
            SampleRateMode = (SelectedSampleRateOption?.Mode ?? FlacConversionSampleRateMode.Original).ToString(),
            OutputDirectoryMode = (IsCustomDirectoryOutput
                ? FlacConversionOutputDirectoryMode.CustomDirectory
                : FlacConversionOutputDirectoryMode.SameAsSource).ToString(),
            CustomOutputDirectory = CustomOutputDirectory.Trim(),
            PreserveSubfolderStructure = PreserveSubfolderStructure,
            ConflictMode = (SelectedConflictModeOption?.Mode ?? FlacConversionConflictMode.Skip).ToString(),
            PreserveMetadata = PreserveMetadata,
            PreserveArtwork = PreserveArtwork,
            MaxParallelism = SelectedParallelismOption?.MaxParallelism ?? 0,
            ApplyReplayGain = ApplyReplayGain,
            ReplayGainMode = (IsReplayGainTrackOnlyMode
                ? ReplayGainCalculationMode.TrackOnly
                : ReplayGainCalculationMode.TrackAndAlbum).ToString(),
            ReplayGainAlbumGrouping = (SelectedReplayGainAlbumGroupingOption?.Mode
                                      ?? ReplayGainAlbumGroupingMode.ByAlbumTag).ToString(),
            SourceDeletionMode = (SelectedSourceDeletionModeOption?.Mode
                                  ?? FlacSourceDeletionMode.RecycleBin).ToString(),
            AutoAppendToTrackList = AutoAppendToTrackList
        };

        return new FlacConversionSettingsSnapshot(FfmpegPath.Trim(), conversionSettings);
    }

    private async Task PersistSettingsSnapshotAsync(
        FlacConversionSettingsSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        if (_appSettingsService is null)
        {
            return;
        }

        await _appSettingsService.UpdateAsync(settings =>
        {
            settings.ReplayGain ??= ReplayGainSettings.CreateDefault();
            settings.ReplayGain.FfmpegPath = snapshot.FfmpegPath;
            settings.FlacConversion = snapshot.ConversionSettings;
        }, cancellationToken);
    }

    private static int CountDistinctSourceRoots(IEnumerable<ConvertibleMediaItem> items)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.SourceRootDirectoryPath))
            {
                continue;
            }

            try
            {
                roots.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(item.SourceRootDirectoryPath)));
            }
            catch
            {
                roots.Add(item.SourceRootDirectoryPath.Trim());
            }
        }

        return Math.Max(1, roots.Count);
    }

    private static string NormalizeFullPath(string path)
    {
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch
        {
            return path.Trim();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _settingsSaveCoordinator.Dispose();

        _validationCts?.Cancel();
        _validationCts?.Dispose();
        _validationCts = null;

        _conversionCts?.Cancel();
        _conversionCts?.Dispose();
        _conversionCts = null;
    }

    private sealed record FlacConversionSettingsSnapshot(
        string FfmpegPath,
        FlacConversionSettings ConversionSettings);
}
