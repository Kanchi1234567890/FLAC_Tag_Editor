using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FLAC_Tag_Editor.Models;

namespace FLAC_Tag_Editor.ViewModels;

/// <summary>
/// 複数選択一括タグ編集における 1 項目の編集状態。
/// </summary>
public enum BulkTagEditState
{
    /// <summary>未変更（適用時に各トラックの既存値をそのまま維持）。</summary>
    Unchanged = 0,

    /// <summary>新しい値で選択全トラックを上書きする状態。</summary>
    Modified,

    /// <summary>選択全トラックの値を明示的に空（数値は 0）へクリアする状態。</summary>
    Cleared
}

/// <summary>
/// 一括編集フィールドの値種別・正規化モード。
/// </summary>
public enum BulkTagValueMode
{
    SingleLineText = 0,
    MultiLineText,
    UnsignedNumeric,
    StandardMultiValueText,
    CustomMultiValueText
}

/// <summary>
/// 複数行選択時の右ペイン一括タグ編集における 1 項目分の状態管理 ViewModel。
/// </summary>
public sealed partial class BulkTagFieldViewModel : ViewModelBase
{
    public const string FullMixedPlaceholder = "<複数の値>";
    public const string CompactMixedPlaceholder = "<複数>";
    public const string FullClearedPlaceholder = "<空にクリア>";
    public const string CompactClearedPlaceholder = "<クリア>";

    private const string ModifiedBadge = "● 変更";
    private const string ClearedBadge = "● クリア";
    private const string ClearedToolTip = "適用時に選択中すべてのトラックでこの項目を空にクリアします";
    private const string ModifiedToolTip = "適用時に選択中すべてのトラックへこの値を上書きします";
    private const string MixedUnchangedToolTip = "選択中のトラック間で値が異なります（未変更のまま適用すると各トラックの元の値を維持します）";

    private readonly Func<TrackItemViewModel, string> _readValue;
    private readonly Func<TrackItemViewModel, string, bool> _applyValue;
    private readonly Action _onStateChanged;
    private readonly Func<bool>? _isVisible;
    private readonly string _defaultPlaceholder;
    private readonly bool _isCompact;

    private CustomTagDefinitionViewModel? _definition;
    private bool _hasMixedValues;
    private string _initialCommonValue = string.Empty;
    private BulkTagEditState _state = BulkTagEditState.Unchanged;
    private bool _isUpdating;

    [ObservableProperty]
    private string _text = string.Empty;

    public BulkTagFieldViewModel(
        string id,
        BulkTagValueMode valueMode,
        Func<TrackItemViewModel, string> readValue,
        Func<TrackItemViewModel, string, bool> applyValue,
        Action onStateChanged,
        IRelayCommand applyAllCommand,
        Func<bool>? isVisible = null,
        CustomTagDefinitionViewModel? definition = null,
        string defaultPlaceholder = "",
        bool isCompact = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        _readValue = readValue ?? throw new ArgumentNullException(nameof(readValue));
        _applyValue = applyValue ?? throw new ArgumentNullException(nameof(applyValue));
        _onStateChanged = onStateChanged ?? throw new ArgumentNullException(nameof(onStateChanged));
        ApplyCommand = applyAllCommand ?? throw new ArgumentNullException(nameof(applyAllCommand));

        Id = id;
        ValueMode = valueMode;
        _isVisible = isVisible;
        _definition = definition;
        _defaultPlaceholder = defaultPlaceholder ?? string.Empty;
        _isCompact = isCompact;
    }

    /// <summary>
    /// フィールド識別子（例: <c>"Artist"</c>, <c>"Custom:LABEL"</c>）。
    /// </summary>
    public string Id { get; }

    /// <summary>
    /// 値の正規化・複数値判定モード。
    /// </summary>
    public BulkTagValueMode ValueMode { get; }

    /// <summary>
    /// 定義済み独自タグフィールドの場合に対応する定義 ViewModel（標準タグは null）。
    /// </summary>
    public CustomTagDefinitionViewModel? Definition => _definition;

    /// <summary>
    /// 単一行入力欄（独自タグ DataTemplate 内を含む）からの Enter 適用用コマンド。
    /// </summary>
    public IRelayCommand ApplyCommand { get; }

