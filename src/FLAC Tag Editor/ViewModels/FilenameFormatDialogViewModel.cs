using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Interfaces;

namespace FLAC_Tag_Editor.ViewModels;

/// <summary>
/// 書式ビルダーの独自タグ選択肢モデル。
/// </summary>
public sealed record FilenameCustomTagOption(string Key, string Label)
{
    public string DisplayLabel => string.IsNullOrWhiteSpace(Label) ? Key : Label;

    public string ComboDisplayText => string.IsNullOrWhiteSpace(Label)
        ? Key
        : $"{Label} ({Key})";
}

/// <summary>
/// 書式ビルダー内の 1 セグメント（タグまたは固定文字列）を表す編集用 ViewModel。
/// </summary>
public sealed partial class FilenameFormatSegmentItemViewModel : ViewModelBase
{
    private readonly string _customTagRawLabel;
    private readonly string _customTagDisplayLabel;
    private readonly Action _onChanged;
    private readonly Action<FilenameFormatSegmentItemViewModel> _onMoveLeft;
    private readonly Action<FilenameFormatSegmentItemViewModel> _onMoveRight;
    private readonly Action<FilenameFormatSegmentItemViewModel> _onRemove;

    [ObservableProperty]
    private string _literalText;

    [ObservableProperty]
    private FilenameZeroPadOption _selectedZeroPadOption;

    [ObservableProperty]
    private bool _canMoveLeft;

    [ObservableProperty]
    private bool _canMoveRight;

    [ObservableProperty]
    private bool _isFocusRequested;

    public FilenameFormatSegmentItemViewModel(
        FilenameFormatSegment segment,
        IReadOnlyDictionary<string, CustomTagDefinition> customDefinitionsByKey,
        Action onChanged,
        Action<FilenameFormatSegmentItemViewModel> onMoveLeft,
        Action<FilenameFormatSegmentItemViewModel> onMoveRight,
        Action<FilenameFormatSegmentItemViewModel> onRemove,
        bool isFocusRequested = false)
    {
        ArgumentNullException.ThrowIfNull(segment);
        ArgumentNullException.ThrowIfNull(customDefinitionsByKey);
        _onChanged = onChanged ?? throw new ArgumentNullException(nameof(onChanged));
        _onMoveLeft = onMoveLeft ?? throw new ArgumentNullException(nameof(onMoveLeft));
        _onMoveRight = onMoveRight ?? throw new ArgumentNullException(nameof(onMoveRight));
        _onRemove = onRemove ?? throw new ArgumentNullException(nameof(onRemove));

        Kind = segment.Kind;
        StandardTag = segment.StandardTag;
        CustomTagKey = segment.CustomTagKey;
        _literalText = segment.LiteralText;
        _isFocusRequested = isFocusRequested;

        if (Kind == FilenameFormatSegmentKind.CustomTag
            && customDefinitionsByKey.TryGetValue(CustomTagKey, out var definition))
        {
            _customTagRawLabel = definition.Label;
            _customTagDisplayLabel = definition.DisplayLabel;
        }
        else
        {
            _customTagRawLabel = string.Empty;
            _customTagDisplayLabel = CustomTagKey;
        }

        var normalizedDigits = StandardTag.NormalizeZeroPadDigits(segment.ZeroPadDigits);
        _selectedZeroPadOption = FilenameZeroPadOption.AllOptions
            .FirstOrDefault(o => o.Digits == normalizedDigits)
            ?? FilenameZeroPadOption.AllOptions[0];
    }

    public FilenameFormatSegmentKind Kind { get; }

    public FilenameStandardTagKind StandardTag { get; }

    public string CustomTagKey { get; }

    public bool IsStandardTag => Kind == FilenameFormatSegmentKind.StandardTag;

    public bool IsCustomTag => Kind == FilenameFormatSegmentKind.CustomTag;

    public bool IsLiteral => Kind == FilenameFormatSegmentKind.Literal;

    public bool IsTag => !IsLiteral;

