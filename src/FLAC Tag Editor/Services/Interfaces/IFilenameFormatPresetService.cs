using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;

namespace FLAC_Tag_Editor.Services.Interfaces;

/// <summary>
/// ファイル名書式プリセット設定（<c>filename_formats.toml</c>）の読み込みおよび保存を抽象化するサービスインターフェース。
/// </summary>
public interface IFilenameFormatPresetService
{
    /// <summary>
    /// 書式プリセット設定ファイルの保存先フルパス。
    /// </summary>
    string PresetsFilePath { get; }

    /// <summary>
    /// 書式プリセット設定ファイルを読み込む。未作成時は既定プリセット一覧を返し、破損・I/Oエラー時は既定プリセットとエラー情報を返す。
    /// </summary>
    Task<FilenameFormatPresetLoadResult> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 書式プリセット一覧・選択中プリセット ID・禁止文字処理モードを永続化する。
    /// </summary>
    Task SaveAsync(
        IReadOnlyList<FilenameFormatPreset> presets,
        string? selectedPresetId,
        InvalidFileNameCharMode invalidCharMode,
        CancellationToken cancellationToken = default);
}
