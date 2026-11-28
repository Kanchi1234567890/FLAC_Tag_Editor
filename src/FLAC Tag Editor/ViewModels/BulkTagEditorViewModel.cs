using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.Input;

namespace FLAC_Tag_Editor.ViewModels;

/// <summary>
/// 一括タグ適用の実行結果サマリー。
/// </summary>
public sealed record BulkTagApplyResult(
    int SelectedTrackCount,
    int AppliedFieldCount,
    int UpdatedTrackCount);

/// <summary>
/// 複数行選択時の右ペイン一括タグ編集（方式 1：明示適用モード）を統括する ViewModel。
/// </summary>
public sealed partial class BulkTagEditorViewModel : ViewModelBase, IDisposable
{
    private const string CounterNumberPlaceholder = "番号";
    private const string CounterTotalPlaceholder = "総数";
    private const string YearPlaceholder = "YYYY";
    private const string CustomTagDefaultPlaceholder = "値（複数値は「; 」区切り・空欄は保存時に書き込まれません）";
    private const string DiscModifiedBadge = "● 変更";
    private const string DiscClearedBadge = "● クリア";
    private const string DiscMixedActionBadge = "● 変更・クリア";

    private readonly DetailPaneLayoutViewModel? _detailPane;
    private readonly CustomTagCatalogViewModel? _customTagCatalog;
    private readonly Func<bool> _isBusy;
    private readonly Action<Action>? _runBatchUpdate;
    private readonly Action<BulkTagApplyResult>? _onApplied;
    private readonly IReadOnlyList<BulkTagFieldViewModel> _standardFields;

    private List<TrackItemViewModel> _selectedTracks = [];
    private int _selectedDirtyCount;
    private int _pendingChangeCount;
    private bool _suppressFieldNotifications;
    private bool _disposed;

