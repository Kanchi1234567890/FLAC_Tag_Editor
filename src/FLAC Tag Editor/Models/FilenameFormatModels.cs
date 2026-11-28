using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace FLAC_Tag_Editor.Models;

/// <summary>
/// ファイル名書式ビルダーで選択可能な標準タグ種別。
/// </summary>
public enum FilenameStandardTagKind
{
    TrackNumber = 0,
    TrackCount,
    DiscNumber,
    DiscCount,
    Title,
    Artist,
    Album,
    AlbumArtist,
    Year,
    Genre,
    Comment,
    FileName
}

/// <summary>
/// 標準タグ選択用オプション定義。
/// </summary>
public sealed record FilenameStandardTagOption(
    FilenameStandardTagKind Kind,
    string SettingKey,
    string TokenName,
    string DisplayName,
    bool SupportsZeroPadding = false,
    int DefaultZeroPadDigits = 0);

/// <summary>
/// 数値タグのゼロ埋め桁数選択肢。
/// </summary>
public sealed record FilenameZeroPadOption(int Digits, string DisplayName)
{
    public static IReadOnlyList<FilenameZeroPadOption> AllOptions { get; } =
    [
        new(0, "桁指定なし"),
        new(2, "2桁 (01)"),
        new(3, "3桁 (001)"),
        new(4, "4桁 (0001)")
    ];
}

/// <summary>
/// <see cref="FilenameStandardTagKind"/> のメタデータおよび変換ヘルパー。
/// </summary>
public static class FilenameStandardTagKindExtensions
{
    public static IReadOnlyList<FilenameStandardTagOption> AllOptions { get; } =
    [
        new(FilenameStandardTagKind.TrackNumber, "TrackNumber", "TrackNo.", "TrackNo. (トラック番号)", SupportsZeroPadding: true, DefaultZeroPadDigits: 2),
        new(FilenameStandardTagKind.TrackCount, "TrackCount", "TrackCount", "TrackCount (総トラック数)", SupportsZeroPadding: true, DefaultZeroPadDigits: 2),
        new(FilenameStandardTagKind.DiscNumber, "DiscNumber", "DiscNo.", "DiscNo. (ディスク番号)", SupportsZeroPadding: true, DefaultZeroPadDigits: 0),
        new(FilenameStandardTagKind.DiscCount, "DiscCount", "DiscCount", "DiscCount (総ディスク数)", SupportsZeroPadding: true, DefaultZeroPadDigits: 0),
        new(FilenameStandardTagKind.Title, "Title", "Title", "Title (タイトル)"),
        new(FilenameStandardTagKind.Artist, "Artist", "Artist", "Artist (アーティスト)"),
        new(FilenameStandardTagKind.Album, "Album", "Album", "Album (アルバム)"),
        new(FilenameStandardTagKind.AlbumArtist, "AlbumArtist", "AlbumArtist", "AlbumArtist (アルバムアーティスト)"),
        new(FilenameStandardTagKind.Year, "Year", "Year", "Year (年)"),
        new(FilenameStandardTagKind.Genre, "Genre", "Genre", "Genre (ジャンル)"),
        new(FilenameStandardTagKind.Comment, "Comment", "Comment", "Comment (コメント)"),
        new(FilenameStandardTagKind.FileName, "FileName", "Filename", "Filename (ファイル名・拡張子除く)")
    ];

    private static readonly Dictionary<FilenameStandardTagKind, FilenameStandardTagOption> OptionsByKind =
        AllOptions.ToDictionary(o => o.Kind);

    private static readonly Dictionary<string, FilenameStandardTagOption> OptionsBySettingKey =
        AllOptions.ToDictionary(o => o.SettingKey, StringComparer.OrdinalIgnoreCase);

    public static FilenameStandardTagOption GetOption(this FilenameStandardTagKind kind)
    {
        return OptionsByKind.TryGetValue(kind, out var option) ? option : AllOptions[0];
    }

    public static string ToSettingKey(this FilenameStandardTagKind kind) => kind.GetOption().SettingKey;

    public static string GetTokenName(this FilenameStandardTagKind kind) => kind.GetOption().TokenName;

    public static bool SupportsZeroPadding(this FilenameStandardTagKind kind) => kind.GetOption().SupportsZeroPadding;

