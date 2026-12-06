using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.IO;

namespace FLAC_Tag_Editor.Models;

/// <summary>
/// ドロップまたは選択されたファイルのメディア種別分類。
/// </summary>
public enum MediaSourceKind
{
    Unsupported = 0,
    Flac = 1,
    ConvertibleAudio = 2,
    ConvertibleVideo = 3
}

/// <summary>
/// アプリケーションが扱うFLACおよび変換対象（非FLAC音声・動画）の拡張子判定カタログ。
/// </summary>
public static class MediaFileFormatCatalog
{
    public const string FlacExtension = ".flac";

    /// <summary>
    /// FLAC変換対象の非FLAC音声ファイル拡張子一覧（ドット付き小文字）。
    /// </summary>
    public static IReadOnlySet<string> ConvertibleAudioExtensions { get; } = new[]
    {
        ".mp3",
        ".wav",
        ".m4a",
        ".aac",
        ".ogg",
        ".oga",
        ".opus",
        ".wma",
        ".aiff",
        ".aif",
        ".ape",
        ".wv",
        ".alac",
        ".dsf",
        ".dff",
        ".mka",
        ".w64"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 音声ストリーム抽出によるFLAC変換対象の動画ファイル拡張子一覧（ドット付き小文字）。
    /// </summary>
    public static IReadOnlySet<string> ConvertibleVideoExtensions { get; } = new[]
    {
        ".mp4",
        ".mkv",
        ".webm",
        ".mov",
        ".avi",
        ".m4v",
        ".ts",
        ".mts",
        ".m2ts",
        ".flv",
        ".wmv",
        ".mpg",
        ".mpeg"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// ファイルパスの拡張子からメディア種別を判定する。
    /// </summary>
    public static MediaSourceKind ClassifyByPath(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return MediaSourceKind.Unsupported;
        }

        string extension;
        try
        {
            extension = Path.GetExtension(filePath);
        }
        catch (ArgumentException)
        {
            return MediaSourceKind.Unsupported;
        }

        if (string.IsNullOrEmpty(extension))
        {
            return MediaSourceKind.Unsupported;
        }

        if (string.Equals(extension, FlacExtension, StringComparison.OrdinalIgnoreCase))
        {
            return MediaSourceKind.Flac;
        }

        if (ConvertibleAudioExtensions.Contains(extension))
        {
            return MediaSourceKind.ConvertibleAudio;
        }

        if (ConvertibleVideoExtensions.Contains(extension))
        {
            return MediaSourceKind.ConvertibleVideo;
        }

        return MediaSourceKind.Unsupported;
    }

    public static bool IsFlacFile(string? filePath) =>
        ClassifyByPath(filePath) == MediaSourceKind.Flac;

    public static bool IsConvertibleAudioFile(string? filePath) =>
        ClassifyByPath(filePath) == MediaSourceKind.ConvertibleAudio;

    public static bool IsConvertibleVideoFile(string? filePath) =>
        ClassifyByPath(filePath) == MediaSourceKind.ConvertibleVideo;

    public static bool IsConvertibleMediaFile(string? filePath) =>
        ClassifyByPath(filePath) is MediaSourceKind.ConvertibleAudio or MediaSourceKind.ConvertibleVideo;

    public static bool IsSupportedMediaFile(string? filePath) =>
        ClassifyByPath(filePath) != MediaSourceKind.Unsupported;
}

/// <summary>
/// 非FLACのFLAC変換対象メディアファイル項目。
/// フォルダ走査由来の場合、出力先でのサブフォルダ階層維持に利用する基準フォルダパスを保持する。
/// </summary>
/// <param name="FilePath">対象メディアファイルの正規化済みフルパス。</param>
/// <param name="Kind">音声／動画のメディア種別。</param>
/// <param name="SourceRootDirectoryPath">フォルダ単位で追加・ドロップされた場合の基準ルートフォルダパス（単体ファイル指定時は <c>null</c>）。</param>
public sealed record ConvertibleMediaItem(
    string FilePath,
    MediaSourceKind Kind,
    string? SourceRootDirectoryPath = null)
{
    public bool IsVideo => Kind == MediaSourceKind.ConvertibleVideo;
}

/// <summary>
/// ドロップまたは選択されたローカルパス群を展開・分類した結果モデル。
/// </summary>
public sealed record DroppedMediaClassificationResult
{
    /// <summary>
    /// 検出された <c>.flac</c> ファイルの重複除外済みフルパス一覧。
    /// </summary>
    public IReadOnlyList<string> FlacFilePaths { get; init; } = [];

    /// <summary>
    /// 検出された非FLACの変換対象メディア項目一覧（種別・基準フォルダ情報付き）。
    /// </summary>
    public IReadOnlyList<ConvertibleMediaItem> ConvertibleItems { get; init; } = [];

    /// <summary>
    /// 検出された非FLACの変換対象メディアファイルパス一覧（<see cref="ConvertibleItems"/> と同一順序）。
    /// </summary>
    public IReadOnlyList<string> ConvertibleMediaFilePaths { get; init; } = [];

    /// <summary>
    /// 実在が確認されたトップレベルの入力ファイル／フォルダパス一覧（ソース表示ラベル生成用）。
    /// </summary>
    public IReadOnlyList<string> ValidSourcePaths { get; init; } = [];

    /// <summary>
    /// 走査中に検出された非対応拡張子ファイルの件数。
    /// </summary>
    public int UnsupportedFileCount { get; init; }

    /// <summary>
    /// 存在しない、または無効だった入力パスの件数。
    /// </summary>
    public int MissingPathCount { get; init; }

    public bool HasFlacFiles => FlacFilePaths.Count > 0;

    public bool HasConvertibleMedia => ConvertibleItems.Count > 0;

    public bool HasAnySupportedMedia => HasFlacFiles || HasConvertibleMedia;
}