    /// <summary>
    /// 現在の編集状態（未変更／変更／明示クリア）。
    /// </summary>
    public BulkTagEditState State => _state;

    /// <summary>
    /// 選択中トラック間で初期値が不一致かどうか。
    /// </summary>
    public bool HasMixedValues => _hasMixedValues;

    /// <summary>
    /// 全選択トラックで一致していた初期値（不一致時は空文字）。
    /// </summary>
    public string InitialCommonValue => _initialCommonValue;

    /// <summary>
    /// この項目が現在表示状態かどうか（非表示項目は一括適用対象から除外）。
    /// </summary>
    public bool IsEffectivelyVisible => _isVisible?.Invoke() ?? (_definition?.IsVisible ?? true);

    public bool IsUnchanged => _state == BulkTagEditState.Unchanged;

    public bool IsModified => _state == BulkTagEditState.Modified;

    public bool IsCleared => _state == BulkTagEditState.Cleared;

    /// <summary>
    /// 未適用の変更またはクリア指定があるかどうか。
    /// </summary>
    public bool HasPendingChange => _state != BulkTagEditState.Unchanged && IsEffectivelyVisible;

    /// <summary>
    /// 入力欄が空のときに表示するプレースホルダー文字列。
    /// </summary>
    public string PlaceholderText
    {
        get
        {
            if (_state == BulkTagEditState.Cleared)
            {
                return _isCompact ? CompactClearedPlaceholder : FullClearedPlaceholder;
            }

            if (_state == BulkTagEditState.Unchanged && _hasMixedValues)
            {
                return _isCompact ? CompactMixedPlaceholder : FullMixedPlaceholder;
            }

            return _defaultPlaceholder;
        }
    }

    /// <summary>
    /// フィールドラベル横に表示する変更・クリア状態バッジ文字列。
    /// </summary>
    public string StateBadgeText => _state switch
    {
        BulkTagEditState.Modified => ModifiedBadge,
        BulkTagEditState.Cleared => ClearedBadge,
        _ => string.Empty
    };

    /// <summary>
    /// 入力欄の補足ツールチップ（通常一致時は null）。
    /// </summary>
    public string? FieldToolTipText
    {
        get
        {
            if (_state == BulkTagEditState.Cleared)
            {
                return ClearedToolTip;
            }

            if (_state == BulkTagEditState.Modified)
            {
                return ModifiedToolTip;
            }

            if (_state == BulkTagEditState.Unchanged && _hasMixedValues)
            {
                return MixedUnchangedToolTip;
            }

            return null;
        }
    }

    /// <summary>
    /// 複数値対応項目において、現在の入力値を展開した際の件数。
    /// </summary>
    public int MultiValueCount
    {
        get
        {
            if (_state == BulkTagEditState.Cleared)
            {
                return 0;
            }

            return ValueMode switch
            {
                BulkTagValueMode.StandardMultiValueText => MultiValueTagRules.CountStandardValues(Text),
                BulkTagValueMode.CustomMultiValueText => CountCustomValues(Text),
                _ => 0
            };
        }
    }

    public bool HasMultipleValues => MultiValueCount > 1;

    public string MultiValueBadgeText => MultiValueTagRules.FormatBadgeText(MultiValueCount);

    public bool CanClear =>
        _state != BulkTagEditState.Cleared
        && (_hasMixedValues || !string.IsNullOrEmpty(_initialCommonValue));

    public bool CanReset => _state != BulkTagEditState.Unchanged;

    /// <summary>
    /// インライン「×（空にクリア）」ボタンを表示するかどうか（未変更かつクリア意味がある場合のみ）。
    /// </summary>
    public bool ShowClearButton => _state == BulkTagEditState.Unchanged && CanClear;

    /// <summary>
    /// インライン「↺（元に戻す）」ボタンを表示するかどうか（変更またはクリア指定時のみ）。
    /// </summary>
    public bool ShowResetButton => _state != BulkTagEditState.Unchanged;