    public static int GetDefaultZeroPadDigits(this FilenameStandardTagKind kind) => kind.GetOption().DefaultZeroPadDigits;

    public static bool TryParseSettingKey(string? rawKey, out FilenameStandardTagKind kind)
    {
        var trimmed = rawKey?.Trim();
        if (!string.IsNullOrEmpty(trimmed) && OptionsBySettingKey.TryGetValue(trimmed, out var option))
        {
            kind = option.Kind;
            return true;
        }

        kind = FilenameStandardTagKind.TrackNumber;
        return false;
    }

    public static int NormalizeZeroPadDigits(this FilenameStandardTagKind kind, int digits)
    {
        if (!kind.SupportsZeroPadding() || digits < 2)
        {
            return 0;
        }

        return Math.Clamp(digits, 2, 4);
    }
}

/// <summary>
/// 書式を構成する 1 セグメントの種別。
/// </summary>
public enum FilenameFormatSegmentKind
{
    StandardTag = 0,
    CustomTag,
    Literal
}

/// <summary>
/// ファイル名禁止文字（<c>/ \ : * ? " &lt; &gt; |</c> 等）の自動処理モード。
/// </summary>
public enum InvalidFileNameCharMode
{
    /// <summary>
    /// アンダースコア（<c>_</c>）に置換する。
    /// </summary>
    ReplaceWithUnderscore = 0,

    /// <summary>
    /// 対応する全角記号（<c>／ ＼ ： ＊ ？ ＂ ＜ ＞ ｜</c>）に変換する（既定）。
    /// </summary>
    ConvertToFullWidth,

    /// <summary>
    /// 禁止文字を除去する。
    /// </summary>
    Remove,

    /// <summary>
    /// 自動置換しない（禁止文字が含まれる場合は検証警告としてスキップ対象にする）。
    /// </summary>
    None
}

/// <summary>
/// 禁止文字処理モードの UI 選択肢モデル。
/// </summary>
public sealed record InvalidFileNameCharOption(
    InvalidFileNameCharMode Mode,
    string SettingKey,
    string DisplayName);

/// <summary>
/// <see cref="InvalidFileNameCharMode"/> の変換およびサニタイズ処理ヘルパー。
/// </summary>
public static class InvalidFileNameCharModeExtensions
{
    public const InvalidFileNameCharMode DefaultMode = InvalidFileNameCharMode.ConvertToFullWidth;
    public const string ReplaceWithUnderscoreSettingKey = "ReplaceWithUnderscore";
    public const string ConvertToFullWidthSettingKey = "ConvertToFullWidth";
    public const string RemoveSettingKey = "Remove";
    public const string NoneSettingKey = "None";
    public const string DefaultSettingKey = ConvertToFullWidthSettingKey;

    public static IReadOnlyList<InvalidFileNameCharOption> AllOptions { get; } =
    [
        new(InvalidFileNameCharMode.ConvertToFullWidth, ConvertToFullWidthSettingKey, "全角記号（／ ： ？ 等）に変換（推奨）"),
        new(InvalidFileNameCharMode.ReplaceWithUnderscore, ReplaceWithUnderscoreSettingKey, "「_」（アンダースコア）に置換"),
        new(InvalidFileNameCharMode.Remove, RemoveSettingKey, "禁止文字を除去"),
        new(InvalidFileNameCharMode.None, NoneSettingKey, "自動置換しない（警告としてスキップ）")
    ];

    public static InvalidFileNameCharOption GetDefaultOption() => AllOptions[0];

    public static InvalidFileNameCharOption GetOption(this InvalidFileNameCharMode mode)
    {
        foreach (var option in AllOptions)
        {
            if (option.Mode == mode)
            {
                return option;
            }
        }

        return GetDefaultOption();
    }

    public static string ToSettingKey(this InvalidFileNameCharMode mode)
    {
        return mode switch
        {
            InvalidFileNameCharMode.ReplaceWithUnderscore => ReplaceWithUnderscoreSettingKey,
            InvalidFileNameCharMode.ConvertToFullWidth => ConvertToFullWidthSettingKey,
            InvalidFileNameCharMode.Remove => RemoveSettingKey,
            InvalidFileNameCharMode.None => NoneSettingKey,
            _ => DefaultSettingKey
        };
    }

    public static InvalidFileNameCharMode ParseOrDefault(string? rawValue)
    {
        var trimmed = rawValue?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return DefaultMode;
        }

