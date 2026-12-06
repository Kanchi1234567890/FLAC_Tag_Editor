using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Implementations;
using FLAC_Tag_Editor.Services.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace FLAC_Tag_Editor.ViewModels;

public partial class MainWindowViewModel : ViewModelBase, IWindowCloseGuard, ITrackVisualOrderHost, IDisposable
{
    private const string SingleArtworkDropOverlayText = "ここにドロップして追加";
    private const string InitialStatusMessage = "フォルダまたはFLACファイルを選択してください";
    private const string DuplicateFileNameErrorMessage = "同一フォルダ内に同名のファイルが重複しています。";
    private const string CloseWhileSavingMessage = "保存処理の完了後にウィンドウを閉じてください";

    private readonly IFlacTagService? _flacTagService;
    private readonly IMediaPathClassifierService _mediaPathClassifierService;
    private readonly IFileDialogService? _fileDialogService;
    private readonly IDialogService? _dialogService;
    private readonly IArtworkService? _artworkService;
    private readonly IClipboardService? _clipboardService;
    private readonly ITsvPasteService? _tsvPasteService;
    private readonly ITextSearchReplaceService _textSearchReplaceService;
    private readonly IAppSettingsService? _appSettingsService;
    private readonly ICustomTagDefinitionService? _customTagDefinitionService;
    private readonly IAudioPlayerService? _audioPlayerService;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _saveCts;
    private CancellationTokenSource? _artworkCts;
    private CancellationTokenSource? _settingsLoadCts;
    private Func<IReadOnlyList<TrackItemViewModel>>? _displayedTrackOrderProvider;
    private bool _isUpdatingExternalValidation;
    private bool _isUpdatingSelectedTracks;
    private bool _isBatchUpdatingTracks;
    private int _selectedTrackCount;
    private bool _hasAnySelectedDirtyTrack;
    private bool _hasAnySelectedValidDirtyTrack;
    private bool _hasAnySelectedArtworkTrack;
    private bool _hasAnySelectedReplayGainTrack;
    private bool _hasMixedArtworkInSelection;
    private string _mixedArtworkNoticeText = string.Empty;
    private bool _disposed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedTrack))]
    [NotifyPropertyChangedFor(nameof(CanEditSingleTrackArtworkDetails))]
    [NotifyCanExecuteChangedFor(nameof(SaveSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(RevertSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddArtworkCommand))]
    [NotifyCanExecuteChangedFor(nameof(ReplaceArtworkCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedArtworkCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearAllArtworksCommand))]
    [NotifyCanExecuteChangedFor(nameof(SyncArtworksToSelectionCommand))]
    [NotifyCanExecuteChangedFor(nameof(DropArtworkCommand))]
    [NotifyCanExecuteChangedFor(nameof(SelectPreviousArtworkCommand))]
    [NotifyCanExecuteChangedFor(nameof(SelectNextArtworkCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveArtworkLeftCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveArtworkRightCommand))]
    [NotifyCanExecuteChangedFor(nameof(CalculateReplayGainSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearSelectedReplayGainCommand))]
    private TrackItemViewModel? _selectedTrack;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isSaving;

    [ObservableProperty]
    private bool _isArtworkLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDirtyTracks))]
    [NotifyPropertyChangedFor(nameof(DirtyCountText))]
    [NotifyCanExecuteChangedFor(nameof(SaveAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(RevertAllCommand))]
    private int _dirtyTrackCount;

    [ObservableProperty]
    private string _statusMessage = InitialStatusMessage;

    [ObservableProperty]
    private string _currentSourcePath = string.Empty;

    /// <summary>
    /// XAMLデザインプレビュー用コンストラクタ。
    /// </summary>
    public MainWindowViewModel()
    {
        _mediaPathClassifierService = new MediaPathClassifierService();
        _textSearchReplaceService = new DesignTimeTextSearchReplaceService();
        WindowLayout = new MainWindowLayoutViewModel();
        ColumnSettings = new TrackGridColumnSettingsViewModel();
        PasteSettings = new TsvPasteSettingsViewModel();
        Grouping = new TrackGridGroupingViewModel(hasTracks: () => HasDisplayedTracks);
        DetailPane = new DetailPaneLayoutViewModel();
        CustomTagCatalog = new CustomTagCatalogViewModel(
            initialDefinitions:
            [
                new CustomTagDefinition("LABEL", "レーベル", IsVisible: true),
                new CustomTagDefinition("LYRICIST", "作詞者", IsVisible: true)
            ]);
        CustomTagCatalog.DefinitionsChanged += OnCustomTagDefinitionsChanged;
        ColumnSettings.SyncCustomTagDefinitions(CustomTagCatalog.GetSnapshot());
        Grouping.SyncCustomTagDefinitions(CustomTagCatalog.GetSnapshot());
        BulkTagEditor = CreateBulkTagEditorViewModel();
        SearchReplace = CreateSearchReplaceViewModel();
        AudioPlayer = new AudioPlayerViewModel(
            getDisplayedTracks: () => DisplayedTracks,
            getSelectedTrack: () => SelectedTrack,
            isBusy: () => IsBusy);
        SelectedTracks.CollectionChanged += OnSelectedTracksCollectionChanged;

        var sampleTrack = new FlacTrack
        {
            FilePath = @"C:\Music\Sample Album\01 - Sample Track.flac",
            FileName = "01 - Sample Track.flac",
            FileSizeBytes = 38_420_112,
            Title = "Sample Track",
            Artist = "Sample Artist",
            Album = "Sample Album",
            AlbumArtist = "Sample Artist",
            Year = 2026,
            TrackNumber = 1,
            TrackCount = 10,
            DiscNumber = 1,
            DiscCount = 1,
            Genre = "Electronic",
            Comment = "Design-time preview track",
            Duration = TimeSpan.FromSeconds(245),
            SampleRate = 96000,
            BitsPerSample = 24,
            Channels = 2,
            Bitrate = 2890,
            CustomTags =
            [
                new CustomTagEntry("REPLAYGAIN_TRACK_GAIN", "-6.42 dB"),
                new CustomTagEntry("LABEL", "Sample Records")
            ]
        };

        var item = new TrackItemViewModel(sampleTrack, CustomTagCatalog);
        AttachTrack(item);
        Tracks.Add(item);
        DisplayedTracks.Add(item);
        SelectedTrack = Tracks[0];
        ReplaceSelectedTracks([Tracks[0]]);
        SearchReplace.RefreshTargetOptions(refreshResultsIfSelectionChanged: false);
        AudioPlayer.NotifyExternalContextChanged();
        CurrentSourcePath = @"C:\Music\Sample Album";
        StatusMessage = "1 件のFLACファイルを読み込みました";
    }

    [ActivatorUtilitiesConstructor]
    public MainWindowViewModel(
        IFlacTagService flacTagService,
        IFileDialogService fileDialogService,
        IDialogService dialogService,
        IArtworkService artworkService,
        IClipboardService clipboardService,
        ITsvPasteService tsvPasteService,
        ITextSearchReplaceService textSearchReplaceService,
        IAppSettingsService appSettingsService,
        ICustomTagDefinitionService customTagDefinitionService,
        IAudioPlayerService audioPlayerService,
        IMediaPathClassifierService? mediaPathClassifierService = null)
    {
        _flacTagService = flacTagService ?? throw new ArgumentNullException(nameof(flacTagService));
        _mediaPathClassifierService = mediaPathClassifierService ?? new MediaPathClassifierService();
        _fileDialogService = fileDialogService ?? throw new ArgumentNullException(nameof(fileDialogService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _artworkService = artworkService ?? throw new ArgumentNullException(nameof(artworkService));
        _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));
        _tsvPasteService = tsvPasteService ?? throw new ArgumentNullException(nameof(tsvPasteService));
        _textSearchReplaceService = textSearchReplaceService ?? throw new ArgumentNullException(nameof(textSearchReplaceService));
        _appSettingsService = appSettingsService ?? throw new ArgumentNullException(nameof(appSettingsService));
        _customTagDefinitionService = customTagDefinitionService ?? throw new ArgumentNullException(nameof(customTagDefinitionService));
        _audioPlayerService = audioPlayerService ?? throw new ArgumentNullException(nameof(audioPlayerService));

        WindowLayout = new MainWindowLayoutViewModel(_appSettingsService, message => StatusMessage = message);
        ColumnSettings = new TrackGridColumnSettingsViewModel(_appSettingsService, message => StatusMessage = message);
        PasteSettings = new TsvPasteSettingsViewModel(_appSettingsService, message => StatusMessage = message);
        Grouping = new TrackGridGroupingViewModel(
            appSettingsService: _appSettingsService,
            hasTracks: () => HasDisplayedTracks,
            reportStatus: message => StatusMessage = message);
        DetailPane = new DetailPaneLayoutViewModel(_appSettingsService, message => StatusMessage = message);
        CustomTagCatalog = new CustomTagCatalogViewModel(_customTagDefinitionService, message => StatusMessage = message);
        CustomTagCatalog.DefinitionsChanged += OnCustomTagDefinitionsChanged;
        BulkTagEditor = CreateBulkTagEditorViewModel();
        SearchReplace = CreateSearchReplaceViewModel();
        AudioPlayer = new AudioPlayerViewModel(
            audioPlayerService: _audioPlayerService,
            appSettingsService: _appSettingsService,
            getDisplayedTracks: () => DisplayedTracks,
            getSelectedTrack: () => SelectedTrack,
            isBusy: () => IsBusy,
            reportStatus: message => StatusMessage = message);

        SelectedTracks.CollectionChanged += OnSelectedTracksCollectionChanged;
        _settingsLoadCts = new CancellationTokenSource();
        _ = LoadInitialSettingsAsync(_settingsLoadCts.Token);
    }

    public ObservableCollection<TrackItemViewModel> Tracks { get; } = new();

    public ObservableCollection<TrackItemViewModel> DisplayedTracks { get; } = new();

    public BulkObservableCollection<TrackItemViewModel> SelectedTracks { get; } = new();

    public MainWindowLayoutViewModel WindowLayout { get; }

    public SearchReplaceViewModel SearchReplace { get; }

    public TrackGridColumnSettingsViewModel ColumnSettings { get; }

    public TsvPasteSettingsViewModel PasteSettings { get; }

    public TrackGridGroupingViewModel Grouping { get; }

    public DetailPaneLayoutViewModel DetailPane { get; }

    public CustomTagCatalogViewModel CustomTagCatalog { get; }

    public BulkTagEditorViewModel BulkTagEditor { get; }

    public AudioPlayerViewModel AudioPlayer { get; }

    public bool IsBusy => IsLoading || IsSaving || IsArtworkLoading;

    public bool HasTracks => Tracks.Count > 0;

    public bool HasDisplayedTracks => DisplayedTracks.Count > 0;

    public bool IsFilterEmpty => HasTracks && !HasDisplayedTracks;

    public bool HasSelectedTrack => SelectedTrack is not null;

    public int SelectedTrackCount => _selectedTrackCount;

    public bool HasMultipleSelectedTracks => _selectedTrackCount > 1;

    public string SelectedCountText => HasMultipleSelectedTracks
        ? $"{_selectedTrackCount} 件選択中"
        : string.Empty;

    public string ArtworkTargetSummaryText => HasMultipleSelectedTracks
        ? $"選択中 {_selectedTrackCount} 件（追加・全削除・同期が一括適用）"
        : string.Empty;

    public string ArtworkDropOverlayText => HasMultipleSelectedTracks
        ? $"ここにドロップして {_selectedTrackCount} 件に追加"
        : SingleArtworkDropOverlayText;

    public string SyncArtworksButtonText => HasMultipleSelectedTracks
        ? $"選択中 {_selectedTrackCount} 件へ同期"
        : string.Empty;

    public bool CanEditSingleTrackArtworkDetails => !IsBusy && HasSelectedTrack && !HasMultipleSelectedTracks;

    public bool HasMixedArtworkInSelection => _hasMixedArtworkInSelection;

    public string MixedArtworkNoticeText => _mixedArtworkNoticeText;

    public bool HasDirtyTracks => DirtyTrackCount > 0;

    public bool ShouldInterceptClose => IsSaving || HasDirtyTracks;

    public string DirtyCountText => HasDirtyTracks ? $"未保存: {DirtyTrackCount} 件" : string.Empty;

    public string TrackCountText => SearchReplace.IsFilterActive
        ? $"{DisplayedTracks.Count} / {Tracks.Count} トラック（フィルタ中）"
        : $"{Tracks.Count} トラック";

    private bool CanOpen => !IsBusy;

    private bool CanSaveSelected => !IsBusy && _hasAnySelectedValidDirtyTrack;

    private bool CanSaveAll => !IsBusy && Tracks.Any(t => t.IsDirty && !t.HasValidationErrors);

    private bool CanRevertSelected => !IsBusy && _hasAnySelectedDirtyTrack;

    private bool CanRevertAll => !IsBusy && HasDirtyTracks;

    private bool CanEditArtwork => !IsBusy && _selectedTrackCount > 0;

    private bool CanEditSingleArtworkSlot =>
        !IsBusy && !HasMultipleSelectedTracks && SelectedTrack is { HasSelectedArtwork: true };

    private bool CanClearAllArtworks => !IsBusy && _hasAnySelectedArtworkTrack;

    private bool CanSyncArtworksToSelection =>
        !IsBusy && HasMultipleSelectedTracks && SelectedTrack is not null;

    private bool CanSelectPreviousArtwork => SelectedTrack is { CanSelectPreviousArtwork: true };

    private bool CanSelectNextArtwork => SelectedTrack is { CanSelectNextArtwork: true };

    private bool CanMoveArtworkLeft =>
        !IsBusy && !HasMultipleSelectedTracks && SelectedTrack is { CanMoveSelectedArtworkLeft: true };

    private bool CanMoveArtworkRight =>
        !IsBusy && !HasMultipleSelectedTracks && SelectedTrack is { CanMoveSelectedArtworkRight: true };

    private bool CanPasteTsv => !IsBusy && HasTracks;

    private bool CanClearTracks => !IsBusy && HasTracks;

    private bool CanCalculateReplayGain => !IsBusy && HasTracks;

    private bool CanCalculateReplayGainSelected => !IsBusy && _selectedTrackCount > 0;

    private bool CanClearSelectedReplayGain => !IsBusy && _hasAnySelectedReplayGainTrack;

    private bool CanClearAllReplayGain => !IsBusy && Tracks.Any(t => t.HasReplayGainTags);

    private bool CanOpenFilenameFormatReplace => !IsBusy && HasTracks;

    public async Task<bool> ConfirmCloseAsync()
    {
        if (IsSaving)
        {
            StatusMessage = CloseWhileSavingMessage;
            return false;
        }

        if (!HasDirtyTracks)
        {
            CancelNonSavingOperations();
            return true;
        }

        var canProceed = await ConfirmUnsavedChangesBeforeActionAsync(UnsavedChangesPromptReason.ApplicationClose);
        if (!canProceed)
        {
            return false;
        }

        CancelNonSavingOperations();
        return true;
    }

    /// <summary>
    /// アプリ終了時に未完了の設定・独自タグ定義保存を同期的にフラッシュする。
    /// </summary>
    public void FlushPendingSavesSync()
    {
        WindowLayout.FlushPendingSaveSync();
        ColumnSettings.FlushPendingSaveSync();
        PasteSettings.FlushPendingSaveSync();
        Grouping.FlushPendingSaveSync();
        DetailPane.FlushPendingSaveSync();
        CustomTagCatalog.FlushPendingSaveSync();
        AudioPlayer.FlushPendingSaveSync();
    }

    /// <inheritdoc />
    public void SetDisplayedTrackOrderProvider(Func<IReadOnlyList<TrackItemViewModel>>? provider)
    {
        _displayedTrackOrderProvider = provider;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _displayedTrackOrderProvider = null;
        CustomTagCatalog.DefinitionsChanged -= OnCustomTagDefinitionsChanged;
        SelectedTracks.CollectionChanged -= OnSelectedTracksCollectionChanged;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;

        _saveCts?.Cancel();
        _saveCts?.Dispose();
        _saveCts = null;

        _artworkCts?.Cancel();
        _artworkCts?.Dispose();
        _artworkCts = null;

        _settingsLoadCts?.Cancel();
        _settingsLoadCts?.Dispose();
        _settingsLoadCts = null;

        WindowLayout.Dispose();
        ColumnSettings.Dispose();
        PasteSettings.Dispose();
        Grouping.Dispose();
        DetailPane.Dispose();
        CustomTagCatalog.Dispose();
        BulkTagEditor.Dispose();
        AudioPlayer.Dispose();

        ClearTracks();
    }

    private async Task LoadInitialSettingsAsync(CancellationToken cancellationToken)
    {
        await WindowLayout.LoadAsync(cancellationToken);
        await CustomTagCatalog.LoadAsync(cancellationToken);
        await ColumnSettings.LoadAsync(cancellationToken);
        await PasteSettings.LoadAsync(cancellationToken);
        await Grouping.LoadAsync(cancellationToken);
        await DetailPane.LoadAsync(cancellationToken);
        await AudioPlayer.LoadAsync(cancellationToken);
    }

    private void OnCustomTagDefinitionsChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        var snapshot = CustomTagCatalog.GetSnapshot();
        ColumnSettings.SyncCustomTagDefinitions(snapshot);

        if (Tracks.Count > 0)
        {
            RunBatchTrackUpdate(() =>
            {
                foreach (var track in Tracks)
                {
                    track.RefreshCustomTagDefinitions();
                }
            });

            RefreshDirtyState();
        }

        Grouping.SyncCustomTagDefinitions(snapshot);
        BulkTagEditor.SyncCustomTagDefinitions(CustomTagCatalog.Definitions, GetSelectedTracksSnapshot());

        SearchReplace.RefreshTargetOptions(refreshResultsIfSelectionChanged: false);
        if (SearchReplace.IsOpen && !SearchReplace.IsExecutingReplace)
        {
            SearchReplace.RefreshResults(notifyFilter: true);
        }
    }

    private void CancelNonSavingOperations()
    {
        _loadCts?.Cancel();
        _artworkCts?.Cancel();
    }

    private void AttachTrack(TrackItemViewModel item)
    {
        item.PropertyChanged += OnTrackItemPropertyChanged;
    }

    private void DetachTrack(TrackItemViewModel item)
    {
        item.PropertyChanged -= OnTrackItemPropertyChanged;
    }

    private void OnTrackItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isUpdatingExternalValidation || _isBatchUpdatingTracks)
        {
            return;
        }

        if (string.Equals(e.PropertyName, nameof(TrackItemViewModel.IsDirty), StringComparison.Ordinal)
            || string.Equals(e.PropertyName, nameof(TrackItemViewModel.HasValidationErrors), StringComparison.Ordinal)
            || string.Equals(e.PropertyName, nameof(TrackItemViewModel.HasArtwork), StringComparison.Ordinal)
            || string.Equals(e.PropertyName, nameof(TrackItemViewModel.HasArtworkData), StringComparison.Ordinal)
            || string.Equals(e.PropertyName, nameof(TrackItemViewModel.ArtworkCount), StringComparison.Ordinal)
            || string.Equals(e.PropertyName, nameof(TrackItemViewModel.ArtworkInfoDisplay), StringComparison.Ordinal))
        {
            RefreshDirtyState();
        }
        else if (string.Equals(e.PropertyName, nameof(TrackItemViewModel.SelectedArtwork), StringComparison.Ordinal))
        {
            NotifyArtworkCommandStates();
        }
        else if (string.Equals(e.PropertyName, nameof(TrackItemViewModel.HasUnregisteredCustomTags), StringComparison.Ordinal))
        {
            var selectionChanged = SearchReplace.RefreshTargetOptions(refreshResultsIfSelectionChanged: false);
            if (selectionChanged && SearchReplace.IsOpen && !SearchReplace.IsExecutingReplace)
            {
                SearchReplace.RefreshResults(notifyFilter: true);
            }

            UpdateSelectionDerivedState();
            ClearAllReplayGainCommand.NotifyCanExecuteChanged();
        }
        else if (string.Equals(e.PropertyName, TrackItemViewModel.CustomTagsChangedPropertyName, StringComparison.Ordinal))
        {
            UpdateSelectionDerivedState();
            ClearAllReplayGainCommand.NotifyCanExecuteChanged();
        }
        else if (HasMultipleSelectedTracks && IsBulkEditableTrackProperty(e.PropertyName))
        {
            UpdateSelectionDerivedState();
        }

        if (SearchReplace.IsOpen
            && !SearchReplace.IsExecutingReplace
            && IsSearchableTrackProperty(e.PropertyName))
        {
            SearchReplace.RefreshResults(notifyFilter: false);
        }
    }

    partial void OnSelectedTrackChanged(TrackItemViewModel? value)
    {
        UpdateSelectionDerivedState();
        SearchReplace.NotifyCommandStates();
        AudioPlayer.NotifyExternalContextChanged();
    }

    private void OnSelectedTracksCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_isUpdatingSelectedTracks)
        {
            return;
        }

        UpdateSelectionDerivedState();
        SearchReplace.NotifyCommandStates();
    }

    partial void OnIsLoadingChanged(bool value) => NotifyBusyStateChanged();

    partial void OnIsSavingChanged(bool value) => NotifyBusyStateChanged();

    partial void OnIsArtworkLoadingChanged(bool value) => NotifyBusyStateChanged();

    private void NotifyBusyStateChanged()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanEditSingleTrackArtworkDetails));

        OpenFolderCommand.NotifyCanExecuteChanged();
        AppendFolderCommand.NotifyCanExecuteChanged();
        OpenFilesCommand.NotifyCanExecuteChanged();
        AppendFilesCommand.NotifyCanExecuteChanged();
        DropTracksCommand.NotifyCanExecuteChanged();
        SaveSelectedCommand.NotifyCanExecuteChanged();
        SaveAllCommand.NotifyCanExecuteChanged();
        RevertSelectedCommand.NotifyCanExecuteChanged();
        RevertAllCommand.NotifyCanExecuteChanged();
        AddArtworkCommand.NotifyCanExecuteChanged();
        ReplaceArtworkCommand.NotifyCanExecuteChanged();
        RemoveSelectedArtworkCommand.NotifyCanExecuteChanged();
        ClearAllArtworksCommand.NotifyCanExecuteChanged();
        SyncArtworksToSelectionCommand.NotifyCanExecuteChanged();
        DropArtworkCommand.NotifyCanExecuteChanged();
        MoveArtworkLeftCommand.NotifyCanExecuteChanged();
        MoveArtworkRightCommand.NotifyCanExecuteChanged();
        PasteTsvCommand.NotifyCanExecuteChanged();
        ClearTrackListCommand.NotifyCanExecuteChanged();
        OpenCustomTagManagerCommand.NotifyCanExecuteChanged();
        CalculateReplayGainCommand.NotifyCanExecuteChanged();
        CalculateReplayGainSelectedCommand.NotifyCanExecuteChanged();
        ClearSelectedReplayGainCommand.NotifyCanExecuteChanged();
        ClearAllReplayGainCommand.NotifyCanExecuteChanged();
        OpenFilenameFormatReplaceCommand.NotifyCanExecuteChanged();
        OpenFlacConversionCommand.NotifyCanExecuteChanged();

        SearchReplace.NotifyCommandStates();
        BulkTagEditor.NotifyCommandStates();
        AudioPlayer.NotifyExternalContextChanged();
    }

    private void RefreshDirtyState()
    {
        ValidateDuplicateFileNames();
        DirtyTrackCount = Tracks.Count(t => t.IsDirty);
        SaveAllCommand.NotifyCanExecuteChanged();
        RevertAllCommand.NotifyCanExecuteChanged();
        PasteTsvCommand.NotifyCanExecuteChanged();
        ClearTrackListCommand.NotifyCanExecuteChanged();
        CalculateReplayGainCommand.NotifyCanExecuteChanged();
        ClearAllReplayGainCommand.NotifyCanExecuteChanged();
        OpenFilenameFormatReplaceCommand.NotifyCanExecuteChanged();
        UpdateSelectionDerivedState();
        SearchReplace.NotifyCommandStates();
    }

    private SearchReplaceViewModel CreateSearchReplaceViewModel()
    {
        return new SearchReplaceViewModel(
            _textSearchReplaceService,
            getAllTracks: () => Tracks,
            getDisplayedTracks: () => DisplayedTracks,
            getSelectedTrack: () => SelectedTrack,
            selectTrack: SelectTrackFromSearch,
            isBusy: () => IsBusy,
            onFilterChanged: SyncDisplayedTracks,
            onReplaceApplied: OnSearchReplaceApplied,
            getCustomTagDefinitions: () => CustomTagCatalog.Definitions);
    }

    private BulkTagEditorViewModel CreateBulkTagEditorViewModel()
    {
        return new BulkTagEditorViewModel(
            detailPane: DetailPane,
            customTagCatalog: CustomTagCatalog,
            isBusy: () => IsBusy,
            runBatchUpdate: RunBatchTrackUpdate,
            onApplied: OnBulkTagsApplied);
    }

    private void RunBatchTrackUpdate(Action action)
    {
        _isBatchUpdatingTracks = true;
        try
        {
            action();
        }
        finally
        {
            _isBatchUpdatingTracks = false;
        }
    }

    private Dictionary<string, TrackItemViewModel> BuildTracksByPathMap()
    {
        var tracksByPath = new Dictionary<string, TrackItemViewModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var track in Tracks)
        {
            tracksByPath.TryAdd(track.FilePath, track);
        }

        return tracksByPath;
    }

    private void OnBulkTagsApplied(BulkTagApplyResult result)
    {
        RefreshDirtyState();
        if (SearchReplace.IsOpen && !SearchReplace.IsExecutingReplace)
        {
            SearchReplace.RefreshResults(notifyFilter: true);
        }

        if (result.UpdatedTrackCount == 0)
        {
            StatusMessage = "適用によるタグ値の変更はありませんでした";
        }
        else if (result.UpdatedTrackCount < result.SelectedTrackCount)
        {
            StatusMessage = $"選択中 {result.SelectedTrackCount} 曲へ {result.AppliedFieldCount} 項目を一括適用しました（変更 {result.UpdatedTrackCount} 曲・未保存）";
        }
        else
        {
            StatusMessage = $"選択中 {result.SelectedTrackCount} 曲へ {result.AppliedFieldCount} 項目を一括適用しました（未保存）";
        }
    }

    private void SelectTrackFromSearch(TrackItemViewModel track)
    {
        if (!DisplayedTracks.Contains(track))
        {
            return;
        }

        SelectedTrack = track;
        ReplaceSelectedTracks([track]);
    }

    private List<TrackItemViewModel> GetSelectedTracksSnapshot()
    {
        if (Tracks.Count == 0)
        {
            return [];
        }

        var loadedTracks = new HashSet<TrackItemViewModel>(Tracks);
        if (SelectedTracks.Count > 0)
        {
            var result = new List<TrackItemViewModel>(SelectedTracks.Count);
            var seen = new HashSet<TrackItemViewModel>();
            foreach (var track in SelectedTracks)
            {
                if (track is not null && loadedTracks.Contains(track) && seen.Add(track))
                {
                    result.Add(track);
                }
            }

            if (result.Count > 0)
            {
                return result;
            }
        }

        if (SelectedTrack is { } primary && loadedTracks.Contains(primary))
        {
            return [primary];
        }

        return [];
    }

    private void ReplaceSelectedTracks(IReadOnlyList<TrackItemViewModel> desiredTracks)
    {
        var uniqueDesired = new List<TrackItemViewModel>(desiredTracks.Count);
        var desiredSet = new HashSet<TrackItemViewModel>();
        foreach (var track in desiredTracks)
        {
            if (track is not null && desiredSet.Add(track))
            {
                uniqueDesired.Add(track);
            }
        }

        if (SelectedTracks.Count == uniqueDesired.Count
            && SelectedTracks.All(desiredSet.Contains))
        {
            UpdateSelectionDerivedState();
            return;
        }

        _isUpdatingSelectedTracks = true;
        try
        {
            SelectedTracks.ReplaceAll(uniqueDesired);
        }
        finally
        {
            _isUpdatingSelectedTracks = false;
        }

        UpdateSelectionDerivedState();
    }

    private void UpdateSelectionDerivedState()
    {
        var selectedTracks = GetSelectedTracksSnapshot();
        var newCount = selectedTracks.Count;
        var hasDirty = false;
        var hasValidDirty = false;
        var selectedDirtyCount = 0;
        var hasArtwork = false;
        var hasReplayGain = false;
        var withArtworkCount = 0;
        var hasMixedArtwork = false;
        var referenceTrack = SelectedTrack is { } primary && selectedTracks.Contains(primary)
            ? primary
            : selectedTracks.FirstOrDefault();

        foreach (var track in selectedTracks)
        {
            if (track.IsDirty)
            {
                hasDirty = true;
                selectedDirtyCount++;
                if (!track.HasValidationErrors)
                {
                    hasValidDirty = true;
                }
            }

            if (track.HasArtworkData)
            {
                hasArtwork = true;
                withArtworkCount++;
            }

            if (!hasReplayGain && track.HasReplayGainTags)
            {
                hasReplayGain = true;
            }

            if (!hasMixedArtwork && referenceTrack is not null && !referenceTrack.HasSameArtworkAs(track))
            {
                hasMixedArtwork = true;
            }
        }

        var newMixedNotice = hasMixedArtwork
            ? $"※ 選択中の {newCount} 件に異なるアートワークが含まれます（設定済み: {withArtworkCount} 件）"
            : string.Empty;

        var countChanged = _selectedTrackCount != newCount;
        var mixedChanged = _hasMixedArtworkInSelection != hasMixedArtwork;
        var mixedNoticeChanged = !string.Equals(_mixedArtworkNoticeText, newMixedNotice, StringComparison.Ordinal);

        _selectedTrackCount = newCount;
        _hasAnySelectedDirtyTrack = hasDirty;
        _hasAnySelectedValidDirtyTrack = hasValidDirty;
        _hasAnySelectedArtworkTrack = hasArtwork;
        _hasAnySelectedReplayGainTrack = hasReplayGain;
        _hasMixedArtworkInSelection = hasMixedArtwork;
        _mixedArtworkNoticeText = newMixedNotice;

        if (countChanged)
        {
            OnPropertyChanged(nameof(SelectedTrackCount));
            OnPropertyChanged(nameof(HasMultipleSelectedTracks));
            OnPropertyChanged(nameof(SelectedCountText));
            OnPropertyChanged(nameof(ArtworkTargetSummaryText));
            OnPropertyChanged(nameof(ArtworkDropOverlayText));
            OnPropertyChanged(nameof(SyncArtworksButtonText));
            OnPropertyChanged(nameof(CanEditSingleTrackArtworkDetails));
        }

        if (mixedChanged)
        {
            OnPropertyChanged(nameof(HasMixedArtworkInSelection));
        }

        if (mixedNoticeChanged)
        {
            OnPropertyChanged(nameof(MixedArtworkNoticeText));
        }

        SaveSelectedCommand.NotifyCanExecuteChanged();
        RevertSelectedCommand.NotifyCanExecuteChanged();
        CalculateReplayGainSelectedCommand.NotifyCanExecuteChanged();
        ClearSelectedReplayGainCommand.NotifyCanExecuteChanged();
        NotifyArtworkCommandStates();
        BulkTagEditor.UpdateSelection(selectedTracks, selectedDirtyCount);
    }

    private void OnSearchReplaceApplied(string statusMessage)
    {
        RefreshDirtyState();
        StatusMessage = statusMessage;
    }

    private void SyncDisplayedTracks()
    {
        var desiredTracks = SearchReplace.IsFilterActive
            ? Tracks.Where(SearchReplace.IsTrackMatching).ToList()
            : Tracks.ToList();

        if (!HasSameSequence(DisplayedTracks, desiredTracks))
        {
            var previousSelected = SelectedTrack;
            var previousSelectedTracks = SelectedTracks.ToList();

            DisplayedTracks.Clear();
            foreach (var item in desiredTracks)
            {
                DisplayedTracks.Add(item);
            }

            var displayedSet = new HashSet<TrackItemViewModel>(DisplayedTracks);
            var retainedSelection = previousSelectedTracks
                .Where(displayedSet.Contains)
                .ToList();

            if (previousSelected is not null && displayedSet.Contains(previousSelected))
            {
                SelectedTrack = previousSelected;
            }
            else
            {
                SelectedTrack = retainedSelection.FirstOrDefault() ?? DisplayedTracks.FirstOrDefault();
            }

            if (retainedSelection.Count == 0 && SelectedTrack is not null)
            {
                retainedSelection.Add(SelectedTrack);
            }

            ReplaceSelectedTracks(retainedSelection);
        }

        OnPropertyChanged(nameof(HasDisplayedTracks));
        OnPropertyChanged(nameof(IsFilterEmpty));
        OnPropertyChanged(nameof(TrackCountText));
        SearchReplace.NotifyCommandStates();
        AudioPlayer.NotifyExternalContextChanged();
        Grouping.NotifyTracksChanged();
    }

    private void ValidateDuplicateFileNames()
    {
        if (Tracks.Count == 0)
        {
            return;
        }

        var targetCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var track in Tracks)
        {
            var targetPath = track.TargetFilePath;
            targetCounts[targetPath] = targetCounts.GetValueOrDefault(targetPath) + 1;
        }

        _isUpdatingExternalValidation = true;
        try
        {
            foreach (var track in Tracks)
            {
                var isDuplicate = targetCounts.GetValueOrDefault(track.TargetFilePath) > 1;
                track.SetExternalFileNameError(isDuplicate ? DuplicateFileNameErrorMessage : null);
            }
        }
        finally
        {
            _isUpdatingExternalValidation = false;
        }
    }

    private static bool HasSameSequence(
        ObservableCollection<TrackItemViewModel> current,
        List<TrackItemViewModel> desired)
    {
        if (current.Count != desired.Count)
        {
            return false;
        }

        for (var i = 0; i < current.Count; i++)
        {
            if (!ReferenceEquals(current[i], desired[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSearchableTrackProperty(string? propertyName)
    {
        return propertyName is nameof(TrackItemViewModel.FileName)
            or nameof(TrackItemViewModel.Title)
            or nameof(TrackItemViewModel.Artist)
            or nameof(TrackItemViewModel.Album)
            or nameof(TrackItemViewModel.AlbumArtist)
            or nameof(TrackItemViewModel.Genre)
            or nameof(TrackItemViewModel.Comment)
            or TrackItemViewModel.CustomTagsChangedPropertyName
            or nameof(TrackItemViewModel.IsDirty);
    }

    private static bool IsBulkEditableTrackProperty(string? propertyName)
    {
        return propertyName is nameof(TrackItemViewModel.Artist)
            or nameof(TrackItemViewModel.Album)
            or nameof(TrackItemViewModel.AlbumArtist)
            or nameof(TrackItemViewModel.TrackCount)
            or nameof(TrackItemViewModel.DiscNumber)
            or nameof(TrackItemViewModel.DiscCount)
            or nameof(TrackItemViewModel.Year)
            or nameof(TrackItemViewModel.Genre)
            or nameof(TrackItemViewModel.Comment);
    }

    private sealed class DesignTimeTextSearchReplaceService : ITextSearchReplaceService
    {
        public string? ValidatePattern(SearchReplaceQuery query) => null;
        public int CountMatches(string? input, SearchReplaceQuery query, bool isFileName = false) => 0;
        public TextReplaceResult Replace(string? input, SearchReplaceQuery query, bool isFileName = false) =>
            new(input ?? string.Empty, 0, false);
        public FileNameValidationResult ValidateFileName(string? fileName) =>
            FlacFileNameValidator.Validate(fileName);
    }
}
