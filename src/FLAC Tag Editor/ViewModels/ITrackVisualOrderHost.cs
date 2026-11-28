using System;
using System.Collections.Generic;

namespace FLAC_Tag_Editor.ViewModels;

/// <summary>
/// DataGrid などの View 側から現在の実表示順（ソート・グループ化反映後）のトラック一覧を取得するプロバイダを受け取るインターフェース。
/// </summary>
public interface ITrackVisualOrderHost
{
    /// <summary>
    /// 現在の実表示順のトラック一覧を返すプロバイダを登録（または解除）する。
    /// </summary>
    void SetDisplayedTrackOrderProvider(Func<IReadOnlyList<TrackItemViewModel>>? provider);
}
