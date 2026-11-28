# ADR 0007: トラック一覧 DataGrid のグループ化表示アーキテクチャ

## Status
Accepted

## Date
2026-11-28

## Context (背景と課題)
- Phase 6 Step 6-1（`ARCHITECTURE.md` 記載の残機能）として、トラック一覧 DataGrid に対し、アルバム単位／フォルダ単位／アーティスト単位等でグループ化表示（折りたたみ可・グループヘッダ表示）を切り替えられる機能および `settings.toml` での設定永続化を実装する必要がある。
- 既存のアーキテクチャでは ViewModel 層を Avalonia UI コントロール／コレクション型から疎結合に保っており、`MainWindowViewModel.DisplayedTracks`（`ObservableCollection<TrackItemViewModel>`）を DataGrid の `ItemsSource` へ直接バインドしたうえで、列管理・選択同期・TSV 貼り付けを添付ビヘイビア経由で連携している。
- タグ編集中（セル編集・詳細パネル編集・一括置換・TSV 貼り付け）にグループ所属がリアルタイムで変化して行が別グループへ移動すると、フォーカス喪失や連続入力の中断を引き起こすリスクがある。
- 今回は標準の 7 種（なし／アルバム／フォルダ／アルバムアーティスト／アーティスト／ジャンル／年）のみを UI 選択肢として提供するが、将来的に `custom_tags.toml` の独自タグによるグループ化へも破壊的変更なしで拡張できる論理キー・永続化設計が必要である。

## Decision (決定事項)
- **論理キーおよびメタデータ定義の抽象化（`Models/TrackGridGrouping.cs`）**:
  - UI 非依存の `TrackGridGroupingKind`（`None`, `Album`, `Folder`, `AlbumArtist`, `Artist`, `Genre`, `Year`, および将来拡張用 `CustomTag`）、`TrackGridGroupingKey`（論理キー struct）、`TrackGridGroupingDefinition` を定義する。
  - `settings.toml` の `TrackGrid.GroupBy` 永続化文字列は標準基準に `"None"`, `"Album"`, `"Folder"`, `"AlbumArtist"`, `"Artist"`, `"Genre"`, `"Year"` を使用し、将来の独自タグ基準には `TrackGridColumnId` と統一した `"Custom:<KEY>"` プレフィックス規約を採用する。未対応または不正な設定値が読み込まれた場合は安全に `None` へフォールバックする。
- **アルバムのグループ化キー方針**:
  - `Album` 基準はシンプルに `Album` タグの値のみ（前後の空白トリム、大文字・小文字を区別せず同一グループ化）をキーとし、未設定時は `(アルバム未設定)` として集約する（他基準も同様に未設定専用ラベルへ集約）。
- **`DataGridCollectionView` + 添付ビヘイビアによる MVVM 疎結合連携（`Views/DataGridGroupingBehavior.cs`）**:
  - `MainWindowViewModel.DisplayedTracks` のバインディング構成は維持し、DataGrid が内部生成する `DataGridCollectionView` の `GroupDescriptions` を新規添付ビヘイビア `DataGridGroupingBehavior` から制御する。
  - カスタム `DataGridGroupDescription` 派生クラス（`TrackGridGroupDescription`）を用いて `TrackItemViewModel.GetGroupKey(...)` から表示用グループ名を生成し、`KeysMatch` を `StringComparer.CurrentCultureIgnoreCase` で比較する。
  - グループ化状態管理・コマンド（全展開／全折りたたみ／再整理）・デバウンス付き `settings.toml` 保存は専用 ViewModel `TrackGridGroupingViewModel` へ分離する。
  - `TrackGridColumnSettingsViewModel` と `TrackGridGroupingViewModel` が `settings.TrackGrid` 配下を相互に上書きしないよう、双方とも `AppSettingsService.UpdateAsync` 内で担当フィールド（`Columns` / `GroupBy`）のみを更新する。
