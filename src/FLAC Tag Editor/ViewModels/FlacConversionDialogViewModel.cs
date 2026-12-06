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
        var distinctRootCount = FlacConversionRules.CountDistinctSourceRoots(Items.Select(i => i.Item));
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
}
