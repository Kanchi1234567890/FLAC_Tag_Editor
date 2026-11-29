using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using FLAC_Tag_Editor.Models;

namespace FLAC_Tag_Editor.ViewModels;

public sealed partial class TrackItemViewModel
{
    private const string CustomTagColumnPropertyPrefix = "CustomTagColumn:";

    /// <summary>
    /// 独自タグ（定義済み／未登録）の値が編集・削除された際に通知する仮想プロパティ名。
    /// </summary>
    public const string CustomTagsChangedPropertyName = "CustomTags";

    /// <summary>
    /// 独自タグ（定義済み／未登録）の値が編集・削除された際に変更対象キーを通知するイベント。
    /// </summary>
    public event EventHandler<string>? CustomTagValueChanged;

    /// <summary>
    /// 左ペイン DataGrid の動的独自タグ列バインディングが購読する仮想プロパティ名を生成する。
    /// </summary>
    public static string GetCustomTagColumnPropertyName(string? customTagKey)
    {
        var trimmed = customTagKey?.Trim() ?? string.Empty;
        return trimmed.Length > 0
            ? CustomTagColumnPropertyPrefix + trimmed.ToUpperInvariant()
            : CustomTagsChangedPropertyName;
    }

    /// <summary>
    /// 独自タグ定義カタログに基づく編集フィールド一覧（全トラック共通）。
    /// </summary>
    public ObservableCollection<CustomTagFieldViewModel> DefinedCustomTags { get; } = new();

    /// <summary>
    /// 定義カタログに含まれない未登録の独自タグ一覧（このトラックに存在するもの）。
    /// </summary>
    public ObservableCollection<CustomTagItemViewModel> UnregisteredCustomTags { get; } = new();

    public bool HasUnregisteredCustomTags => UnregisteredCustomTags.Count > 0;

    /// <summary>
    /// ReplayGain 関連タグ（<c>REPLAYGAIN_*</c>）を 1 件以上保持しているかどうか。
    /// </summary>
    public bool HasReplayGainTags =>
        DefinedCustomTags.Any(f => ReplayGainTagKeys.IsReplayGainKey(f.Key) && !string.IsNullOrEmpty(f.Value))
        || UnregisteredCustomTags.Any(u => ReplayGainTagKeys.IsReplayGainKey(u.Key));

    /// <summary>
    /// 独自タグ定義カタログが変更された際に、現在の未保存編集内容を保持したまま定義済み／未登録リストを再構築する。
    /// </summary>
    public void RefreshCustomTagDefinitions()
    {
        if (_disposed)
        {
            return;
        }

        var previousDefinedKeys = DefinedCustomTags
            .Select(f => f.Key)
            .ToList();
        var currentEntries = FlattenCurrentCustomTags();

        _isUpdatingFields = true;
        try
        {
            PartitionCustomTags(currentEntries);
        }
        finally
        {
            _isUpdatingFields = false;
        }

        OnPropertyChanged(nameof(HasUnregisteredCustomTags));
        NotifyDefinedCustomTagColumnsChanged(previousDefinedKeys);
        RecalculateDirtyState();
    }