- **タグ編集時の再グループ化（リフレッシュ）戦略**:
  - **DataGrid セルの直接編集（行編集確定時）**:
    - `Avalonia.Controls.DataGrid`（12.0.0）の標準仕様により、DataGrid 上のセル編集開始時に `DataGridCollectionView.EditItem()` が開始され、Enter や別行クリック等による行編集確定（`DataGrid.CommitRowEdit()` → `DataGridCollectionView.CommitEdit()`）のタイミングで内部的に `CollectionViewGroupRoot.RemoveItemFromSubgroupsByExhaustiveSearch` → `CollectionViewGroupRoot.AddToSubgroups` が自動実行される。
    - これにより、セル入力中はグループ移動せず、行編集が確定した瞬間に最新のキーで新グループ作成・再配置が行われる（フレームワーク標準の自然な挙動としてそのまま採用する）。
  - **右ペイン（詳細パネル）編集・一括置換・TSV 貼り付け**:
    - `DataGridCollectionView` は各アイテムの `INotifyPropertyChanged` によるライブ再グループ化を行わず、アプリ側からも都度 `CollectionView.Refresh()` を呼ばない。これにより大量編集・連続入力中に意図せず行が別グループへ移動してフォーカスが途切れるのを防ぐ。
  - **アプリ側からの明示的・確定タイミングでの再整理（`RefreshRequested`）**:
    1. ユーザーがグループ化基準を切り替えたとき
    2. ユーザーが手動で「グループを再整理」を実行したとき
    3. タグ保存が完了したとき（1 件以上保存時）および変更を破棄（選択／すべて破棄）したとき
    4. トラック一覧の読み込み・追加読み込み・フィルタ切替で `DisplayedTracks` が更新されたとき
  - 検索ナビゲーション等で折りたたまれたグループ内のトラックが選択された場合、`DataGridSelectionBehavior` が該当グループを自動展開してからスクロールする。

## Considered Options (検討して却下した選択肢)
- `MainWindowViewModel` が `Avalonia.Collections.DataGridCollectionView` を直接保持して `ItemsSource` へ公開する案: ViewModel 層が `Avalonia.Controls.DataGrid` パッケージ型へ直接依存し MVVM の疎結合原則に反するため却下。
- 「アルバム」グループ化のキーを `Album + AlbumArtist` やフォルダ併用とする案: リスト一覧上での直感的な単純さ・視認性を優先し、`Album` タグ単一キー（案 A）を採用（フォルダ単位で見たい場合は `Folder` 基準を選択可能）。
- タグ値変更のたびに `PropertyChanged` で即座に `CollectionView.Refresh()` する案: 編集中に行が別グループへ飛んで連続入力や TSV 貼り付けを妨げるため却下。
- 最初から `custom_tags.toml` の全独自タグをグループ化 UI に並べる案: 今回はスコープを標準 7 種に絞り、モデル層・設定キー規約のみ将来拡張対応（`Custom:<KEY>`）とすることで複雑化を回避。

## Consequences (結果・影響)
- 良い点: 既存の検索フィルタ・列設定・動的独自タグ列ソート・複数行選択・TSV 貼り付けと高い互換性を保ったままグループ化表示を実現できる。編集中に行が飛ばないため大量タグ編集時の操作性を損なわない。将来的に独自タググループ化を追加する際も、UI 選択肢の追加と `CustomTagCatalog` 連動のみで既存設定・モデルを壊さず拡張できる。
- 注意点:
  - DataGrid 上でのセル直接編集は `DataGridCollectionView.CommitEdit()` の標準仕様により行編集確定直後に再配置される一方、右ペイン編集・TSV 貼り付け・一括置換は未保存状態のまま元の位置に留まり、保存・変更破棄または手動「グループを再整理」で反映される（この挙動差は Avalonia DataGrid の `CommitEdit()` 仕様に起因する意図された振る舞い）。
  - **2026-11-29 追記（Phase 7 Step 7-6）**: `TrackGridGroupingViewModel.SyncCustomTagDefinitions`・`DataGridGroupingBehavior`（`Definition` 値等価判定）・ツールバー「グループ」Flyout／右クリックメニューを拡張し、`custom_tags.toml` 定義に連動した `Custom:<KEY>` グループ化基準の UI 選択・Label 変更追従・削除時 `None` フォールバック・起動時復元を解放した。