        if (string.Equals(trimmed, ReplaceWithUnderscoreSettingKey, StringComparison.OrdinalIgnoreCase))
        {
            return InvalidFileNameCharMode.ReplaceWithUnderscore;
        }

        if (string.Equals(trimmed, ConvertToFullWidthSettingKey, StringComparison.OrdinalIgnoreCase))
        {
            return InvalidFileNameCharMode.ConvertToFullWidth;
        }

        if (string.Equals(trimmed, RemoveSettingKey, StringComparison.OrdinalIgnoreCase))
        {
            return InvalidFileNameCharMode.Remove;
        }

        if (string.Equals(trimmed, NoneSettingKey, StringComparison.OrdinalIgnoreCase))
        {
            return InvalidFileNameCharMode.None;
        }

        return DefaultMode;
    }

    /// <summary>
    /// 指定されたモードに従い、文字列内の改行・禁止文字・制御文字を変換する。
    /// </summary>
    public static string SanitizeSegmentValue(string? value, InvalidFileNameCharMode mode)
    {
        if (string.IsNullOrEmpty(value) || mode == InvalidFileNameCharMode.None)
        {
            return value ?? string.Empty;
        }

        var singleLine = value
            .Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace('\r', ' ')
            .Replace('\n', ' ');

        var builder = new StringBuilder(singleLine.Length);
        foreach (var ch in singleLine)
        {
            if (TryMapInvalidChar(ch, mode, out var replacement))
            {
                if (replacement.Length > 0)
                {
                    builder.Append(replacement);
                }

                continue;
            }

            builder.Append(ch);
        }

        return builder.ToString();
    }

    private static bool TryMapInvalidChar(char ch, InvalidFileNameCharMode mode, out string replacement)
    {
        switch (ch)
        {
            case '/':
                replacement = mode == InvalidFileNameCharMode.ConvertToFullWidth ? "／" : GetNonFullWidthReplacement(mode);
                return true;
            case '\\':
                replacement = mode == InvalidFileNameCharMode.ConvertToFullWidth ? "＼" : GetNonFullWidthReplacement(mode);
                return true;
            case ':':
                replacement = mode == InvalidFileNameCharMode.ConvertToFullWidth ? "：" : GetNonFullWidthReplacement(mode);
                return true;
            case '*':
                replacement = mode == InvalidFileNameCharMode.ConvertToFullWidth ? "＊" : GetNonFullWidthReplacement(mode);
                return true;
            case '?':
                replacement = mode == InvalidFileNameCharMode.ConvertToFullWidth ? "？" : GetNonFullWidthReplacement(mode);
                return true;
            case '"':
                replacement = mode == InvalidFileNameCharMode.ConvertToFullWidth ? "＂" : GetNonFullWidthReplacement(mode);
                return true;
            case '<':
                replacement = mode == InvalidFileNameCharMode.ConvertToFullWidth ? "＜" : GetNonFullWidthReplacement(mode);
                return true;
            case '>':
                replacement = mode == InvalidFileNameCharMode.ConvertToFullWidth ? "＞" : GetNonFullWidthReplacement(mode);
                return true;
            case '|':
                replacement = mode == InvalidFileNameCharMode.ConvertToFullWidth ? "｜" : GetNonFullWidthReplacement(mode);
                return true;
            default:
                if (char.IsControl(ch))
                {
                    replacement = mode == InvalidFileNameCharMode.ReplaceWithUnderscore ? "_" : string.Empty;
                    return true;
                }

                replacement = string.Empty;
                return false;
        }
    }

    private static string GetNonFullWidthReplacement(InvalidFileNameCharMode mode)
    {
        return mode == InvalidFileNameCharMode.ReplaceWithUnderscore ? "_" : string.Empty;
    }
}

