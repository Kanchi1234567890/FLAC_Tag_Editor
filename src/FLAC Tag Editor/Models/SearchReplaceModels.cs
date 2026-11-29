using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FLAC_Tag_Editor.Models;

/// <summary>
/// 検索および一括置換の対象フィールド種別。
/// </summary>
public enum SearchReplaceTarget
{
    All = 0,
    FileName,
    Title,
    Artist,
    Album,
    AlbumArtist,
    Genre,
    Comment,
    CustomTags,
    SpecificCustomTag
}

/// <summary>
/// UI の対象フィールド選択用オプション。
/// </summary>
public sealed record SearchReplaceTargetOption(
    SearchReplaceTarget Target,
    string DisplayName,
    string? CustomTagKey = null);

/// <summary>
/// 検索・置換対象フィールドの表示名および選択肢カタログ。
/// </summary>
public static class SearchReplaceTargetCatalog
{
    public const string AllDisplayName = "すべて";
    public const string FileNameDisplayName = "ファイル名";
    public const string TitleDisplayName = "タイトル";
    public const string ArtistDisplayName = "アーティスト";
    public const string AlbumDisplayName = "アルバム";
    public const string AlbumArtistDisplayName = "アルバムアーティスト";
    public const string GenreDisplayName = "ジャンル";
    public const string CommentDisplayName = "コメント";
    public const string CustomTagFieldPrefix = "独自タグ";
    public const string CustomTagAllDisplayName = "独自タグ (すべて)";
    public const string CustomTagOptionPrefix = "独自タグ: ";
    public const string CustomTagExcludedFromBulkSearchSuffix = "（一括検索外）";

    public static IReadOnlyList<SearchReplaceTargetOption> FixedOptions { get; } =
    [
        new(SearchReplaceTarget.All, AllDisplayName),
        new(SearchReplaceTarget.FileName, FileNameDisplayName),
        new(SearchReplaceTarget.Title, TitleDisplayName),
        new(SearchReplaceTarget.Artist, ArtistDisplayName),
        new(SearchReplaceTarget.Album, AlbumDisplayName),
        new(SearchReplaceTarget.AlbumArtist, AlbumArtistDisplayName),
        new(SearchReplaceTarget.Genre, GenreDisplayName),
        new(SearchReplaceTarget.Comment, CommentDisplayName),
        new(SearchReplaceTarget.CustomTags, CustomTagAllDisplayName)
    ];

    public static string FormatCustomTagFieldDisplayName(string? key, string? label = null)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return CustomTagFieldPrefix;
        }

        var trimmedKey = key.Trim();
        return !string.IsNullOrWhiteSpace(label) && !string.Equals(label, trimmedKey, StringComparison.Ordinal)
            ? $"{CustomTagFieldPrefix}: {label} ({trimmedKey})"
            : $"{CustomTagFieldPrefix}: {trimmedKey}";
    }
}

/// <summary>
/// 検索・置換の条件パラメータ。
/// </summary>
public sealed record SearchReplaceQuery
{
    public string SearchPattern { get; init; } = string.Empty;
    public string Replacement { get; init; } = string.Empty;
    public SearchReplaceTarget Target { get; init; } = SearchReplaceTarget.All;
    public string? CustomTagKey { get; init; }
    public bool UseRegex { get; init; }
    public bool IgnoreCase { get; init; } = true;
    public bool PreserveFileExtension { get; init; } = true;
    public InvalidFileNameCharMode InvalidFileNameCharMode { get; init; } = InvalidFileNameCharMode.None;

    public bool HasSearchPattern => !string.IsNullOrEmpty(SearchPattern);

    public bool HasSpecificCustomTagKey =>
        Target == SearchReplaceTarget.SpecificCustomTag
        && !string.IsNullOrWhiteSpace(CustomTagKey);

    public bool IncludesTarget(SearchReplaceTarget fieldTarget) =>
        Target == SearchReplaceTarget.All || Target == fieldTarget;

    public bool IncludesCustomTags =>
        Target is SearchReplaceTarget.All or SearchReplaceTarget.CustomTags
        || HasSpecificCustomTagKey;

    public bool ShouldProcessDefinedCustomTag(string? key, bool isSearchable)
    {
        return Target == SearchReplaceTarget.SpecificCustomTag
            ? MatchesCustomTagKey(key)
            : isSearchable;
    }