    public BulkTagEditorViewModel(
        DetailPaneLayoutViewModel? detailPane = null,
        CustomTagCatalogViewModel? customTagCatalog = null,
        Func<bool>? isBusy = null,
        Action<Action>? runBatchUpdate = null,
        Action<BulkTagApplyResult>? onApplied = null)
    {
        _detailPane = detailPane;
        _customTagCatalog = customTagCatalog;
        _isBusy = isBusy ?? (() => false);
        _runBatchUpdate = runBatchUpdate;
        _onApplied = onApplied;

        Artist = new BulkTagFieldViewModel(
            id: "Artist",
            valueMode: BulkTagValueMode.StandardMultiValueText,
            readValue: static t => t.Artist,
            applyValue: static (t, v) =>
            {
                if (string.Equals(t.Artist, v, StringComparison.Ordinal))
                {
                    return false;
                }

                t.Artist = v;
                return true;
            },
            onStateChanged: OnFieldStateChanged,
            applyAllCommand: ApplyCommand,
            isVisible: _detailPane is not null ? () => _detailPane.Artist.IsVisible : null);

        Album = new BulkTagFieldViewModel(
            id: "Album",
            valueMode: BulkTagValueMode.SingleLineText,
            readValue: static t => t.Album,
            applyValue: static (t, v) =>
            {
                if (string.Equals(t.Album, v, StringComparison.Ordinal))
                {
                    return false;
                }

                t.Album = v;
                return true;
            },
            onStateChanged: OnFieldStateChanged,
            applyAllCommand: ApplyCommand,
            isVisible: _detailPane is not null ? () => _detailPane.Album.IsVisible : null);

        AlbumArtist = new BulkTagFieldViewModel(
            id: "AlbumArtist",
            valueMode: BulkTagValueMode.StandardMultiValueText,
            readValue: static t => t.AlbumArtist,
            applyValue: static (t, v) =>
            {
                if (string.Equals(t.AlbumArtist, v, StringComparison.Ordinal))
                {
                    return false;
                }

                t.AlbumArtist = v;
                return true;
            },
            onStateChanged: OnFieldStateChanged,
            applyAllCommand: ApplyCommand,
            isVisible: _detailPane is not null ? () => _detailPane.AlbumArtist.IsVisible : null);

        TrackCount = new BulkTagFieldViewModel(
            id: "TrackCount",
            valueMode: BulkTagValueMode.UnsignedNumeric,
            readValue: static t => BulkTagFieldViewModel.FormatUIntOrEmpty(t.TrackCount),
            applyValue: static (t, v) =>
            {
                var target = BulkTagFieldViewModel.ParseUIntOrZero(v);
                if (t.TrackCount == target)
                {
                    return false;
                }

                t.TrackCountText = BulkTagFieldViewModel.FormatUIntOrEmpty(target);
                return true;
            },
            onStateChanged: OnFieldStateChanged,
            applyAllCommand: ApplyCommand,
            isVisible: _detailPane is not null ? () => _detailPane.Track.IsVisible : null,
            defaultPlaceholder: CounterTotalPlaceholder,
            isCompact: true);

        DiscNumber = new BulkTagFieldViewModel(
            id: "DiscNumber",
            valueMode: BulkTagValueMode.UnsignedNumeric,
            readValue: static t => BulkTagFieldViewModel.FormatUIntOrEmpty(t.DiscNumber),
            applyValue: static (t, v) =>
            {
                var target = BulkTagFieldViewModel.ParseUIntOrZero(v);
                if (t.DiscNumber == target)
                {
                    return false;
                }

                t.DiscNumberText = BulkTagFieldViewModel.FormatUIntOrEmpty(target);
                return true;
            },
            onStateChanged: OnFieldStateChanged,
            applyAllCommand: ApplyCommand,
            isVisible: _detailPane is not null ? () => _detailPane.Disc.IsVisible : null,
            defaultPlaceholder: CounterNumberPlaceholder,
            isCompact: true);

        DiscCount = new BulkTagFieldViewModel(
            id: "DiscCount",
            valueMode: BulkTagValueMode.UnsignedNumeric,
            readValue: static t => BulkTagFieldViewModel.FormatUIntOrEmpty(t.DiscCount),
            applyValue: static (t, v) =>
            {
                var target = BulkTagFieldViewModel.ParseUIntOrZero(v);
                if (t.DiscCount == target)
                {
                    return false;
                }

                t.DiscCountText = BulkTagFieldViewModel.FormatUIntOrEmpty(target);
                return true;
            },
            onStateChanged: OnFieldStateChanged,
            applyAllCommand: ApplyCommand,
            isVisible: _detailPane is not null ? () => _detailPane.Disc.IsVisible : null,
            defaultPlaceholder: CounterTotalPlaceholder,
            isCompact: true);

        Year = new BulkTagFieldViewModel(
            id: "Year",
            valueMode: BulkTagValueMode.UnsignedNumeric,
            readValue: static t => BulkTagFieldViewModel.FormatUIntOrEmpty(t.Year),
            applyValue: static (t, v) =>
            {
                var target = BulkTagFieldViewModel.ParseUIntOrZero(v);
                if (t.Year == target)
                {
                    return false;
                }

                t.YearText = BulkTagFieldViewModel.FormatUIntOrEmpty(target);
                return true;
            },
            onStateChanged: OnFieldStateChanged,
            applyAllCommand: ApplyCommand,
            isVisible: _detailPane is not null ? () => _detailPane.Year.IsVisible : null,
            defaultPlaceholder: YearPlaceholder,
            isCompact: true);

        Genre = new BulkTagFieldViewModel(
            id: "Genre",
            valueMode: BulkTagValueMode.StandardMultiValueText,
            readValue: static t => t.Genre,
            applyValue: static (t, v) =>
            {
                if (string.Equals(t.Genre, v, StringComparison.Ordinal))
                {
                    return false;
                }

                t.Genre = v;
                return true;
            },
            onStateChanged: OnFieldStateChanged,
            applyAllCommand: ApplyCommand,
            isVisible: _detailPane is not null ? () => _detailPane.Genre.IsVisible : null);

        Comment = new BulkTagFieldViewModel(
            id: "Comment",
            valueMode: BulkTagValueMode.MultiLineText,
            readValue: static t => t.Comment,
            applyValue: static (t, v) =>
            {
                if (string.Equals(t.Comment, v, StringComparison.Ordinal))
                {
                    return false;
                }

                t.Comment = v;
                return true;
            },
            onStateChanged: OnFieldStateChanged,
            applyAllCommand: ApplyCommand,
            isVisible: _detailPane is not null ? () => _detailPane.Comment.IsVisible : null);

        _standardFields =
        [
            Artist,
            Album,
            AlbumArtist,
            TrackCount,
            DiscNumber,
            DiscCount,
            Year,
            Genre,
            Comment
        ];

        if (_detailPane is not null)
        {
            _detailPane.PropertyChanged += OnDetailPanePropertyChanged;
        }

        if (_customTagCatalog is not null)
        {
            _customTagCatalog.CatalogStateChanged += OnCatalogStateChanged;
            if (_customTagCatalog.Definitions.Count > 0)
            {
                SyncCustomTagDefinitions(_customTagCatalog.Definitions);
            }
        }
    }