/// <summary>
/// ファイル名書式の 1 セグメント（選択式タグまたは任意文字列）を表すイミュータブルモデル。
/// </summary>
public sealed record FilenameFormatSegment(
    FilenameFormatSegmentKind Kind,
    FilenameStandardTagKind StandardTag = FilenameStandardTagKind.TrackNumber,
    string CustomTagKey = "",
    string LiteralText = "",
    int ZeroPadDigits = 0)
{
    public static FilenameFormatSegment ForStandardTag(FilenameStandardTagKind tag, int? zeroPadDigits = null)
    {
        var effectiveDigits = zeroPadDigits ?? tag.GetDefaultZeroPadDigits();
        return new FilenameFormatSegment(
            Kind: FilenameFormatSegmentKind.StandardTag,
            StandardTag: tag,
            ZeroPadDigits: tag.NormalizeZeroPadDigits(effectiveDigits));
    }

    public static FilenameFormatSegment ForCustomTag(string customTagKey)
    {
        return new FilenameFormatSegment(
            Kind: FilenameFormatSegmentKind.CustomTag,
            CustomTagKey: (customTagKey ?? string.Empty).Trim());
    }

    public static FilenameFormatSegment ForLiteral(string text)
    {
        return new FilenameFormatSegment(
            Kind: FilenameFormatSegmentKind.Literal,
            LiteralText: text ?? string.Empty);
    }

    /// <summary>
    /// 書式プレビュー用のトークン表記（例: <c>[TrackNo.:2桁]</c>, <c>[作詞者]</c>, <c> - </c>）を返す。
    /// </summary>
    public string FormatTokenDisplay(IReadOnlyDictionary<string, string>? customTagLabels = null)
    {
        return Kind switch
        {
            FilenameFormatSegmentKind.StandardTag => StandardTag.SupportsZeroPadding() && ZeroPadDigits >= 2
                ? $"[{StandardTag.GetTokenName()}:{ZeroPadDigits}桁]"
                : $"[{StandardTag.GetTokenName()}]",
            FilenameFormatSegmentKind.CustomTag => customTagLabels is not null
                && customTagLabels.TryGetValue(CustomTagKey, out var label)
                && !string.IsNullOrWhiteSpace(label)
                    ? $"[{label}]"
                    : $"[{CustomTagKey}]",
            FilenameFormatSegmentKind.Literal => LiteralText,
            _ => string.Empty
        };
    }
}

/// <summary>
/// 保存可能なファイル名書式プリセット（UI非依存・イミュータブル）。
/// </summary>
public sealed record FilenameFormatPreset(
    string Id,
    string Name,
    IReadOnlyList<FilenameFormatSegment> Segments);

/// <summary>
/// <c>filename_formats.toml</c> のルートモデル（TOML 永続化対象 POCO）。
/// </summary>
public sealed class FilenameFormatSettings
{
    public string SelectedPresetId { get; set; } = string.Empty;
    public string InvalidCharMode { get; set; } = InvalidFileNameCharModeExtensions.DefaultSettingKey;
    public List<FilenameFormatPresetEntry> Presets { get; set; } = [];
}

/// <summary>
/// <c>filename_formats.toml</c> のプリセット 1 件分の永続化モデル。
/// </summary>
public sealed class FilenameFormatPresetEntry
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public List<FilenameFormatSegmentEntry> Segments { get; set; } = [];
}

