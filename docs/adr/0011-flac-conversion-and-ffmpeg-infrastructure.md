# ADR 0011: FFmpeg 共通実行基盤と非FLAC音声・動画の FLAC 変換・安全削除アーキテクチャ

## Status
Accepted

## Date
2026-12-06

## Context (背景と課題)
- Phase 8 において、非FLACの音声ファイル（`.mp3`, `.wav`, `.m4a`, `.aac`, `.ogg`, `.opus`, `.dsf`, `.dff` 等）および動画ファイル（`.mp4`, `.mkv`, `.webm`, `.mov` 等）を一括で `.flac` へ変換し、必要に応じて ReplayGain 計算・書き込みおよび変換元ファイルの削除（Windows ごみ箱移動または完全削除）まで一貫して実行し、そのままトラック一覧へ追加編集できる機能が求められた。
- 既存の `ReplayGainService` には FFmpeg 実行ファイルのパス解決・`-version` 検証・非同期プロセス起動とキャンセル時のプロセスツリー終了ロジックが内包されており、FLAC 変換側で再実装するとコード重複および `settings.toml` の FFmpeg パス設定の二重管理を招く課題があった。
- また、変換処理には以下の安全性・品質上の重要な課題があった。
  1. FFmpeg で `-vn` なしに変換すると動画ファイルの映像フレームが埋め込み画像扱いされたり変換失敗の原因になり得る一方、音楽ファイルの埋め込みカバーアートは保持したい。
  2. MP3 / AAC 等の非可逆コーデックや動画音声は FFmpeg デコード時に `fltp`（32-bit 浮動小数点）として出力されるため、単純に自動変換すると不要に 24-bit FLAC 化されてファイルサイズが肥大化する。また DSD（`.dsf` / `.dff`、2.8224 MHz 等）は FLAC 規格の上限サンプルレート（655,350 Hz）を超える。
  3. 変換後の元ファイル削除オプションでは、変換失敗・キャンセル・ReplayGain 書き込み失敗・同名スキップ等のいかなる異常系でも元ファイルを絶対に消失させてはならず、次回起動時の意図しない誤削除も防ぐ必要がある。

## Decision (決定事項)
1. **FFmpeg 共通プロセス基盤（`IFfmpegProcessService` / `FfmpegProcessService`）の抽出**:
   - パス解決（明示指定・`AppContext.BaseDirectory` 配下・環境変数 `PATH`）、`-version` 検証、`ProcessStartInfo.ArgumentList` を用いた非同期プロセス実行とキャンセル／タイムアウト時の `Kill(entireProcessTree: true)`、および入力音声ストリームプローブ（`ProbeAudioStreamAsync`）を `IFfmpegProcessService` として独立させ、`ReplayGainService` と `FlacConversionService` の双方から DI 注入して共有する。
   - `settings.toml` の FFmpeg パス設定は既存の `ReplayGainSettings.FfmpegPath` を共通設定として参照・更新する。
2. **音声専用 FFmpeg エンコード＋TagLib# カバーアート引き継ぎの分離とスマート量子化ルール（`FlacConversionRules`）**:
   - FFmpeg 変換引数は常に `-map 0:a:0 -vn -sn -dn` を指定して映像・字幕ストリームの混入を遮断し、一時ファイル（`.flactageditor_conv_<guid>.tmp.flac`）へ出力する。「埋め込みアートワークを引き継ぐ」が ON の場合のみ、`TagLibArtworkHelper.TryCopyEmbeddedArtworksToFlac` によって元ファイルの埋め込みピクチャ（SkiaSharp デコード検証通過分）を FLAC へ安全に転写した後、最終出力パスへアトミックに `File.Move` する。
   - ビット深度の「自動」モードでは、プローブ結果が可逆コーデック（`pcm_*`, `alac`, `wavpack`, `ape`, `dsd_*` 等）かつ実効 24-bit 以上の場合のみ 24-bit（`-sample_fmt s32 -bits_per_raw_sample 24`）を維持し、動画音声・非可逆コーデック（`fltp` 含む）・16-bit 以下は 16-bit（`-sample_fmt s16`）へ正規化する。サンプルレート「元のまま」で 655,350 Hz 超（DSD 等）の場合は 44.1 kHz 系列なら 176.4 kHz、それ以外は 192 kHz へ自動フォールバックする。