    public bool SupportsZeroPadding => IsStandardTag && StandardTag.SupportsZeroPadding();

    public IReadOnlyList<FilenameZeroPadOption> ZeroPadOptions => FilenameZeroPadOption.AllOptions;

    public string TagDisplayText => Kind switch
    {
        FilenameFormatSegmentKind.StandardTag => $"[{StandardTag.GetTokenName()}]",
        FilenameFormatSegmentKind.CustomTag => $"[{_customTagDisplayLabel}]",
        _ => string.Empty
    };

    public string TagToolTipText => Kind switch
    {
        FilenameFormatSegmentKind.StandardTag => $"標準タグ: {StandardTag.GetOption().DisplayName}",
        FilenameFormatSegmentKind.CustomTag => string.IsNullOrWhiteSpace(_customTagRawLabel)
            ? $"独自タグ: {CustomTagKey}"
            : $"独自タグ: {_customTagRawLabel} ({CustomTagKey})",
        _ => "任意の固定文字列（区切り文字など）"
    };

    partial void OnLiteralTextChanged(string value)
    {
        if (value is null)
        {
            LiteralText = string.Empty;
            return;
        }

        _onChanged();
    }

    partial void OnSelectedZeroPadOptionChanged(FilenameZeroPadOption value)
    {
        if (value is null)
        {
            SelectedZeroPadOption = FilenameZeroPadOption.AllOptions[0];
            return;
        }

        _onChanged();
    }

    partial void OnCanMoveLeftChanged(bool value)
    {
        MoveLeftCommand.NotifyCanExecuteChanged();
    }

    partial void OnCanMoveRightChanged(bool value)
    {
        MoveRightCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanMoveLeft))]
    private void MoveLeft()
    {
        _onMoveLeft(this);
    }

    [RelayCommand(CanExecute = nameof(CanMoveRight))]
    private void MoveRight()
    {
        _onMoveRight(this);
    }

    [RelayCommand]
    private void Remove()
    {
        _onRemove(this);
    }

    public FilenameFormatSegment ToModel()
    {
        return Kind switch
        {
            FilenameFormatSegmentKind.StandardTag => FilenameFormatSegment.ForStandardTag(
                StandardTag,
                SelectedZeroPadOption?.Digits ?? 0),
            FilenameFormatSegmentKind.CustomTag => FilenameFormatSegment.ForCustomTag(CustomTagKey),
            FilenameFormatSegmentKind.Literal => FilenameFormatSegment.ForLiteral(LiteralText),
            _ => FilenameFormatSegment.ForLiteral(string.Empty)
        };
    }
}

/// <summary>
/// タグを用いたファイル名の一括置換ダイアログの ViewModel。
/// 書式プリセットの作成・編集・削除・切替、選択式セグメント編集、禁止文字オプション、変更プレビューを一元管理する。
/// </summary>
public sealed partial class FilenameFormatDialogViewModel : ViewModelBase
{
    private const string EmptySegmentsSummaryPlaceholder = "（セグメントなし）";

    private readonly IFilenameFormatPresetService? _presetService;
    private readonly Func<string, bool>? _fileExists;
    private readonly IReadOnlyList<FilenameFormatTrackInput> _allTracks;
    private readonly IReadOnlyList<FilenameFormatTrackInput> _selectedTracks;
    private readonly Dictionary<string, CustomTagDefinition> _customDefinitionsByKey;
    private readonly Dictionary<string, string> _customTagLabelsByKey;

    private bool _isUpdatingPresets;
    private bool _isUpdatingSegments;
    private bool _isUpdatingTargetScope;

    [ObservableProperty]
    private FilenameFormatPreset? _selectedPreset;