    public bool MatchesCustomTagKey(string? key)
    {
        if (Target != SearchReplaceTarget.SpecificCustomTag)
        {
            return true;
        }

        if (!HasSpecificCustomTagKey || string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        return string.Equals(key.Trim(), CustomTagKey!.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// 単一テキストに対する置換結果。
/// </summary>
public sealed record TextReplaceResult(string ReplacedText, int MatchCount, bool IsChanged);

/// <summary>
/// ファイル名妥当性検証の結果。
/// </summary>
public sealed record FileNameValidationResult(bool IsValid, string? ErrorMessage)
{
    public static FileNameValidationResult Valid { get; } = new(true, null);

    public static FileNameValidationResult Invalid(string errorMessage) => new(false, errorMessage);
}

/// <summary>
/// ファイル名重複・既存ファイル衝突判定用の 1 トラック分の位置スナップショット。
/// </summary>
public sealed record TrackFileLocationSnapshot(
    string OriginalFilePath,
    string DirectoryPath,
    string CurrentFileName);

/// <summary>
/// Windows 環境の FLAC ファイル名に関するドメイン検証および衝突検出ルール。
/// </summary>
public static class FlacFileNameValidator
{
    public const string RequiredFlacExtension = ".flac";
    public const string DuplicateFileNameWarning = "同一フォルダ内に同名のファイルが重複します。";
    public const string ExistingFileConflictWarning = "同名の別ファイルがフォルダ内に既に存在します。";

    private const int MaxFileNameLength = 255;

    private static readonly char[] AdditionalInvalidFileNameChars = ['/', '\\', ':', '*', '?', '"', '<', '>', '|'];

    private static readonly HashSet<string> ReservedWindowsDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static FileNameValidationResult Validate(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return FileNameValidationResult.Invalid("ファイル名が空です。");
        }

        if (fileName.Length > MaxFileNameLength)
        {
            return FileNameValidationResult.Invalid($"ファイル名が長すぎます（最大 {MaxFileNameLength} 文字）。");
        }

        if (fileName.EndsWith('.') || fileName.EndsWith(' '))
        {
            return FileNameValidationResult.Invalid("ファイル名の末尾にピリオドや空白は使用できません。");
        }

        var invalidChars = Path.GetInvalidFileNameChars();
        foreach (var ch in fileName)
        {
            if (char.IsControl(ch)
                || Array.IndexOf(invalidChars, ch) >= 0
                || Array.IndexOf(AdditionalInvalidFileNameChars, ch) >= 0)
            {
                return FileNameValidationResult.Invalid("ファイル名に使用できない文字が含まれています。");
            }
        }

        var extension = Path.GetExtension(fileName);
        if (!string.Equals(extension, RequiredFlacExtension, StringComparison.OrdinalIgnoreCase))
        {
            return FileNameValidationResult.Invalid($"拡張子は {RequiredFlacExtension} である必要があります。");
        }

        var baseName = Path.GetFileNameWithoutExtension(fileName);
        if (string.IsNullOrWhiteSpace(baseName))
        {
            return FileNameValidationResult.Invalid("拡張子以外のファイル名が空です。");
        }

        var normalizedBaseName = baseName.TrimEnd('.', ' ');
        if (ReservedWindowsDeviceNames.Contains(normalizedBaseName))
        {
            return FileNameValidationResult.Invalid($"「{normalizedBaseName}」は Windows の予約名のため使用できません。");
        }

        return FileNameValidationResult.Valid;
    }

    /// <summary>
    /// 全読み込み済みトラックと変更予定ファイル名マップから、同一フォルダ内重複およびディスク上の未読み込み既存ファイルとの衝突を検出する。
    /// </summary>
    public static Dictionary<string, string> DetectConflicts(
        IReadOnlyList<TrackFileLocationSnapshot> allTracks,
        IReadOnlyDictionary<string, string> proposedFileNamesByOriginalPath,
        Func<string, bool>? fileExists = null)
    {
        ArgumentNullException.ThrowIfNull(allTracks);
        ArgumentNullException.ThrowIfNull(proposedFileNamesByOriginalPath);

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (proposedFileNamesByOriginalPath.Count == 0)
        {
            return result;
        }

        var checkFileExists = fileExists ?? File.Exists;
        var loadedOriginalPaths = new HashSet<string>(
            allTracks.Select(track => track.OriginalFilePath),
            StringComparer.OrdinalIgnoreCase);

        var targetPathCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var proposedTargetPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var track in allTracks)
        {
            var effectiveFileName = proposedFileNamesByOriginalPath.TryGetValue(track.OriginalFilePath, out var proposed)
                ? proposed
                : track.CurrentFileName;
            var targetPath = Path.Combine(track.DirectoryPath, effectiveFileName);
            targetPathCounts[targetPath] = targetPathCounts.GetValueOrDefault(targetPath) + 1;

            if (proposedFileNamesByOriginalPath.ContainsKey(track.OriginalFilePath))
            {
                proposedTargetPaths[track.OriginalFilePath] = targetPath;
            }
        }

        foreach (var (trackFilePath, targetPath) in proposedTargetPaths)
        {
            if (targetPathCounts.GetValueOrDefault(targetPath) > 1)
            {
                result[trackFilePath] = DuplicateFileNameWarning;
                continue;
            }

            if (!string.Equals(trackFilePath, targetPath, StringComparison.OrdinalIgnoreCase)
                && !loadedOriginalPaths.Contains(targetPath)
                && checkFileExists(targetPath))
            {
                result[trackFilePath] = ExistingFileConflictWarning;
            }
        }

        return result;
    }
}

/// <summary>
/// 置換一覧プレビューの1変更項目。
/// </summary>
public sealed record SearchReplacePreviewItem
{
    public required string TrackFilePath { get; init; }
    public required string TrackDisplayName { get; init; }
    public required SearchReplaceTarget FieldTarget { get; init; }
    public required string FieldDisplayName { get; init; }
    public required string BeforeValue { get; init; }
    public required string AfterValue { get; init; }
    public int MatchCount { get; init; }
    public string? WarningMessage { get; init; }

    public bool HasWarning => !string.IsNullOrEmpty(WarningMessage);

    public string StatusDisplay => HasWarning ? WarningMessage! : "置換可";
}