    public BulkTagFieldViewModel Artist { get; }

    public BulkTagFieldViewModel Album { get; }

    public BulkTagFieldViewModel AlbumArtist { get; }

    public BulkTagFieldViewModel TrackCount { get; }

    public BulkTagFieldViewModel DiscNumber { get; }

    public BulkTagFieldViewModel DiscCount { get; }

    public BulkTagFieldViewModel Year { get; }

    public BulkTagFieldViewModel Genre { get; }

    public BulkTagFieldViewModel Comment { get; }

    /// <summary>
    /// 独自タグ定義カタログに連動した一括編集フィールド一覧（表示順）。
    /// </summary>
    public ObservableCollection<BulkTagFieldViewModel> DefinedCustomTags { get; } = [];

    /// <summary>
    /// 現在一括編集対象となっている選択トラック数（単一選択以下は 0）。
    /// </summary>
    public int SelectedCount => _selectedTracks.Count;

    /// <summary>
    /// 選択中トラックのうち未保存（<c>IsDirty == true</c>）の件数。
    /// </summary>
    public int SelectedDirtyCount => _selectedDirtyCount;

    public bool HasSelectedDirtyTracks => _selectedDirtyCount > 0;

    public string SelectedDirtySummaryText => HasSelectedDirtyTracks
        ? $"● 未保存: {_selectedDirtyCount} 曲"
        : string.Empty;

    public string HeaderTitleText => SelectedCount > 1
        ? $"一括編集モード（選択中 {SelectedCount} 曲）"
        : "一括編集モード";

    /// <summary>
    /// 未適用の変更・クリア指定がある有効フィールド数。
    /// </summary>
    public int PendingChangeCount => _pendingChangeCount;

    public bool HasPendingChanges => _pendingChangeCount > 0;

    public string PendingSummaryText => HasPendingChanges
        ? $"未適用: {_pendingChangeCount} 項目"
        : "変更なし（未変更項目は元の値を維持）";

    public string ApplyButtonText => HasPendingChanges
        ? $"選択中 {SelectedCount} 曲へ適用 ({_pendingChangeCount} 項目)"
        : $"選択中 {SelectedCount} 曲へ適用";

    public bool HasDiscPendingChange => DiscNumber.HasPendingChange || DiscCount.HasPendingChange;

    public bool IsDiscClearedOnly =>
        !DiscNumber.IsModified
        && !DiscCount.IsModified
        && (DiscNumber.IsCleared || DiscCount.IsCleared);

    public string DiscStateBadgeText
    {
        get
        {
            var hasModified = DiscNumber.IsModified || DiscCount.IsModified;
            var hasCleared = DiscNumber.IsCleared || DiscCount.IsCleared;
            if (hasModified && hasCleared)
            {
                return DiscMixedActionBadge;
            }

            if (hasModified)
            {
                return DiscModifiedBadge;
            }

            if (hasCleared)
            {
                return DiscClearedBadge;
            }

            return string.Empty;
        }
    }

    private bool CanApply => !_disposed && !_isBusy() && SelectedCount > 1 && HasPendingChanges;

    private bool CanResetDraft => !_disposed && !_isBusy() && HasPendingChanges;

    /// <summary>
    /// 未適用変更がある項目のみ選択全トラックへ一括適用する。
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Apply()
    {
        if (!CanApply)
        {
            return;
        }

        var targets = _selectedTracks.ToList();
        var pendingFields = EnumerateAllFields()
            .Where(f => f.HasPendingChange)
            .ToList();

        if (targets.Count <= 1 || pendingFields.Count == 0)
        {
            return;
        }

        var updatedTrackCount = 0;

        void ApplyCore()
        {
            foreach (var track in targets)
            {
                var trackChanged = false;
                foreach (var field in pendingFields)
                {
                    trackChanged |= field.ApplyToTrack(track);
                }

                if (trackChanged)
                {
                    updatedTrackCount++;
                }
            }
        }

        if (_runBatchUpdate is not null)
        {
            _runBatchUpdate(ApplyCore);
        }
        else
        {
            ApplyCore();
        }

        LoadAllFields(targets, resetDraft: true);
        _selectedDirtyCount = targets.Count(t => t.IsDirty);
        RecalculateSummaryState();

        _onApplied?.Invoke(new BulkTagApplyResult(
            SelectedTrackCount: targets.Count,
            AppliedFieldCount: pendingFields.Count,
            UpdatedTrackCount: updatedTrackCount));
    }