    /// <summary>
    /// 指定キーの定義済み独自タグ値を取得する（左ペイン DataGrid 動的列バインディングおよびソート用）。
    /// </summary>
    public string GetCustomTagValue(string? customTagKey)
    {
        if (_disposed || string.IsNullOrWhiteSpace(customTagKey))
        {
            return string.Empty;
        }

        var trimmedKey = customTagKey.Trim();
        foreach (var field in DefinedCustomTags)
        {
            if (string.Equals(field.Key, trimmedKey, StringComparison.OrdinalIgnoreCase))
            {
                return field.Value;
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// 指定キーの定義済み独自タグ値を設定する（左ペイン DataGrid 動的列のインライン編集・TSV 貼り付け用）。
    /// </summary>
    public bool SetCustomTagValue(string? customTagKey, string? value)
    {
        if (_disposed || string.IsNullOrWhiteSpace(customTagKey))
        {
            return false;
        }

        var trimmedKey = customTagKey.Trim();
        foreach (var field in DefinedCustomTags)
        {
            if (string.Equals(field.Key, trimmedKey, StringComparison.OrdinalIgnoreCase))
            {
                var nextValue = value ?? string.Empty;
                if (!string.Equals(field.Value, nextValue, StringComparison.Ordinal))
                {
                    field.Value = nextValue;
                }

                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// このトラックに保持されているすべての ReplayGain 関連タグ（<c>REPLAYGAIN_*</c>）をクリアする（未保存状態となる）。
    /// 定義済み独自タグは値を空欄化し、未登録の独自タグは項目ごと削除する。
    /// </summary>
    public bool ClearReplayGainTags()
    {
        if (_disposed)
        {
            return false;
        }

        var changed = false;
        foreach (var field in DefinedCustomTags)
        {
            if (ReplayGainTagKeys.IsReplayGainKey(field.Key) && !string.IsNullOrEmpty(field.Value))
            {
                field.Value = string.Empty;
                changed = true;
            }
        }

        var removedKeys = new List<string>();
        for (var i = UnregisteredCustomTags.Count - 1; i >= 0; i--)
        {
            var item = UnregisteredCustomTags[i];
            if (ReplayGainTagKeys.IsReplayGainKey(item.Key))
            {
                removedKeys.Add(item.Key);
                UnregisteredCustomTags.RemoveAt(i);
                changed = true;
            }
        }

        if (removedKeys.Count > 0)
        {
            OnPropertyChanged(nameof(HasUnregisteredCustomTags));
            foreach (var key in removedKeys)
            {
                NotifyCustomTagChanged(key);
            }
        }

        return changed;
    }

    /// <summary>
    /// ReplayGain 計算結果を Vorbis Comment 独自タグ（定義済み／未登録）へ反映する（未保存状態となる）。
    /// </summary>
    public bool ApplyReplayGain(ReplayGainTrackResult result)
    {
        if (_disposed || result is null || !result.Succeeded)
        {
            return false;
        }

        var changed = false;
        if (result.TrackGainDb.HasValue)
        {
            changed |= SetOrUpdateCustomTag(
                ReplayGainTagKeys.TrackGain,
                ReplayGainTagKeys.FormatGain(result.TrackGainDb.Value));
        }

        if (result.TrackPeak.HasValue)
        {
            changed |= SetOrUpdateCustomTag(
                ReplayGainTagKeys.TrackPeak,
                ReplayGainTagKeys.FormatPeak(result.TrackPeak.Value));
        }

        if (result.AlbumGainDb.HasValue)
        {
            changed |= SetOrUpdateCustomTag(
                ReplayGainTagKeys.AlbumGain,
                ReplayGainTagKeys.FormatGain(result.AlbumGainDb.Value));
        }

        if (result.AlbumPeak.HasValue)
        {
            changed |= SetOrUpdateCustomTag(
                ReplayGainTagKeys.AlbumPeak,
                ReplayGainTagKeys.FormatPeak(result.AlbumPeak.Value));
        }

        return changed;
    }

    /// <summary>
    /// 独自タグ（定義済みまたは未登録）の値を設定・更新する。
    /// 定義カタログに存在するキーは定義フィールドを更新し、未登録キーは既存の未登録タグを更新（重複統合）または新規追加する。
    /// </summary>
    public bool SetOrUpdateCustomTag(string key, string value)
    {
        if (_disposed || string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var trimmedKey = key.Trim();
        var nextValue = value ?? string.Empty;

        foreach (var field in DefinedCustomTags)
        {
            if (string.Equals(field.Key, trimmedKey, StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(field.Value, nextValue, StringComparison.Ordinal))
                {
                    return false;
                }

                field.Value = nextValue;
                return true;
            }
        }

        CustomTagItemViewModel? matchedItem = null;
        var removedDuplicate = false;
        for (var i = 0; i < UnregisteredCustomTags.Count; i++)
        {
            var item = UnregisteredCustomTags[i];
            if (!string.Equals(item.Key?.Trim(), trimmedKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (matchedItem is null)
            {
                matchedItem = item;
            }
            else
            {
                UnregisteredCustomTags.RemoveAt(i);
                i--;
                removedDuplicate = true;
            }
        }

        if (matchedItem is not null)
        {
            var valueChanged = !string.Equals(matchedItem.Value, nextValue, StringComparison.Ordinal)
                               || !string.Equals(matchedItem.Key, trimmedKey, StringComparison.Ordinal);
            if (!valueChanged && !removedDuplicate)
            {
                return false;
            }

            _isUpdatingFields = true;
            try
            {
                matchedItem.Key = trimmedKey;
                matchedItem.Value = nextValue;
            }
            finally
            {
                _isUpdatingFields = false;
            }

            OnPropertyChanged(nameof(HasUnregisteredCustomTags));
            NotifyCustomTagChanged(trimmedKey);
            return true;
        }

        CustomTagItemViewModel? created = null;
        created = new CustomTagItemViewModel(
            trimmedKey,
            nextValue,
            () => NotifyCustomTagChanged(created?.Key),
            RemoveUnregisteredCustomTag,
            RegisterUnregisteredCustomTagDefinition);
        UnregisteredCustomTags.Add(created);
        OnPropertyChanged(nameof(HasUnregisteredCustomTags));
        NotifyCustomTagChanged(trimmedKey);
        return true;
    }

    private void RemoveUnregisteredCustomTag(CustomTagItemViewModel item)
    {
        if (UnregisteredCustomTags.Remove(item))
        {
            OnPropertyChanged(nameof(HasUnregisteredCustomTags));
            NotifyCustomTagChanged(item.Key);
        }
    }

    private void RegisterUnregisteredCustomTagDefinition(CustomTagItemViewModel item)
    {
        if (_disposed || _customTagCatalog is null)
        {
            return;
        }

        _customTagCatalog.RegisterKey(item.Key, out _);
    }

    private void PartitionCustomTags(IReadOnlyList<CustomTagEntry> entries)
    {
        DefinedCustomTags.Clear();
        UnregisteredCustomTags.Clear();

        var definitions = _customTagCatalog?.Definitions;
        var definedKeySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entriesByDefinedKey = new Dictionary<string, List<CustomTagEntry>>(StringComparer.OrdinalIgnoreCase);

        if (definitions is not null)
        {
            foreach (var def in definitions)
            {
                definedKeySet.Add(def.Key);
            }
        }

        var unregisteredEntries = new List<CustomTagEntry>();
        foreach (var entry in entries)
        {
            var trimmedKey = entry.Key?.Trim() ?? string.Empty;
            if (trimmedKey.Length > 0 && definedKeySet.Contains(trimmedKey))
            {
                if (!entriesByDefinedKey.TryGetValue(trimmedKey, out var list))
                {
                    list = [];
                    entriesByDefinedKey[trimmedKey] = list;
                }

                list.Add(entry);
            }
            else
            {
                unregisteredEntries.Add(entry);
            }
        }

        if (definitions is not null)
        {
            foreach (var def in definitions)
            {
                var sourceList = entriesByDefinedKey.TryGetValue(def.Key, out var matched)
                    ? (IReadOnlyList<CustomTagEntry>)matched
                    : [];

                var definition = def;
                DefinedCustomTags.Add(new CustomTagFieldViewModel(
                    definition,
                    sourceList,
                    () => NotifyCustomTagChanged(definition.Key)));
            }
        }

        foreach (var entry in unregisteredEntries)
        {
            CustomTagItemViewModel? item = null;
            item = new CustomTagItemViewModel(
                entry.Key,
                entry.Value,
                () => NotifyCustomTagChanged(item?.Key),
                RemoveUnregisteredCustomTag,
                RegisterUnregisteredCustomTagDefinition);
            UnregisteredCustomTags.Add(item);
        }
    }

    private void NotifyCustomTagChanged(string? key)
    {
        if (_isUpdatingFields || _disposed)
        {
            return;
        }

        var trimmedKey = key?.Trim() ?? string.Empty;
        RecalculateDirtyState();
        OnPropertyChanged(CustomTagsChangedPropertyName);
        if (trimmedKey.Length > 0)
        {
            OnPropertyChanged(GetCustomTagColumnPropertyName(trimmedKey));
        }

        CustomTagValueChanged?.Invoke(this, trimmedKey);
    }

    private void NotifyDefinedCustomTagColumnsChanged(IEnumerable<string>? additionalKeys = null)
    {
        var notified = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in DefinedCustomTags)
        {
            if (notified.Add(field.Key))
            {
                OnPropertyChanged(GetCustomTagColumnPropertyName(field.Key));
            }
        }

        if (additionalKeys is not null)
        {
            foreach (var key in additionalKeys)
            {
                if (!string.IsNullOrWhiteSpace(key) && notified.Add(key.Trim()))
                {
                    OnPropertyChanged(GetCustomTagColumnPropertyName(key));
                }
            }
        }
    }

    private List<CustomTagEntry> FlattenCurrentCustomTags()
    {
        var result = new List<CustomTagEntry>();

        foreach (var field in DefinedCustomTags)
        {
            result.AddRange(field.Flatten());
        }

        foreach (var item in UnregisteredCustomTags)
        {
            var trimmedKey = item.Key.Trim();
            if (!string.IsNullOrWhiteSpace(trimmedKey))
            {
                result.Add(new CustomTagEntry(trimmedKey, item.Value));
            }
        }

        return result;
    }

    private bool HasCustomTagChanges()
    {
        var currentFlattened = FlattenCurrentCustomTags();
        if (currentFlattened.Count != _originalTrack.CustomTags.Count)
        {
            return true;
        }

        // 定義順と未登録順の分割による見かけの並び順差異で Dirty にならないよう、キー名（OrdinalIgnoreCase）の安定ソートで比較する
        var sortedCurrent = currentFlattened
            .OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var sortedOriginal = _originalTrack.CustomTags
            .OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        for (var i = 0; i < sortedCurrent.Count; i++)
        {
            var current = sortedCurrent[i];
            var original = sortedOriginal[i];
            if (!string.Equals(current.Key, original.Key, StringComparison.Ordinal)
                || !string.Equals(current.Value, original.Value, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