3. **3 フェーズ変換パイプライン（`IFlacConversionService`）と元ファイル削除の多層安全制御（`IFileDeletionService`）**:
   - バッチ処理を「① `SemaphoreSlim` による並列 FLAC エンコード（同名競合の排他パス予約付き）→ ② `IReplayGainService` + `IFlacTagService` による ReplayGain 算出・タグ書き込み → ③ `FlacConversionRules.CanSafelyDeleteSourceFile` の厳格 3 条件（FFmpeg 成功＆非 0 バイト `.flac` 実在・ReplayGain 選択時は書き込み成功・入出力パス非同一かつ入力非 `.flac`）を満たした項目のみの元ファイル削除」の 3 フェーズで構成する。
   - ごみ箱移動は追加外部パッケージを導入せず、`IFileDeletionService`（`FileDeletionService`）内に Win32 `SHFileOperationW`（32/64-bit 構造体アライメント対応・`FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_WANTNUKEWARNING`）を隠蔽する。
   - `settings.toml` の `[flac_conversion]`（`FlacConversionSettings`）には圧縮率（既定 `8`）・出力先・競合動作・並列数・ReplayGain 設定・削除方式（既定 `RecycleBin`）等を永続化するが、**「元ファイルを削除する」の ON/OFF トグル（`DeleteSourceAfterConversion`）は意図的に永続化対象から除外し、アプリ起動・ダイアログ初期表示時に必ず `false`（OFF）へリセットする。**
4. **モーダル UI と左ペイン D&D 自動連携**:
   - `FlacConversionDialog` / `FlacConversionDialogViewModel` を Avalonia 型非依存の MVVM で構築し、ツールバー「FLAC変換」ボタン（トラック 0 件時も利用可）および左ペイン D&D 時の `MainWindowViewModel.HandleDroppedConvertibleMediaAsync` から起動する。変換完了後は `AutoAppendToTrackList`（既定 ON）に従い生成 `.flac` をそのままトラック一覧へ末尾追加する。

## Considered Options (検討して却下した選択肢)
- **FFmpeg の `-c:v copy` でカバーアートごと変換する案**: 動画ファイル（`.mp4` / `.mkv` 等）を入力した際に H.264/HEVC 等の映像ストリームまで FLAC コンテナへマップしようとしてエンコード失敗やサムネイル誤混入を引き起こすため却下。
- **「元ファイルを削除する」の ON 状態まで `settings.toml` に永続化する案**: 前回削除 ON で作業したことを忘れたまま別フォルダのファイルを D&D 変換した際、意図せず元ファイルを削除してしまうリスクが高いため却下（削除方式［ごみ箱／完全削除］のみ記憶し、実行トグルは毎回明示的に ON にする設計を採用）。
- **ごみ箱移動のために `Microsoft.VisualBasic` アセンブリ参照や外部 NuGet パッケージを追加する案**: .NET 10 単一実行ファイル構成での依存増加を避け、Win32 `shell32.dll` の `SHFileOperationW` P/Invoke を `FileDeletionService` 1 箇所にカプセル化する方が軽量かつ制御が明確であるため却下。

## Consequences (結果・影響)
- **良い点**:
  - ReplayGain 解析と FLAC 変換が単一の `IFfmpegProcessService` と `settings.toml` の FFmpeg パス設定を共有し、保守性とテスト容易性が向上した。
  - 非FLACファイルやフォルダを左ペインへ D&D するだけで「FLAC 変換 → ReplayGain 付与 → ごみ箱移動 → トラック一覧への自動追加」までシームレスに完結する。
  - 一時ファイル出力・3 条件検証・起動時 OFF リセットにより、エラーやキャンセル時に元ファイルが失われない安全性が単体テストで保証される。
- **注意点・トレードオフ**:
  - `FileDeletionService` のごみ箱移動は Windows 専用 API（`SHFileOperationW`）を使用するため、対象 OS（Windows）前提の実装となる（他環境では非対応エラーを返すガードを実装済み）。
