# ADR 0008: ソリューション構成の標準化（src/ および tests/ ディレクトリ分離）

## Status
Accepted

## Date
2026-11-29

## Context (背景と課題)
- Phase 1〜Phase 6 Step 6-1 までは単一プロジェクトで迅速に開発を進めるため、ソリューション直下にアプリケーション本体の `FLAC Tag Editor.csproj` および `Models/`・`Services/`・`ViewModels/`・`Views/` 等をフラットに配置する構成を採用していた。
- Phase 6 Step 6-2 にて自動テストプロジェクト `tests/FLAC Tag Editor.Tests/` を新設した際、SDK スタイル `.csproj` の既定ワイルドカード収集によって `tests/` 配下のテストコードが本体プロジェクト側にも取り込まれてしまうため、本体側 `FLAC Tag Editor.csproj` に `<DefaultItemExcludes>$(DefaultItemExcludes);tests\**</DefaultItemExcludes>` を設定する暫定回避が必要となっていた。
- 今後、リリース配布準備・インストーラー／パッケージング構成や追加プロジェクトの導入を見据えると、ソリューション直下にドキュメント・構成ファイルとアプリケーション実装コードが混在し続けることは視認性・保守性・MSBuild ワイルドカード境界の観点で課題となる。
- 自動テスト基盤（141 件）が整備され、回帰検証を安全に実行できる段階に到達したため、このタイミングで .NET 標準のディレクトリ構成へ整理することが適切であると判断した。

## Decision (決定事項)
- ソリューション直下を `.NET` 標準の `src/`（プロダクションコード）＋ `tests/`（自動テストコード）分離構成へ再編する。
- アプリケーション本体のプロジェクト一式（`FLAC Tag Editor.csproj`, `App.axaml*`, `Program.cs`, `ViewLocator.cs`, `app.manifest`, `Assets/`, `Messages/`, `Models/`, `Resources/`, `Services/`, `ViewModels/`, `Views/`）を `src/FLAC Tag Editor/` 配下へ移動する。追跡済みファイルは `git mv` を用いて Git 履歴を維持する。
- ソリューションファイル `FLAC Tag Editor.slnx`、ドキュメント（`AGENT.md`, `ARCHITECTURE.md`, `Handover.md`, `HISTORY.md`, `docs/`）、`.gitignore` は引き続きリポジトリルート直下に配置する。
- `FLAC Tag Editor.slnx` 上も物理構成に合わせて `/src/`・`/tests/` ソリューションフォルダを定義し、各プロジェクトを対応フォルダ配下へ登録する（`dotnet sln remove` / `add` により IDE 側のソリューション再認識も確実化する）。
- 本体プロジェクト（`src/FLAC Tag Editor/FLAC Tag Editor.csproj`）では、物理分離により不要となった `<DefaultItemExcludes>$(DefaultItemExcludes);tests\**</DefaultItemExcludes>` を削除し、名前空間の意図を明確にするため `<RootNamespace>FLAC_Tag_Editor</RootNamespace>` を明示する。
- テストプロジェクト（`tests/FLAC Tag Editor.Tests/FLAC Tag Editor.Tests.csproj`）の `ProjectReference` を `..\..\src\FLAC Tag Editor\FLAC Tag Editor.csproj` へ更新する。

## Considered Options (検討して却下した選択肢)
- ルート直下に本体プロジェクトを残し `<DefaultItemExcludes>` で除外を続ける案: 将来ビルドスクリプト・配布用プロジェクト・ツール類をルート配下に追加するたびに除外設定の保守が必要となり、ルート階層の責務も曖昧なまま残るため却下。
- アセンブリ名・プロジェクト名をスペースなしの `FlacTagEditor` へ同時に変更する案: 実行ファイル名、Avalonia XAML の `x:Class` / `avares://` URI、既存ユーザー環境のローカル設定や IDE 構成への破壊的影響が大きく、ディレクトリ整理のスコープを超えるため却下（プロジェクト名および `FLAC_Tag_Editor` 名前空間は維持）。

## Consequences (結果・影響)
- 良い点:
  - リポジトリルートがソリューション定義・ドキュメント・全体構成のみに整理され、`src/`（本体実装）と `tests/`（自動テスト）の物理境界および MSBuild の暗黙ファイル収集スコープが明確に分離される。
  - `<DefaultItemExcludes>` によるワークアラウンドが不要となり、将来 `src/` や `tests/` に別プロジェクトを追加する際も標準的な手順で拡張できる。
  - アセンブリ名・名前空間・`AppContext.BaseDirectory` 基準の設定永続化（`settings.toml` / `custom_tags.toml`）は不変のため、アプリケーションの実行時挙動への影響がない。
- 注意点:
  - プロジェクトファイルのパス変更時は、`FLAC Tag Editor.slnx` の手動書き換えのみでは IDE（JetBrains Rider）が旧パスをキャッシュし続ける場合があるため、`dotnet sln remove` / `add` で再登録するかソリューションを開き直して追従させる必要がある。