/// <summary>
/// <c>filename_formats.toml</c> の書式セグメント 1 件分の永続化モデル。
/// </summary>
public sealed class FilenameFormatSegmentEntry
{
    public string Kind { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty;
    public string CustomKey { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public int ZeroPadDigits { get; set; }
}

/// <summary>
/// ファイル名書式プリセット設定の読み込み結果。
/// </summary>
public sealed record FilenameFormatPresetLoadResult(
    IReadOnlyList<FilenameFormatPreset> Presets,
    string SelectedPresetId,
    InvalidFileNameCharMode InvalidCharMode,
    bool IsLoadedFromFile,
    bool HasLoadError,
    int SkippedPresetCount,
    string? ErrorMessage = null);

/// <summary>
/// ファイル名書式プリセットの初期定義・検証・正規化・変換ルール。
/// </summary>
public static class FilenameFormatRules
{
    private const string KindStandardTag = "StandardTag";
    private const string KindCustomTag = "CustomTag";
    private const string KindLiteral = "Literal";

    public const string DefaultTrackTitlePresetId = "default-track-title";
    public const string DefaultTrackArtistTitlePresetId = "default-track-artist-title";
    public const string DefaultDiscTrackArtistTitlePresetId = "default-disc-track-artist-title";
    public const string DefaultTrackArtistFilenamePresetId = "default-track-artist-filename";

    /// <summary>
    /// 初回起動時およびフォールバック用の既定プリセット一覧を生成する。
    /// </summary>
    public static IReadOnlyList<FilenameFormatPreset> CreateDefaultPresets()
    {
        return
        [
            new FilenameFormatPreset(
                Id: DefaultTrackTitlePresetId,
                Name: "トラック番号 - タイトル",
                Segments:
                [
                    FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.TrackNumber, 2),
                    FilenameFormatSegment.ForLiteral(" - "),
                    FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.Title)
                ]),
            new FilenameFormatPreset(
                Id: DefaultTrackArtistTitlePresetId,
                Name: "トラック番号 - アーティスト - タイトル",
                Segments:
                [
                    FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.TrackNumber, 2),
                    FilenameFormatSegment.ForLiteral(" - "),
                    FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.Artist),
                    FilenameFormatSegment.ForLiteral(" - "),
                    FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.Title)
                ]),
            new FilenameFormatPreset(
                Id: DefaultDiscTrackArtistTitlePresetId,
                Name: "ディスク-トラック - アーティスト - タイトル",
                Segments:
                [
                    FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.DiscNumber, 0),
                    FilenameFormatSegment.ForLiteral("-"),
                    FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.TrackNumber, 2),
                    FilenameFormatSegment.ForLiteral(" "),
                    FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.Artist),
                    FilenameFormatSegment.ForLiteral(" - "),
                    FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.Title)
                ]),
            new FilenameFormatPreset(
                Id: DefaultTrackArtistFilenamePresetId,
                Name: "トラック番号 - アーティスト_ファイル名",
                Segments:
                [
                    FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.TrackNumber, 2),
                    FilenameFormatSegment.ForLiteral(" - "),
                    FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.Artist),
                    FilenameFormatSegment.ForLiteral("_"),
                    FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.FileName)
                ])
        ];
    }

    /// <summary>
    /// プリセット名の検証エラーメッセージを返す（問題なければ null）。
    /// </summary>
    public static string? ValidatePresetName(string? name, IEnumerable<string>? otherNames = null)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return "プリセット名を入力してください。";
        }

        if (otherNames is not null
            && otherNames.Any(other => string.Equals(other?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            return $"「{trimmed}」は既に登録されています。";
        }

        return null;
    }

    /// <summary>
    /// 永続化設定を正規化してドメインモデルへ変換する。有効プリセットが 0 件の場合は既定プリセットを補完する。
    /// </summary>
    public static (
        IReadOnlyList<FilenameFormatPreset> Presets,
        string SelectedPresetId,
        InvalidFileNameCharMode InvalidCharMode,
        int SkippedPresetCount) Normalize(FilenameFormatSettings? settings)
    {
        var skippedCount = 0;
        var invalidCharMode = InvalidFileNameCharModeExtensions.ParseOrDefault(settings?.InvalidCharMode);
        var normalizedPresets = new List<FilenameFormatPreset>();
        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (settings?.Presets is not null)
        {
            foreach (var entry in settings.Presets)
            {
                if (entry is null)
                {
                    skippedCount++;
                    continue;
                }

                var name = entry.Name?.Trim() ?? string.Empty;
                if (name.Length == 0 || entry.Segments is null || entry.Segments.Count == 0)
                {
                    skippedCount++;
                    continue;
                }

                var segments = NormalizeSegments(entry.Segments);
                if (segments.Count == 0)
                {
                    skippedCount++;
                    continue;
                }

                var id = string.IsNullOrWhiteSpace(entry.Id)
                    ? Guid.NewGuid().ToString("N")
                    : entry.Id.Trim();
                if (!usedIds.Add(id))
                {
                    id = Guid.NewGuid().ToString("N");
                    usedIds.Add(id);
                }

                normalizedPresets.Add(new FilenameFormatPreset(id, name, segments));
            }
        }

        if (normalizedPresets.Count == 0)
        {
            normalizedPresets.AddRange(CreateDefaultPresets());
        }

        var requestedSelectedId = settings?.SelectedPresetId?.Trim() ?? string.Empty;
        var selectedPresetId = normalizedPresets.Any(p => string.Equals(p.Id, requestedSelectedId, StringComparison.OrdinalIgnoreCase))
            ? normalizedPresets.First(p => string.Equals(p.Id, requestedSelectedId, StringComparison.OrdinalIgnoreCase)).Id
            : normalizedPresets[0].Id;

        return (normalizedPresets, selectedPresetId, invalidCharMode, skippedCount);
    }

    /// <summary>
    /// ドメインモデルを TOML 永続化設定へ変換する。
    /// </summary>
    public static FilenameFormatSettings ToSettings(
        IReadOnlyList<FilenameFormatPreset> presets,
        string? selectedPresetId,
        InvalidFileNameCharMode invalidCharMode)
    {
        ArgumentNullException.ThrowIfNull(presets);

        return new FilenameFormatSettings
        {
            SelectedPresetId = selectedPresetId?.Trim() ?? string.Empty,
            InvalidCharMode = invalidCharMode.ToSettingKey(),
            Presets = presets
                .Select(preset => new FilenameFormatPresetEntry
                {
                    Id = preset.Id,
                    Name = preset.Name,
                    Segments = preset.Segments.Select(ToSegmentEntry).ToList()
                })
                .ToList()
        };
    }

    private static List<FilenameFormatSegment> NormalizeSegments(IEnumerable<FilenameFormatSegmentEntry> entries)
    {
        var result = new List<FilenameFormatSegment>();
        foreach (var entry in entries)
        {
            if (entry is null)
            {
                continue;
            }

            var kindText = entry.Kind?.Trim() ?? string.Empty;
            if (string.Equals(kindText, KindStandardTag, StringComparison.OrdinalIgnoreCase))
            {
                if (FilenameStandardTagKindExtensions.TryParseSettingKey(entry.Tag, out var standardKind))
                {
                    result.Add(FilenameFormatSegment.ForStandardTag(standardKind, entry.ZeroPadDigits));
                }
            }
            else if (string.Equals(kindText, KindCustomTag, StringComparison.OrdinalIgnoreCase))
            {
                var customKey = entry.CustomKey?.Trim() ?? string.Empty;
                if (customKey.Length > 0 && CustomTagDefinitionRules.ValidateDefinitionKey(customKey) is null)
                {
                    result.Add(FilenameFormatSegment.ForCustomTag(customKey));
                }
            }
            else if (string.Equals(kindText, KindLiteral, StringComparison.OrdinalIgnoreCase))
            {
                result.Add(FilenameFormatSegment.ForLiteral(entry.Text ?? string.Empty));
            }
        }

        return result;
    }

    private static FilenameFormatSegmentEntry ToSegmentEntry(FilenameFormatSegment segment)
    {
        return segment.Kind switch
        {
            FilenameFormatSegmentKind.StandardTag => new FilenameFormatSegmentEntry
            {
                Kind = KindStandardTag,
                Tag = segment.StandardTag.ToSettingKey(),
                ZeroPadDigits = segment.StandardTag.NormalizeZeroPadDigits(segment.ZeroPadDigits)
            },
            FilenameFormatSegmentKind.CustomTag => new FilenameFormatSegmentEntry
            {
                Kind = KindCustomTag,
                CustomKey = segment.CustomTagKey
            },
            FilenameFormatSegmentKind.Literal => new FilenameFormatSegmentEntry
            {
                Kind = KindLiteral,
                Text = segment.LiteralText
            },
            _ => new FilenameFormatSegmentEntry
            {
                Kind = KindLiteral,
                Text = string.Empty
            }
        };
    }
}