    /// <summary>
    /// この項目を明示クリア状態（適用時に選択全トラックの値を消去）へ切り替える。
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanClear))]
    private void Clear()
    {
        _isUpdating = true;
        try
        {
            Text = string.Empty;
            _state = BulkTagEditState.Cleared;
        }
        finally
        {
            _isUpdating = false;
        }

        NotifyFieldStateChanged();
        _onStateChanged();
    }

    /// <summary>
    /// 未適用の編集・クリア指定を取り消し、選択中トラックの元の状態（共通値または &lt;複数の値&gt;）へ戻す。
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanReset))]
    private void Reset()
    {
        ResetDraftSilently();
        NotifyFieldStateChanged();
        _onStateChanged();
    }

    partial void OnTextChanged(string value)
    {
        if (_isUpdating)
        {
            return;
        }

        var raw = value ?? string.Empty;
        var sanitized = SanitizeInput(raw);

        _isUpdating = true;
        try
        {
            if (value is null || !string.Equals(sanitized, raw, StringComparison.Ordinal))
            {
                Text = sanitized;
            }

            _state = EvaluateStateFromText(sanitized);
        }
        finally
        {
            _isUpdating = false;
        }

        NotifyFieldStateChanged();
        _onStateChanged();
    }

    /// <summary>
    /// 共有独自タグ定義の更新時に参照を差し替える。
    /// </summary>
    internal void UpdateDefinition(CustomTagDefinitionViewModel definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!ReferenceEquals(_definition, definition))
        {
            _definition = definition;
            OnPropertyChanged(nameof(Definition));
        }

        NotifyFieldStateChanged();
    }

    /// <summary>
    /// 非表示化された項目に未適用ドラフトが残っている場合、安全のため未変更へ戻す。
    /// </summary>
    internal bool ResetIfHidden()
    {
        if (IsEffectivelyVisible || _state == BulkTagEditState.Unchanged)
        {
            return false;
        }

        ResetDraftSilently();
        NotifyFieldStateChanged();
        return true;
    }

    /// <summary>
    /// 選択中トラック一覧から初期値（一致値／不一致）を集計して反映する。
    /// </summary>
    internal void LoadFromTracks(IReadOnlyList<TrackItemViewModel> selectedTracks, bool resetDraft)
    {
        if (selectedTracks.Count == 0)
        {
            _hasMixedValues = false;
            _initialCommonValue = string.Empty;
            ResetDraftSilently();
            NotifyFieldStateChanged();
            return;
        }

        var firstValue = NormalizeForComparison(_readValue(selectedTracks[0]));
        var hasMixed = false;
        for (var i = 1; i < selectedTracks.Count; i++)
        {
            var current = NormalizeForComparison(_readValue(selectedTracks[i]));
            if (!string.Equals(current, firstValue, StringComparison.Ordinal))
            {
                hasMixed = true;
                break;
            }
        }

        _hasMixedValues = hasMixed;
        _initialCommonValue = hasMixed ? string.Empty : firstValue;

        if (resetDraft || _state == BulkTagEditState.Unchanged || !IsEffectivelyVisible)
        {
            ResetDraftSilently();
        }
        else if (_state == BulkTagEditState.Cleared)
        {
            if (!_hasMixedValues && string.IsNullOrEmpty(_initialCommonValue))
            {
                _state = BulkTagEditState.Unchanged;
            }
        }
        else if (_state == BulkTagEditState.Modified)
        {
            if (!_hasMixedValues && IsEquivalentToBaseline(Text, _initialCommonValue))
            {
                ResetDraftSilently();
            }
        }

        NotifyFieldStateChanged();
    }

    /// <summary>
    /// 現在の未適用変更を 1 トラックへ適用する（未変更時は何もしない）。
    /// </summary>
    internal bool ApplyToTrack(TrackItemViewModel track)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (!HasPendingChange)
        {
            return false;
        }

        var targetValue = _state == BulkTagEditState.Cleared
            ? string.Empty
            : GetNormalizedApplyValue();

        return _applyValue(track, targetValue);
    }

    internal void ResetDraftInternal()
    {
        if (_state == BulkTagEditState.Unchanged && string.Equals(Text, _initialCommonValue, StringComparison.Ordinal))
        {
            return;
        }

        ResetDraftSilently();
        NotifyFieldStateChanged();
    }

    private void ResetDraftSilently()
    {
        _isUpdating = true;
        try
        {
            Text = _initialCommonValue;
            _state = BulkTagEditState.Unchanged;
        }
        finally
        {
            _isUpdating = false;
        }
    }

    private BulkTagEditState EvaluateStateFromText(string sanitizedText)
    {
        if (_hasMixedValues)
        {
            return sanitizedText.Length == 0
                ? BulkTagEditState.Unchanged
                : BulkTagEditState.Modified;
        }

        if (IsEquivalentToBaseline(sanitizedText, _initialCommonValue))
        {
            return BulkTagEditState.Unchanged;
        }

        return sanitizedText.Length == 0
            ? BulkTagEditState.Cleared
            : BulkTagEditState.Modified;
    }

    private bool IsEquivalentToBaseline(string currentText, string baselineValue)
    {
        if (ValueMode == BulkTagValueMode.UnsignedNumeric)
        {
            return ParseUIntOrZero(currentText) == ParseUIntOrZero(baselineValue);
        }

        return string.Equals(currentText, baselineValue, StringComparison.Ordinal);
    }

    private string NormalizeForComparison(string? rawValue)
    {
        var text = rawValue ?? string.Empty;
        return ValueMode switch
        {
            BulkTagValueMode.UnsignedNumeric => FormatUIntOrEmpty(ParseUIntOrZero(text)),
            BulkTagValueMode.MultiLineText => text,
            _ => NormalizeSingleLineText(text)
        };
    }

    private string SanitizeInput(string rawValue)
    {
        return ValueMode switch
        {
            BulkTagValueMode.UnsignedNumeric => SanitizeNumericText(rawValue, out _),
            BulkTagValueMode.MultiLineText => rawValue,
            _ => NormalizeSingleLineText(rawValue)
        };
    }

    private string GetNormalizedApplyValue()
    {
        return ValueMode switch
        {
            BulkTagValueMode.UnsignedNumeric => FormatUIntOrEmpty(ParseUIntOrZero(Text)),
            BulkTagValueMode.MultiLineText => Text ?? string.Empty,
            _ => NormalizeSingleLineText(Text ?? string.Empty)
        };
    }

    private void NotifyFieldStateChanged()
    {
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(HasMixedValues));
        OnPropertyChanged(nameof(InitialCommonValue));
        OnPropertyChanged(nameof(IsEffectivelyVisible));
        OnPropertyChanged(nameof(IsUnchanged));
        OnPropertyChanged(nameof(IsModified));
        OnPropertyChanged(nameof(IsCleared));
        OnPropertyChanged(nameof(HasPendingChange));
        OnPropertyChanged(nameof(PlaceholderText));
        OnPropertyChanged(nameof(StateBadgeText));
        OnPropertyChanged(nameof(FieldToolTipText));
        OnPropertyChanged(nameof(MultiValueCount));
        OnPropertyChanged(nameof(HasMultipleValues));
        OnPropertyChanged(nameof(MultiValueBadgeText));
        OnPropertyChanged(nameof(CanClear));
        OnPropertyChanged(nameof(CanReset));
        OnPropertyChanged(nameof(ShowClearButton));
        OnPropertyChanged(nameof(ShowResetButton));
        ClearCommand.NotifyCanExecuteChanged();
        ResetCommand.NotifyCanExecuteChanged();
    }

    internal static uint ParseUIntOrZero(string? text)
    {
        SanitizeNumericText(text, out var parsed);
        return parsed;
    }

    internal static string FormatUIntOrEmpty(uint value)
    {
        return value > 0 ? value.ToString(CultureInfo.InvariantCulture) : string.Empty;
    }

    internal static string NormalizeSingleLineText(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value
            .Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace('\n', ' ')
            .Replace('\r', ' ');
    }

    private static string SanitizeNumericText(string? input, out uint parsed)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            parsed = 0;
            return string.Empty;
        }

        var digits = new string(input.Where(char.IsAsciiDigit).ToArray());
        if (digits.Length == 0)
        {
            parsed = 0;
            return string.Empty;
        }

        if (uint.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out parsed))
        {
            return digits;
        }

        parsed = uint.MaxValue;
        return uint.MaxValue.ToString(CultureInfo.InvariantCulture);
    }

    private static int CountCustomValues(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        if (text.Contains(MultiValueTagRules.Separator, StringComparison.Ordinal))
        {
            return MultiValueTagRules.SplitSeparatedParts(text).Length;
        }

        return 1;
    }
}