    /// <summary>
    /// 未適用の入力・クリア指定をすべて取り消し、現在の選択トラック状態へ戻す。
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanResetDraft))]
    private void ResetDraft()
    {
        ResetDraftAll();
    }

    /// <summary>
    /// 外部から強制的に未適用ドラフトを破棄する（選択破棄・全破棄時など）。
    /// </summary>
    public void ResetDraftAll()
    {
        if (_disposed)
        {
            return;
        }

        _suppressFieldNotifications = true;
        try
        {
            foreach (var field in EnumerateAllFields())
            {
                field.ResetDraftInternal();
            }
        }
        finally
        {
            _suppressFieldNotifications = false;
        }

        RecalculateSummaryState();
    }

    /// <summary>
    /// 選択トラック集合の変更または各トラック状態の変化に合わせて一括編集フィールドを更新する。
    /// </summary>
    public void UpdateSelection(
        IReadOnlyList<TrackItemViewModel> selectedTracks,
        int? selectedDirtyCount = null,
        bool forceResetDraft = false)
    {
        if (_disposed)
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(selectedTracks);

        var distinctTracks = CollectDistinctTracks(selectedTracks);
        if (distinctTracks.Count <= 1)
        {
            var hadActiveSelection = _selectedTracks.Count > 0 || _selectedDirtyCount > 0 || _pendingChangeCount > 0;
            _selectedTracks = [];
            _selectedDirtyCount = 0;

            if (hadActiveSelection)
            {
                LoadAllFields([], resetDraft: true);
                RecalculateSummaryState();
            }

            return;
        }

        var selectionChanged = !HasSameTrackSet(_selectedTracks, distinctTracks);
        _selectedTracks = distinctTracks;
        _selectedDirtyCount = selectedDirtyCount ?? distinctTracks.Count(static t => t.IsDirty);

        LoadAllFields(distinctTracks, resetDraft: forceResetDraft || selectionChanged);
        RecalculateSummaryState();
    }

    /// <summary>
    /// 独自タグ定義カタログの変更（追加・削除・並び替え・Label 更新）へ追従する。
    /// </summary>
    public void SyncCustomTagDefinitions(
        IReadOnlyList<CustomTagDefinitionViewModel> definitions,
        IReadOnlyList<TrackItemViewModel>? selectedTracks = null)
    {
        if (_disposed)
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(definitions);

        var existingByKey = new Dictionary<string, BulkTagFieldViewModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in DefinedCustomTags)
        {
            if (field.Definition is { } def && !string.IsNullOrWhiteSpace(def.Key))
            {
                existingByKey.TryAdd(def.Key, field);
            }
        }

        var activeTracks = selectedTracks is not null
            ? CollectDistinctTracks(selectedTracks)
            : _selectedTracks;
        if (activeTracks.Count <= 1)
        {
            activeTracks = [];
        }

        _suppressFieldNotifications = true;
        try
        {
            DefinedCustomTags.Clear();
            foreach (var def in definitions)
            {
                if (existingByKey.TryGetValue(def.Key, out var reusable))
                {
                    reusable.UpdateDefinition(def);
                    reusable.LoadFromTracks(activeTracks, resetDraft: false);
                    DefinedCustomTags.Add(reusable);
                }
                else
                {
                    var created = CreateCustomTagField(def);
                    created.LoadFromTracks(activeTracks, resetDraft: true);
                    DefinedCustomTags.Add(created);
                }
            }
        }
        finally
        {
            _suppressFieldNotifications = false;
        }

        RecalculateSummaryState();
    }

    /// <summary>
    /// ビジー状態変化時にコマンド実行可否を再通知する。
    /// </summary>
    public void NotifyCommandStates()
    {
        if (_disposed)
        {
            return;
        }

        ApplyCommand.NotifyCanExecuteChanged();
        ResetDraftCommand.NotifyCanExecuteChanged();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_detailPane is not null)
        {
            _detailPane.PropertyChanged -= OnDetailPanePropertyChanged;
        }

        if (_customTagCatalog is not null)
        {
            _customTagCatalog.CatalogStateChanged -= OnCatalogStateChanged;
        }
    }

    private BulkTagFieldViewModel CreateCustomTagField(CustomTagDefinitionViewModel definition)
    {
        return new BulkTagFieldViewModel(
            id: $"Custom:{definition.Key}",
            valueMode: BulkTagValueMode.CustomMultiValueText,
            readValue: t => t.GetCustomTagValue(definition.Key),
            applyValue: (t, v) =>
            {
                var current = t.GetCustomTagValue(definition.Key);
                if (string.Equals(current, v, StringComparison.Ordinal))
                {
                    return false;
                }

                return t.SetCustomTagValue(definition.Key, v);
            },
            onStateChanged: OnFieldStateChanged,
            applyAllCommand: ApplyCommand,
            isVisible: () => definition.IsVisible,
            definition: definition,
            defaultPlaceholder: CustomTagDefaultPlaceholder);
    }

    private void LoadAllFields(IReadOnlyList<TrackItemViewModel> tracks, bool resetDraft)
    {
        _suppressFieldNotifications = true;
        try
        {
            foreach (var field in EnumerateAllFields())
            {
                field.LoadFromTracks(tracks, resetDraft);
            }
        }
        finally
        {
            _suppressFieldNotifications = false;
        }
    }

    private IEnumerable<BulkTagFieldViewModel> EnumerateAllFields()
    {
        foreach (var standard in _standardFields)
        {
            yield return standard;
        }

        foreach (var custom in DefinedCustomTags)
        {
            yield return custom;
        }
    }

    private void OnFieldStateChanged()
    {
        if (_suppressFieldNotifications || _disposed)
        {
            return;
        }

        RecalculateSummaryState();
    }

    private void OnDetailPanePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        ResetHiddenFieldDrafts();
    }

    private void OnCatalogStateChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        ResetHiddenFieldDrafts();
    }

    private void ResetHiddenFieldDrafts()
    {
        var anyReset = false;
        _suppressFieldNotifications = true;
        try
        {
            foreach (var field in EnumerateAllFields())
            {
                anyReset |= field.ResetIfHidden();
            }
        }
        finally
        {
            _suppressFieldNotifications = false;
        }

        if (anyReset)
        {
            RecalculateSummaryState();
        }
        else
        {
            // 表示切り替えのみで PendingChangeCount が変わる可能性に備えて再計算
            RecalculateSummaryState();
        }
    }

    private void RecalculateSummaryState()
    {
        _pendingChangeCount = EnumerateAllFields().Count(static f => f.HasPendingChange);

        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectedDirtyCount));
        OnPropertyChanged(nameof(HasSelectedDirtyTracks));
        OnPropertyChanged(nameof(SelectedDirtySummaryText));
        OnPropertyChanged(nameof(HeaderTitleText));
        OnPropertyChanged(nameof(PendingChangeCount));
        OnPropertyChanged(nameof(HasPendingChanges));
        OnPropertyChanged(nameof(PendingSummaryText));
        OnPropertyChanged(nameof(ApplyButtonText));
        OnPropertyChanged(nameof(HasDiscPendingChange));
        OnPropertyChanged(nameof(IsDiscClearedOnly));
        OnPropertyChanged(nameof(DiscStateBadgeText));

        ApplyCommand.NotifyCanExecuteChanged();
        ResetDraftCommand.NotifyCanExecuteChanged();
    }

    private static List<TrackItemViewModel> CollectDistinctTracks(IReadOnlyList<TrackItemViewModel> tracks)
    {
        var result = new List<TrackItemViewModel>(tracks.Count);
        var seen = new HashSet<TrackItemViewModel>(ReferenceEqualityComparer.Instance);
        foreach (var track in tracks)
        {
            if (track is not null && seen.Add(track))
            {
                result.Add(track);
            }
        }

        return result;
    }

    private static bool HasSameTrackSet(
        IReadOnlyList<TrackItemViewModel> current,
        IReadOnlyList<TrackItemViewModel> desired)
    {
        if (current.Count != desired.Count)
        {
            return false;
        }

        var currentSet = new HashSet<TrackItemViewModel>(current, ReferenceEqualityComparer.Instance);
        foreach (var item in desired)
        {
            if (!currentSet.Contains(item))
            {
                return false;
            }
        }

        return true;
    }
}