/// <summary>
/// ファイル名書式置換対象の 1 トラック分のタグ・パス入力スナップショット（UI非依存）。
/// </summary>
public sealed record FilenameFormatTrackInput
{
    public required string OriginalFilePath { get; init; }
    public required string DirectoryPath { get; init; }
    public required string CurrentFileName { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Artist { get; init; } = string.Empty;
    public string Album { get; init; } = string.Empty;
    public string AlbumArtist { get; init; } = string.Empty;
    public uint Year { get; init; }
    public uint TrackNumber { get; init; }
    public uint TrackCount { get; init; }
    public uint DiscNumber { get; init; }
    public uint DiscCount { get; init; }
    public string Genre { get; init; } = string.Empty;
    public string Comment { get; init; } = string.Empty;
    public IReadOnlyDictionary<string, string> CustomTags { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// ファイル名書式置換プレビューの 1 行表示モデル。
/// </summary>
public sealed record FilenameFormatPreviewItem
{
    public required string OriginalFilePath { get; init; }
    public required string DirectoryPath { get; init; }
    public required string BeforeFileName { get; init; }
    public required string AfterFileName { get; init; }
    public required bool IsChanged { get; init; }
    public string? WarningMessage { get; init; }

    public bool HasWarning => !string.IsNullOrEmpty(WarningMessage);

    public bool CanApply => IsChanged && !HasWarning;

    public string StatusDisplay => HasWarning
        ? WarningMessage!
        : (IsChanged ? "置換可" : "変更なし");
}

/// <summary>
/// セグメント書式から変更後ファイル名および一括プレビューを算出する純粋評価器。
/// </summary>
public static class FilenameFormatEvaluator
{
    /// <summary>
    /// 現在のセグメント構成を人間が読みやすい書式プレビュー文字列（例: <c>[TrackNo.:2桁] - [Title].flac</c>）へ変換する。
    /// </summary>
    public static string FormatPatternSummary(
        IReadOnlyList<FilenameFormatSegment> segments,
        IReadOnlyDictionary<string, string>? customTagLabels = null)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (segments.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var segment in segments)
        {
            builder.Append(segment.FormatTokenDisplay(customTagLabels));
        }

        builder.Append(FlacFileNameValidator.RequiredFlacExtension);
        return builder.ToString();
    }

    /// <summary>
    /// 1 トラックに対して書式セグメントと禁止文字オプションを適用し、<c>.flac</c> 付きのファイル名を生成する。
    /// </summary>
    public static string FormatFileName(
        IReadOnlyList<FilenameFormatSegment> segments,
        FilenameFormatTrackInput track,
        InvalidFileNameCharMode invalidCharMode)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(track);

        var baseNameBuilder = new StringBuilder();
        foreach (var segment in segments)
        {
            var rawPiece = ResolveSegmentRawValue(segment, track);
            var sanitizedPiece = InvalidFileNameCharModeExtensions.SanitizeSegmentValue(rawPiece, invalidCharMode);
            baseNameBuilder.Append(sanitizedPiece);
        }

        return baseNameBuilder.Append(FlacFileNameValidator.RequiredFlacExtension).ToString();
    }

    /// <summary>
    /// 対象トラック群に対してプレビュー項目（ファイル名妥当性検証・重複および既存ファイル衝突警告付き）を一括生成する。
    /// </summary>
    public static IReadOnlyList<FilenameFormatPreviewItem> BuildPreviews(
        IReadOnlyList<FilenameFormatSegment> segments,
        InvalidFileNameCharMode invalidCharMode,
        IReadOnlyList<FilenameFormatTrackInput> targetTracks,
        IReadOnlyList<FilenameFormatTrackInput> allTracks,
        Func<string, bool>? fileExists = null)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(targetTracks);
        ArgumentNullException.ThrowIfNull(allTracks);

        if (segments.Count == 0 || targetTracks.Count == 0)
        {
            return [];
        }

        var rawItems = new List<FilenameFormatPreviewItem>(targetTracks.Count);
        var proposedByOriginalPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var track in targetTracks)
        {
            var afterFileName = FormatFileName(segments, track, invalidCharMode);
            var isChanged = !string.Equals(track.CurrentFileName, afterFileName, StringComparison.Ordinal);

            string? warning = null;
            if (isChanged)
            {
                var validation = FlacFileNameValidator.Validate(afterFileName);
                if (!validation.IsValid)
                {
                    warning = validation.ErrorMessage;
                }
                else
                {
                    proposedByOriginalPath[track.OriginalFilePath] = afterFileName;
                }
            }

            rawItems.Add(new FilenameFormatPreviewItem
            {
                OriginalFilePath = track.OriginalFilePath,
                DirectoryPath = track.DirectoryPath,
                BeforeFileName = track.CurrentFileName,
                AfterFileName = afterFileName,
                IsChanged = isChanged,
                WarningMessage = warning
            });
        }