    [ObservableProperty]
    private string _presetNameInput = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPresetValidationError))]
    private string _presetValidationError = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPresetStatusMessage))]
    private string _presetStatusMessage = string.Empty;

    [ObservableProperty]
    private FilenameStandardTagOption _selectedStandardTagOption = FilenameStandardTagKindExtensions.AllOptions[0];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCustomTagSegmentCommand))]
    private FilenameCustomTagOption? _selectedCustomTagOption;

    [ObservableProperty]
    private string _newLiteralText = " - ";

    [ObservableProperty]
    private bool _useSelectedTracks;

    [ObservableProperty]
    private bool _useAllTracks = true;

    [ObservableProperty]
    private InvalidFileNameCharOption _selectedInvalidCharOption = InvalidFileNameCharModeExtensions.AllOptions[0];

    [ObservableProperty]
    private string _patternSummaryText = string.Empty;

    [ObservableProperty]
    private string _previewSummaryText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    [NotifyPropertyChangedFor(nameof(ApplyButtonText))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private int _applicableCount;

    [ObservableProperty]
    private int _warningCount;

    [ObservableProperty]
    private int _unchangedCount;

    /// <summary>
    /// XAML デザインプレビュー用コンストラクタ。
    /// </summary>
    public FilenameFormatDialogViewModel()
        : this(CreateDesignTimeContext())
    {
    }

    public FilenameFormatDialogViewModel(
        FilenameFormatDialogContext context,
        IFilenameFormatPresetService? presetService = null,
        Func<string, bool>? fileExists = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        _presetService = presetService;
        _fileExists = fileExists;
        _allTracks = context.AllTracks ?? [];

        var selectedPathSet = new HashSet<string>(
            context.SelectedTrackPaths ?? [],
            StringComparer.OrdinalIgnoreCase);
        _selectedTracks = _allTracks
            .Where(t => selectedPathSet.Contains(t.OriginalFilePath))
            .ToList();

        _customDefinitionsByKey = new Dictionary<string, CustomTagDefinition>(StringComparer.OrdinalIgnoreCase);
        _customTagLabelsByKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var customOptions = new List<FilenameCustomTagOption>();

        if (context.CustomTagDefinitions is not null)
        {
            foreach (var def in context.CustomTagDefinitions)
            {
                if (string.IsNullOrWhiteSpace(def.Key) || _customDefinitionsByKey.ContainsKey(def.Key))
                {
                    continue;
                }

                _customDefinitionsByKey[def.Key] = def;
                _customTagLabelsByKey[def.Key] = def.DisplayLabel;
                customOptions.Add(new FilenameCustomTagOption(def.Key, def.Label));
            }
        }

        CustomTagOptions = customOptions;
        SelectedCustomTagOption = CustomTagOptions.FirstOrDefault();

        _isUpdatingTargetScope = true;
        try
        {
            var preferSelected = context.PreferSelectedTracks && _selectedTracks.Count > 0;
            UseSelectedTracks = preferSelected;
            UseAllTracks = !preferSelected;
        }
        finally
        {
            _isUpdatingTargetScope = false;
        }

        ApplyPresetCollection(
            FilenameFormatRules.CreateDefaultPresets(),
            selectedPresetId: FilenameFormatRules.DefaultTrackTitlePresetId,
            invalidCharMode: InvalidFileNameCharMode.ReplaceWithUnderscore);
    }

    public BulkObservableCollection<FilenameFormatPreset> Presets { get; } = new();

    public ObservableCollection<FilenameFormatSegmentItemViewModel> Segments { get; } = [];

    public BulkObservableCollection<FilenameFormatPreviewItem> PreviewItems { get; } = new();

    public IReadOnlyList<FilenameStandardTagOption> StandardTagOptions => FilenameStandardTagKindExtensions.AllOptions;

    public IReadOnlyList<FilenameCustomTagOption> CustomTagOptions { get; }

    public bool HasCustomTagOptions => CustomTagOptions.Count > 0;

    public IReadOnlyList<InvalidFileNameCharOption> InvalidCharOptions => InvalidFileNameCharModeExtensions.AllOptions;

    public bool CanSelectTargetSelectedTracks => _selectedTracks.Count > 0;

    public string SelectedTracksOptionText => $"選択中のトラック ({_selectedTracks.Count} 件)";

    public string AllTracksOptionText => $"すべてのトラック ({_allTracks.Count} 件)";

    public bool HasSegments => Segments.Count > 0;

    public bool HasPreviewItems => PreviewItems.Count > 0;

    public bool HasPresetValidationError => !string.IsNullOrEmpty(PresetValidationError);

    public bool HasPresetStatusMessage => !string.IsNullOrEmpty(PresetStatusMessage);

    public bool IsCurrentPresetModified => CheckIsCurrentPresetModified();

    public bool CanApply => HasSegments && ApplicableCount > 0;

    public string ApplyButtonText => ApplicableCount > 0
        ? $"適用 ({ApplicableCount} 件)"
        : "適用";

    private bool CanAddCustomTagSegment => SelectedCustomTagOption is not null;

    private bool CanSaveAsNewPreset => HasSegments && !string.IsNullOrWhiteSpace(PresetNameInput);

    private bool CanUpdateSelectedPreset =>
        SelectedPreset is not null && HasSegments && !string.IsNullOrWhiteSpace(PresetNameInput);

    private bool CanDeleteSelectedPreset => SelectedPreset is not null && Presets.Count > 1;

    public event Action<FilenameFormatDialogResult?>? CloseRequested;

    /// <summary>
    /// <see cref="IFilenameFormatPresetService"/> から保存済みプリセット設定を非同期で読み込み、UI状態へ反映する。
    /// </summary>
    public async Task LoadPresetsAsync(CancellationToken cancellationToken = default)
    {
        if (_presetService is null)
        {
            return;
        }

        var loadResult = await _presetService.LoadAsync(cancellationToken);
        ApplyPresetCollection(loadResult.Presets, loadResult.SelectedPresetId, loadResult.InvalidCharMode);

        if (loadResult.HasLoadError && !string.IsNullOrWhiteSpace(loadResult.ErrorMessage))
        {
            PresetValidationError = $"プリセット読み込み警告: {loadResult.ErrorMessage}";
        }
        else if (loadResult.SkippedPresetCount > 0)
        {
            PresetStatusMessage = $"不正なプリセット {loadResult.SkippedPresetCount} 件をスキップしました。";
        }
    }

    partial void OnSelectedPresetChanged(FilenameFormatPreset? value)
    {
        if (_isUpdatingPresets || value is null)
        {
            return;
        }

        PresetValidationError = string.Empty;
        PresetStatusMessage = string.Empty;
        PresetNameInput = value.Name;
        LoadSegmentsFromPreset(value);
        NotifyPresetCommandStates();
    }

    partial void OnPresetNameInputChanged(string value)
    {
        if (value is null)
        {
            PresetNameInput = string.Empty;
            return;
        }

        PresetValidationError = string.Empty;
        OnPropertyChanged(nameof(IsCurrentPresetModified));
        NotifyPresetCommandStates();
    }

    partial void OnUseSelectedTracksChanged(bool value)
    {
        if (_isUpdatingTargetScope)
        {
            return;
        }

        _isUpdatingTargetScope = true;
        try
        {
            if (value && !CanSelectTargetSelectedTracks)
            {
                UseSelectedTracks = false;
                UseAllTracks = true;
                return;
            }

            UseAllTracks = !value;
        }
        finally
        {
            _isUpdatingTargetScope = false;
        }

        RebuildPreviews();
    }

    partial void OnUseAllTracksChanged(bool value)
    {
        if (_isUpdatingTargetScope)
        {
            return;
        }

        _isUpdatingTargetScope = true;
        try
        {
            if (!value && !CanSelectTargetSelectedTracks)
            {
                UseAllTracks = true;
                return;
            }

            UseSelectedTracks = !value;
        }
        finally
        {
            _isUpdatingTargetScope = false;
        }

        RebuildPreviews();
    }

    partial void OnSelectedInvalidCharOptionChanged(InvalidFileNameCharOption value)
    {
        if (value is null)
        {
            SelectedInvalidCharOption = InvalidFileNameCharModeExtensions.AllOptions[0];
            return;
        }

        if (_isUpdatingPresets)
        {
            return;
        }

        RebuildPreviews();
    }

    [RelayCommand]
    private void AddStandardTagSegment()
    {
        var option = SelectedStandardTagOption ?? FilenameStandardTagKindExtensions.AllOptions[0];
        var segment = FilenameFormatSegment.ForStandardTag(option.Kind, option.DefaultZeroPadDigits);
        AppendSegmentItem(segment, isFocusRequested: false);
    }

    [RelayCommand(CanExecute = nameof(CanAddCustomTagSegment))]
    private void AddCustomTagSegment()
    {
        if (SelectedCustomTagOption is null)
        {
            return;
        }

        var segment = FilenameFormatSegment.ForCustomTag(SelectedCustomTagOption.Key);
        AppendSegmentItem(segment, isFocusRequested: false);
    }

    [RelayCommand]
    private void AddLiteralSegment()
    {
        var segment = FilenameFormatSegment.ForLiteral(NewLiteralText ?? string.Empty);
        AppendSegmentItem(segment, isFocusRequested: true);
    }

    [RelayCommand(CanExecute = nameof(HasSegments))]
    private void ClearSegments()
    {
        Segments.Clear();
        OnSegmentsEdited();
    }

    [RelayCommand(CanExecute = nameof(CanSaveAsNewPreset))]
    private async Task SaveAsNewPresetAsync()
    {
        PresetValidationError = string.Empty;
        PresetStatusMessage = string.Empty;

        var trimmedName = PresetNameInput.Trim();
        var nameError = FilenameFormatRules.ValidatePresetName(trimmedName, Presets.Select(p => p.Name));
        if (nameError is not null)
        {
            PresetValidationError = $"{nameError}（既存プリセットを更新する場合は「上書き保存」を使用してください）";
            return;
        }

        var segments = BuildCurrentSegments();
        if (segments.Count == 0)
        {
            PresetValidationError = "書式セグメントを 1 つ以上追加してください。";
            return;
        }

        var created = new FilenameFormatPreset(
            Id: Guid.NewGuid().ToString("N"),
            Name: trimmedName,
            Segments: segments);

        var updatedList = Presets.ToList();
        updatedList.Add(created);

        SetPresetsPreserveSelection(updatedList, created.Id);
        PresetNameInput = created.Name;
        OnPropertyChanged(nameof(IsCurrentPresetModified));
        NotifyPresetCommandStates();

        if (await PersistPresetsSafeAsync())
        {
            PresetStatusMessage = $"プリセット「{created.Name}」を新規保存しました。";
        }
    }

    [RelayCommand(CanExecute = nameof(CanUpdateSelectedPreset))]
    private async Task UpdateSelectedPresetAsync()
    {
        if (SelectedPreset is null)
        {
            return;
        }

        PresetValidationError = string.Empty;
        PresetStatusMessage = string.Empty;

        var currentId = SelectedPreset.Id;
        var trimmedName = PresetNameInput.Trim();
        var otherNames = Presets
            .Where(p => !string.Equals(p.Id, currentId, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Name);

        var nameError = FilenameFormatRules.ValidatePresetName(trimmedName, otherNames);
        if (nameError is not null)
        {
            PresetValidationError = nameError;
            return;
        }

        var segments = BuildCurrentSegments();
        if (segments.Count == 0)
        {
            PresetValidationError = "書式セグメントを 1 つ以上追加してください。";
            return;
        }

        var updatedPreset = new FilenameFormatPreset(currentId, trimmedName, segments);
        var updatedList = Presets
            .Select(p => string.Equals(p.Id, currentId, StringComparison.OrdinalIgnoreCase) ? updatedPreset : p)
            .ToList();

        SetPresetsPreserveSelection(updatedList, updatedPreset.Id);
        PresetNameInput = updatedPreset.Name;
        OnPropertyChanged(nameof(IsCurrentPresetModified));
        NotifyPresetCommandStates();

        if (await PersistPresetsSafeAsync())
        {
            PresetStatusMessage = $"プリセット「{updatedPreset.Name}」を上書き保存しました。";
        }
    }

    [RelayCommand(CanExecute = nameof(CanDeleteSelectedPreset))]
    private async Task DeleteSelectedPresetAsync()
    {
        if (SelectedPreset is null || Presets.Count <= 1)
        {
            return;
        }

        PresetValidationError = string.Empty;
        PresetStatusMessage = string.Empty;

        var deletingPreset = SelectedPreset;
        var currentIndex = Presets.IndexOf(deletingPreset);
        var updatedList = Presets
            .Where(p => !string.Equals(p.Id, deletingPreset.Id, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var nextIndex = Math.Clamp(currentIndex, 0, updatedList.Count - 1);
        var nextPreset = updatedList[nextIndex];

        SetPresetsPreserveSelection(updatedList, nextPreset.Id);
        PresetNameInput = nextPreset.Name;
        LoadSegmentsFromPreset(nextPreset);
        NotifyPresetCommandStates();

        if (await PersistPresetsSafeAsync())
        {
            PresetStatusMessage = $"プリセット「{deletingPreset.Name}」を削除しました。";
        }
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        RebuildPreviews();
        if (!CanApply)
        {
            return;
        }

        await PersistPresetsSafeAsync(suppressErrorDisplay: true);

        var replacements = PreviewItems
            .Where(item => item.CanApply)
            .Select(item => new FilenameFormatReplacementEntry(item.OriginalFilePath, item.AfterFileName))
            .ToList();

        var result = new FilenameFormatDialogResult(
            Replacements: replacements,
            SkippedWarningCount: WarningCount,
            UnchangedCount: UnchangedCount);

        CloseRequested?.Invoke(result);
    }

    [RelayCommand]
    private void Cancel()
    {
        CloseRequested?.Invoke(null);
    }

    public IReadOnlyList<FilenameFormatSegment> BuildCurrentSegments()
    {
        return Segments.Select(s => s.ToModel()).ToList();
    }

    private void ApplyPresetCollection(
        IReadOnlyList<FilenameFormatPreset> presets,
        string? selectedPresetId,
        InvalidFileNameCharMode invalidCharMode)
    {
        var effectivePresets = presets.Count > 0
            ? presets
            : FilenameFormatRules.CreateDefaultPresets();

        var targetPreset = effectivePresets.FirstOrDefault(
                               p => string.Equals(p.Id, selectedPresetId, StringComparison.OrdinalIgnoreCase))
                           ?? effectivePresets[0];

        var invalidOption = InvalidFileNameCharModeExtensions.AllOptions
                                .FirstOrDefault(o => o.Mode == invalidCharMode)
                            ?? InvalidFileNameCharModeExtensions.AllOptions[0];

        _isUpdatingPresets = true;
        try
        {
            Presets.ReplaceAll(effectivePresets);
            SelectedPreset = targetPreset;
            OnPropertyChanged(nameof(SelectedPreset));
            SelectedInvalidCharOption = invalidOption;
            PresetNameInput = targetPreset.Name;
            PresetValidationError = string.Empty;
            PresetStatusMessage = string.Empty;
        }
        finally
        {
            _isUpdatingPresets = false;
        }

        LoadSegmentsFromPreset(targetPreset);
        NotifyPresetCommandStates();
    }

    private void SetPresetsPreserveSelection(List<FilenameFormatPreset> updatedPresets, string selectedId)
    {
        var nextSelected = updatedPresets.First(
            p => string.Equals(p.Id, selectedId, StringComparison.OrdinalIgnoreCase));

        _isUpdatingPresets = true;
        try
        {
            Presets.ReplaceAll(updatedPresets);
            SelectedPreset = nextSelected;
            OnPropertyChanged(nameof(SelectedPreset));
        }
        finally
        {
            _isUpdatingPresets = false;
        }
    }

    private void LoadSegmentsFromPreset(FilenameFormatPreset preset)
    {
        _isUpdatingSegments = true;
        try
        {
            Segments.Clear();
            foreach (var segment in preset.Segments)
            {
                Segments.Add(CreateSegmentItem(segment, isFocusRequested: false));
            }

            UpdateSegmentMoveStates();
        }
        finally
        {
            _isUpdatingSegments = false;
        }

        OnSegmentsEdited();
    }

    private void AppendSegmentItem(FilenameFormatSegment segment, bool isFocusRequested)
    {
        var item = CreateSegmentItem(segment, isFocusRequested);
        Segments.Add(item);
        UpdateSegmentMoveStates();
        OnSegmentsEdited();
    }

    private FilenameFormatSegmentItemViewModel CreateSegmentItem(
        FilenameFormatSegment segment,
        bool isFocusRequested)
    {
        return new FilenameFormatSegmentItemViewModel(
            segment,
            _customDefinitionsByKey,
            onChanged: OnSegmentsEdited,
            onMoveLeft: MoveSegmentLeft,
            onMoveRight: MoveSegmentRight,
            onRemove: RemoveSegment,
            isFocusRequested: isFocusRequested);
    }

    private void MoveSegmentLeft(FilenameFormatSegmentItemViewModel item)
    {
        var index = Segments.IndexOf(item);
        if (index <= 0)
        {
            return;
        }

        Segments.Move(index, index - 1);
        UpdateSegmentMoveStates();
        OnSegmentsEdited();
    }

    private void MoveSegmentRight(FilenameFormatSegmentItemViewModel item)
    {
        var index = Segments.IndexOf(item);
        if (index < 0 || index >= Segments.Count - 1)
        {
            return;
        }

        Segments.Move(index, index + 1);
        UpdateSegmentMoveStates();
        OnSegmentsEdited();
    }

    private void RemoveSegment(FilenameFormatSegmentItemViewModel item)
    {
        if (!Segments.Remove(item))
        {
            return;
        }

        UpdateSegmentMoveStates();
        OnSegmentsEdited();
    }

    private void UpdateSegmentMoveStates()
    {
        for (var i = 0; i < Segments.Count; i++)
        {
            Segments[i].CanMoveLeft = i > 0;
            Segments[i].CanMoveRight = i < Segments.Count - 1;
        }
    }

    private void OnSegmentsEdited()
    {
        if (_isUpdatingSegments)
        {
            return;
        }

        PresetValidationError = string.Empty;
        OnPropertyChanged(nameof(HasSegments));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(IsCurrentPresetModified));
        ClearSegmentsCommand.NotifyCanExecuteChanged();
        ApplyCommand.NotifyCanExecuteChanged();
        NotifyPresetCommandStates();

        RebuildPreviews();
    }

    private void RebuildPreviews()
    {
        var segments = BuildCurrentSegments();
        PatternSummaryText = segments.Count > 0
            ? FilenameFormatEvaluator.FormatPatternSummary(segments, _customTagLabelsByKey)
            : EmptySegmentsSummaryPlaceholder;

        if (segments.Count == 0)
        {
            PreviewItems.Clear();
            OnPropertyChanged(nameof(HasPreviewItems));
            ApplicableCount = 0;
            WarningCount = 0;
            UnchangedCount = 0;
            PreviewSummaryText = "書式セグメントを 1 つ以上追加してください";
            return;
        }

        var targetTracks = UseSelectedTracks && _selectedTracks.Count > 0
            ? _selectedTracks
            : _allTracks;

        var mode = SelectedInvalidCharOption?.Mode ?? InvalidFileNameCharMode.ReplaceWithUnderscore;
        var builtItems = FilenameFormatEvaluator.BuildPreviews(
            segments,
            mode,
            targetTracks,
            _allTracks,
            _fileExists);

        var applicable = 0;
        var warnings = 0;
        var unchanged = 0;

        foreach (var item in builtItems)
        {
            if (item.HasWarning)
            {
                warnings++;
            }
            else if (item.IsChanged)
            {
                applicable++;
            }
            else
            {
                unchanged++;
            }
        }

        PreviewItems.ReplaceAll(builtItems);
        OnPropertyChanged(nameof(HasPreviewItems));

        WarningCount = warnings;
        UnchangedCount = unchanged;
        ApplicableCount = applicable;

        if (builtItems.Count == 0)
        {
            PreviewSummaryText = "対象のトラックがありません";
        }
        else if (applicable == 0 && warnings == 0)
        {
            PreviewSummaryText = $"変更なし（全 {unchanged} 件が既に書式と一致しています）";
        }
        else if (warnings > 0)
        {
            PreviewSummaryText = $"置換可: {applicable} 件 / 変更なし: {unchanged} 件（警告 {warnings} 件はスキップされます）";
        }
        else
        {
            PreviewSummaryText = $"置換可: {applicable} 件 / 変更なし: {unchanged} 件";
        }
    }

    private bool CheckIsCurrentPresetModified()
    {
        if (SelectedPreset is null)
        {
            return false;
        }

        if (!string.Equals(SelectedPreset.Name, PresetNameInput.Trim(), StringComparison.Ordinal))
        {
            return true;
        }

        var current = BuildCurrentSegments();
        if (current.Count != SelectedPreset.Segments.Count)
        {
            return true;
        }

        for (var i = 0; i < current.Count; i++)
        {
            if (current[i] != SelectedPreset.Segments[i])
            {
                return true;
            }
        }

        return false;
    }

    private void NotifyPresetCommandStates()
    {
        SaveAsNewPresetCommand.NotifyCanExecuteChanged();
        UpdateSelectedPresetCommand.NotifyCanExecuteChanged();
        DeleteSelectedPresetCommand.NotifyCanExecuteChanged();
    }

    private async Task<bool> PersistPresetsSafeAsync(bool suppressErrorDisplay = false)
    {
        if (_presetService is null)
        {
            return true;
        }

        try
        {
            await _presetService.SaveAsync(
                Presets.ToList(),
                SelectedPreset?.Id,
                SelectedInvalidCharOption.Mode);
            return true;
        }
        catch (Exception ex)
        {
            if (!suppressErrorDisplay)
            {
                PresetValidationError = $"プリセット保存エラー: {ex.Message}";
            }

            return false;
        }
    }

    private static FilenameFormatDialogContext CreateDesignTimeContext()
    {
        var tracks = new List<FilenameFormatTrackInput>
        {
            new()
            {
                OriginalFilePath = @"C:\Music\Album\Track01.flac",
                DirectoryPath = @"C:\Music\Album",
                CurrentFileName = "Track01.flac",
                Title = "Morning Light",
                Artist = "Sample Artist",
                Album = "Sample Album",
                AlbumArtist = "Sample Artist",
                Year = 2026,
                TrackNumber = 1,
                TrackCount = 12,
                DiscNumber = 1,
                DiscCount = 1,
                Genre = "Electronic",
                CustomTags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["LYRICIST"] = "Sample Writer"
                }
            },
            new()
            {
                OriginalFilePath = @"C:\Music\Album\Track02.flac",
                DirectoryPath = @"C:\Music\Album",
                CurrentFileName = "Track02.flac",
                Title = "What? / Night",
                Artist = "Sample Artist",
                Album = "Sample Album",
                AlbumArtist = "Sample Artist",
                Year = 2026,
                TrackNumber = 2,
                TrackCount = 12,
                DiscNumber = 1,
                DiscCount = 1,
                Genre = "Electronic"
            }
        };

        return new FilenameFormatDialogContext(
            AllTracks: tracks,
            SelectedTrackPaths: [tracks[0].OriginalFilePath],
            PreferSelectedTracks: false,
            CustomTagDefinitions:
            [
                new CustomTagDefinition("LYRICIST", "作詞者", IsVisible: true),
                new CustomTagDefinition("CATALOGNUMBER", "規格品番", IsVisible: true)
            ]);
    }
}
