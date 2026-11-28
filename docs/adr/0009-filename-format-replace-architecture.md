# ADR 0009: タグを用いたファイル名一括置換および書式プリセット永続化アーキテクチャ

## Status
Accepted

## Date
2026-11-29

## Context (背景と課題)
- Phase 7 Step 7-4 として、トラックの標準タグ・独自タグと任意の区切り文字列を組み合わせて FLAC ファイル名を一括生成・置換する専用ダイアログ機能と、複数書式プリセットの TOML 永続化が必要となった。
- 従来の自由テキスト書式（`%track% - %title%` 等）では、閉じ記号漏れやエスケープミスによる構文エラーが発生しやすく、また `custom_tags.toml` で定義された表示名（`Label`）との連動も煩雑になる課題があった。
- タグ値（タイトルやアーティスト名）には `/` や `:`、`?` など Windows のファイル名禁止文字が頻繁に含まれるため、安全にファイル名へ変換する仕組みと、重複・既存ファイル衝突を事前検出して事故を防ぐプレビュー機構が必要である。
- ファイル名重複・衝突判定ロジックが `SearchReplaceViewModel` 内に閉じていたため、検索置換機能とファイル名書式置換機能の間で検証ルールを二重管理しない構造にする必要がある。

## Decision (決定事項)
- **順序付きセグメント配列による書式モデル（`Models/FilenameFormatModels.cs`）**:
  - 書式をテキスト構文ではなく `IReadOnlyList<FilenameFormatSegment>`（`StandardTag` / `CustomTag` / `Literal`）として表現し、構文エラーを構造的に排除する。
  - 標準タグは `TrackNo.`・`TrackCount`・`DiscNo.`・`DiscCount`（それぞれゼロ埋め桁数 `なし / 2桁 / 3桁 / 4桁` 対応）、`Title`、`Artist`、`Album`、`AlbumArtist`、`Year`、`Genre`、`Comment`、`Filename`（拡張子除く現在編集中のファイル名）を選択可能とし、`.flac` 拡張子は常に末尾へ自動付与する。
  - 独自タグは `custom_tags.toml` に登録済みの定義から選択する方式とし、UI 上のチップ・サマリー表記は `CustomTagDefinition.DisplayLabel` に連動させる。
- **禁止文字の自動処理モード（`InvalidFileNameCharMode`）**:
  - Windows ファイル名禁止文字（`/ \ : * ? " < > |` および制御文字）の扱いを `ConvertToFullWidth`（全角記号変換・ファイル名書式ダイアログ既定）、`ReplaceWithUnderscore`（`_` 置換）、`Remove`（除去）、`None`（置換せず検証警告・スキップ対象とする・検索・一括置換バー既定）の 4 モードから選択可能とし、書式ダイアログの選択状態を永続化する（Phase 7 Step 7-5 にて既定値見直しおよび検索・一括置換サービスへの共有を反映）。
- **書式プリセット専用 TOML 永続化サービス（`IFilenameFormatPresetService` / `FilenameFormatPresetService`）**:
  - `settings.toml` の肥大化を防ぎ `custom_tags.toml` と同様の独立カタログ運用を可能にするため、実行フォルダ直下の `filename_formats.toml` にプリセット一覧・選択中プリセット ID・禁止文字処理モードを `TomlSettings` で永続化する。
  - ファイル未作成時および破損時は、実用的な標準 4 プリセットへ安全にフォールバックする。
- **ファイル名衝突検出ロジックのドメイン層共通化（`FlacFileNameValidator.DetectConflicts`）**:
  - 全読み込みトラック内での変更後フルパス重複およびディスク上の未読み込み既存ファイルとの衝突判定を `Models/SearchReplaceModels.cs` の `FlacFileNameValidator.DetectConflicts` へ抽出し、`SearchReplaceViewModel` と `FilenameFormatEvaluator.BuildPreviews` の双方で単一実装を共有する。
- **未保存変更（Dirty）としての安全な適用フロー**:
  - ダイアログでの「適用」確定時は実ファイルを直接リネームせず、`CanApply`（変更あり・警告なし）の項目のみ `TrackItemViewModel.FileName` へ反映し、既存の保存／破棄フロー（再生中ファイルのロック解放・再開制御含む）に統合する。

## Considered Options (検討して却下した選択肢)
- `%artist% - %title%` のような自由入力フォーマット文字列をパースする案: ユーザーの手入力ミスやリテラル記号のエスケープ問題が生じるため却下し、選択式セグメントチップ構造を採用。
- プリセット配列を `settings.toml` 内に同居させる案: UI レイアウト設定（高頻度デバウンス更新）とユーザー定義プリセット資産の責務・ライフサイクルが異なるため、`custom_tags.toml` と同じく専用ファイル `filename_formats.toml` として分離。
- タグ値が空のときに前後のリテラル区切り文字をヒューリスティックに自動削除する案: 意図しない文字欠落や予測困難な出力を招くため、シンプル連結とし、ベース名が空になった場合のみバリデーション警告でスキップする方針を採用。

## Consequences (結果・影響)
- 良い点: 構文エラーなしで標準タグ・独自タグ（`Label` 表示連動）・固定文字列・ゼロ埋め桁数を直感的に組み立てられ、禁止文字変換や重複警告プレビューにより安全に一括リネームできる。また衝突判定の共通化により検索置換との一貫性が保証される。
- 注意点: 未定義の独自タグを書式に組み込みたい場合は、先に「定義を登録」または「独自タグを管理」から `custom_tags.toml` へ登録する運用となる。
