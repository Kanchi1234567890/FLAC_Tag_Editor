using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;

namespace FLAC_Tag_Editor.Services.Interfaces;

/// <summary>
/// ドロップまたは選択されたローカルのファイル・フォルダパス群を再帰走査し、
/// FLACファイルと非FLAC変換対象メディアへ展開・分類するサービスインターフェース。
/// </summary>
public interface IMediaPathClassifierService
{
    /// <summary>
    /// 指定されたローカルパス群を展開し、FLACファイルと変換対象メディアファイルに分類する。
    /// </summary>
    Task<DroppedMediaClassificationResult> ClassifyPathsAsync(
        IEnumerable<string> paths,
        bool includeSubdirectories = true,
        CancellationToken cancellationToken = default);
}