        if (proposedByOriginalPath.Count == 0)
        {
            return rawItems;
        }

        var allLocationSnapshots = allTracks
            .Select(t => new TrackFileLocationSnapshot(t.OriginalFilePath, t.DirectoryPath, t.CurrentFileName))
            .ToList();
        var conflicts = FlacFileNameValidator.DetectConflicts(allLocationSnapshots, proposedByOriginalPath, fileExists);
        if (conflicts.Count == 0)
        {
            return rawItems;
        }

        var finalItems = new List<FilenameFormatPreviewItem>(rawItems.Count);
        foreach (var item in rawItems)
        {
            if (item.IsChanged
                && !item.HasWarning
                && conflicts.TryGetValue(item.OriginalFilePath, out var conflictMessage))
            {
                finalItems.Add(item with { WarningMessage = conflictMessage });
            }
            else
            {
                finalItems.Add(item);
            }
        }

        return finalItems;
    }

    private static string ResolveSegmentRawValue(FilenameFormatSegment segment, FilenameFormatTrackInput track)
    {
        return segment.Kind switch
        {
            FilenameFormatSegmentKind.StandardTag => ResolveStandardTagValue(segment.StandardTag, segment.ZeroPadDigits, track),
            FilenameFormatSegmentKind.CustomTag => ResolveCustomTagValue(segment.CustomTagKey, track),
            FilenameFormatSegmentKind.Literal => segment.LiteralText,
            _ => string.Empty
        };
    }

    private static string ResolveStandardTagValue(
        FilenameStandardTagKind kind,
        int zeroPadDigits,
        FilenameFormatTrackInput track)
    {
        return kind switch
        {
            FilenameStandardTagKind.TrackNumber => FormatPositiveNumber(track.TrackNumber, kind.NormalizeZeroPadDigits(zeroPadDigits)),
            FilenameStandardTagKind.TrackCount => FormatPositiveNumber(track.TrackCount, kind.NormalizeZeroPadDigits(zeroPadDigits)),
            FilenameStandardTagKind.DiscNumber => FormatPositiveNumber(track.DiscNumber, kind.NormalizeZeroPadDigits(zeroPadDigits)),
            FilenameStandardTagKind.DiscCount => FormatPositiveNumber(track.DiscCount, kind.NormalizeZeroPadDigits(zeroPadDigits)),
            FilenameStandardTagKind.Title => track.Title,
            FilenameStandardTagKind.Artist => track.Artist,
            FilenameStandardTagKind.Album => track.Album,
            FilenameStandardTagKind.AlbumArtist => track.AlbumArtist,
            FilenameStandardTagKind.Year => FormatPositiveNumber(track.Year, 0),
            FilenameStandardTagKind.Genre => track.Genre,
            FilenameStandardTagKind.Comment => track.Comment,
            FilenameStandardTagKind.FileName => StripFlacExtension(track.CurrentFileName),
            _ => string.Empty
        };
    }

    private static string ResolveCustomTagValue(string customTagKey, FilenameFormatTrackInput track)
    {
        if (string.IsNullOrWhiteSpace(customTagKey))
        {
            return string.Empty;
        }

        return track.CustomTags.TryGetValue(customTagKey.Trim(), out var value)
            ? value
            : string.Empty;
    }

    private static string FormatPositiveNumber(uint value, int zeroPadDigits)
    {
        if (value == 0)
        {
            return string.Empty;
        }

        return zeroPadDigits >= 2
            ? value.ToString($"D{zeroPadDigits}", CultureInfo.InvariantCulture)
            : value.ToString(CultureInfo.InvariantCulture);
    }

    private static string StripFlacExtension(string? fileName)
    {
        if (string.IsNullOrEmpty(fileName))
        {
            return string.Empty;
        }

        if (fileName.EndsWith(FlacFileNameValidator.RequiredFlacExtension, StringComparison.OrdinalIgnoreCase))
        {
            return fileName[..^FlacFileNameValidator.RequiredFlacExtension.Length];
        }

        return Path.GetFileNameWithoutExtension(fileName);
    }
}

/// <summary>
/// ファイル名書式置換ダイアログへ渡す起動コンテキスト。
/// </summary>
public sealed record FilenameFormatDialogContext(
    IReadOnlyList<FilenameFormatTrackInput> AllTracks,
    IReadOnlyList<string> SelectedTrackPaths,
    bool PreferSelectedTracks,
    IReadOnlyList<CustomTagDefinition> CustomTagDefinitions);

/// <summary>
/// 1 トラック分の確定済みファイル名変更エントリ。
/// </summary>
public sealed record FilenameFormatReplacementEntry(
    string OriginalFilePath,
    string NewFileName);

/// <summary>
/// ファイル名書式置換ダイアログの確定結果。
/// </summary>
public sealed record FilenameFormatDialogResult(
    IReadOnlyList<FilenameFormatReplacementEntry> Replacements,
    int SkippedWarningCount,
    int UnchangedCount);
