using System;
using System.Collections.Generic;
using System.Linq;

namespace FLAC_Tag_Editor.Models;

/// <summary>
/// トラック一覧 DataGrid のグループ化基準を表す種別（UI 非依存）。
/// 将来的に <see cref="CustomTag"/> で独自タグキーによるグループ化へ拡張可能。
/// </summary>
public enum TrackGridGroupingKind
{
    None = 0,
    Album,
    Folder,
    AlbumArtist,
    Artist,
    Genre,
    Year,
    CustomTag
}

/// <summary>
/// 標準グループ化基準および将来の独自タググループ化基準を一意に識別する論理キー（UI 非依存）。
/// </summary>
public readonly struct TrackGridGroupingKey : IEquatable<TrackGridGroupingKey>
{
    public const string NoneSettingKey = "None";
    public const string CustomGroupingKeyPrefix = "Custom:";

    public static TrackGridGroupingKey None => default;

    public TrackGridGroupingKey(TrackGridGroupingKind kind, string? customTagKey = null)
    {
        if (kind == TrackGridGroupingKind.CustomTag)
        {
            var trimmed = customTagKey?.Trim() ?? string.Empty;
            if (trimmed.Length == 0)
            {
                Kind = TrackGridGroupingKind.None;
                CustomTagKey = null;
                return;
            }

            Kind = TrackGridGroupingKind.CustomTag;
            CustomTagKey = trimmed;
            return;
        }

        Kind = kind;
        CustomTagKey = null;
    }

    public TrackGridGroupingKind Kind { get; }

    public string? CustomTagKey { get; }

    public bool IsNone => Kind == TrackGridGroupingKind.None;

    public bool IsGrouped => Kind != TrackGridGroupingKind.None;

    public bool IsCustomTag => Kind == TrackGridGroupingKind.CustomTag && !string.IsNullOrWhiteSpace(CustomTagKey);

    public static TrackGridGroupingKey ForStandard(TrackGridGroupingKind kind)
    {
        if (kind == TrackGridGroupingKind.CustomTag)
        {
            throw new ArgumentException("独自タグによるグループ化には ForCustomTag を使用してください。", nameof(kind));
        }

        return new TrackGridGroupingKey(kind);
    }

    public static TrackGridGroupingKey ForCustomTag(string customTagKey)
    {
        return new TrackGridGroupingKey(TrackGridGroupingKind.CustomTag, customTagKey);
    }

    public string ToSettingKey()
    {
        if (IsCustomTag)
        {
            return CustomGroupingKeyPrefix + CustomTagKey;
        }

        return TrackGridGroupingExtensions.TryGetStandardDefinition(Kind, out var def)
            ? def.Key
            : NoneSettingKey;
    }

    public static bool TryParseSettingKey(string? settingKey, out TrackGridGroupingKey groupingKey)
    {
        if (string.IsNullOrWhiteSpace(settingKey))
        {
            groupingKey = None;
            return false;
        }

        var trimmed = settingKey.Trim();
        if (trimmed.StartsWith(CustomGroupingKeyPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var customKey = trimmed[CustomGroupingKeyPrefix.Length..].Trim();
            if (customKey.Length == 0)
            {
                groupingKey = None;
                return false;
            }

            groupingKey = ForCustomTag(customKey);
            return true;
        }

        if (TrackGridGroupingExtensions.TryGetStandardDefinitionByKey(trimmed, out var def))
        {
            groupingKey = ForStandard(def.Kind);
            return true;
        }

        groupingKey = None;
        return false;
    }

    public bool Equals(TrackGridGroupingKey other)
    {
        if (Kind != other.Kind)
        {
            return false;
        }

        return Kind != TrackGridGroupingKind.CustomTag
               || string.Equals(CustomTagKey, other.CustomTagKey, StringComparison.OrdinalIgnoreCase);
    }

    public override bool Equals(object? obj)
    {
        return obj is TrackGridGroupingKey other && Equals(other);
    }

    public override int GetHashCode()
    {
        return Kind == TrackGridGroupingKind.CustomTag
            ? HashCode.Combine(Kind, StringComparer.OrdinalIgnoreCase.GetHashCode(CustomTagKey ?? string.Empty))
            : HashCode.Combine(Kind);
    }

    public static bool operator ==(TrackGridGroupingKey left, TrackGridGroupingKey right) => left.Equals(right);

    public static bool operator !=(TrackGridGroupingKey left, TrackGridGroupingKey right) => !left.Equals(right);

    public override string ToString() => ToSettingKey();
}

/// <summary>
/// トラック一覧グループ化基準のメタデータ定義（UI 非依存）。
/// </summary>
public sealed record TrackGridGroupingDefinition(
    TrackGridGroupingKind Kind,
    string Key,
    string DisplayName,
    string EmptyGroupLabel,
    string? CustomTagKey = null)
{
    public TrackGridGroupingKey GroupingKey => Kind == TrackGridGroupingKind.CustomTag
        ? TrackGridGroupingKey.ForCustomTag(CustomTagKey ?? string.Empty)
        : TrackGridGroupingKey.ForStandard(Kind);

    public bool IsCustomTag => Kind == TrackGridGroupingKind.CustomTag;
}

/// <summary>
/// <see cref="TrackGridGroupingKind"/> に関する標準定義および補助メソッド。
/// </summary>
public static class TrackGridGroupingExtensions
{
    private static readonly TrackGridGroupingDefinition[] StandardGroupingDefinitions =
    [
        new(TrackGridGroupingKind.None, TrackGridGroupingKey.NoneSettingKey, "なし", string.Empty),
        new(TrackGridGroupingKind.Album, "Album", "アルバム", "(アルバム未設定)"),
        new(TrackGridGroupingKind.Folder, "Folder", "フォルダ", "(フォルダ不明)"),
        new(TrackGridGroupingKind.AlbumArtist, "AlbumArtist", "アルバムアーティスト", "(アルバムアーティスト未設定)"),
        new(TrackGridGroupingKind.Artist, "Artist", "アーティスト", "(アーティスト未設定)"),
        new(TrackGridGroupingKind.Genre, "Genre", "ジャンル", "(ジャンル未設定)"),
        new(TrackGridGroupingKind.Year, "Year", "年", "(年未設定)")
    ];

    private static readonly Dictionary<TrackGridGroupingKind, TrackGridGroupingDefinition> ByKind =
        StandardGroupingDefinitions.ToDictionary(def => def.Kind);

    private static readonly Dictionary<string, TrackGridGroupingDefinition> ByKey =
        StandardGroupingDefinitions.ToDictionary(def => def.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 標準グループ化基準（7 種）の定義一覧。
    /// </summary>
    public static IReadOnlyList<TrackGridGroupingDefinition> StandardDefinitions => StandardGroupingDefinitions;

    public static bool TryGetStandardDefinition(
        TrackGridGroupingKind kind,
        out TrackGridGroupingDefinition definition)
    {
        return ByKind.TryGetValue(kind, out definition!);
    }

    public static bool TryGetStandardDefinitionByKey(
        string? key,
        out TrackGridGroupingDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            definition = null!;
            return false;
        }

        return ByKey.TryGetValue(key.Trim(), out definition!);
    }

    /// <summary>
    /// 将来拡張用：独自タグ定義からグループ化定義を生成する。
    /// </summary>
    public static TrackGridGroupingDefinition CreateCustomTagGroupingDefinition(CustomTagDefinition customTagDefinition)
    {
        ArgumentNullException.ThrowIfNull(customTagDefinition);

        var key = customTagDefinition.Key.Trim();
        var displayLabel = customTagDefinition.DisplayLabel;
        var hasCustomLabel = !string.IsNullOrWhiteSpace(customTagDefinition.Label)
                             && !string.Equals(customTagDefinition.Label, key, StringComparison.Ordinal);
        var displayName = hasCustomLabel ? $"{customTagDefinition.Label} ({key})" : key;

        return new TrackGridGroupingDefinition(
            Kind: TrackGridGroupingKind.CustomTag,
            Key: TrackGridGroupingKey.CustomGroupingKeyPrefix + key,
            DisplayName: displayName,
            EmptyGroupLabel: $"({displayLabel}未設定)",
            CustomTagKey: key);
    }

    /// <summary>
    /// 指定グループキーに対応する未設定時ラベルを取得する。
    /// </summary>
    public static string GetEmptyGroupLabel(TrackGridGroupingKey groupingKey)
    {
        if (groupingKey.IsCustomTag)
        {
            return $"({groupingKey.CustomTagKey}未設定)";
        }

        return TryGetStandardDefinition(groupingKey.Kind, out var def)
            ? def.EmptyGroupLabel
            : string.Empty;
    }

    /// <summary>
    /// 指定グループキーの表示ラベルを取得する。
    /// </summary>
    public static string GetDisplayName(TrackGridGroupingKey groupingKey)
    {
        if (groupingKey.IsCustomTag)
        {
            return groupingKey.CustomTagKey ?? string.Empty;
        }

        return TryGetStandardDefinition(groupingKey.Kind, out var def)
            ? def.DisplayName
            : string.Empty;
    }
}
