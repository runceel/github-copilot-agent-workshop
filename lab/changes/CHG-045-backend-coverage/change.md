# CHG-045 バックエンドテストカバレッジレポート

## 状態

実装・受け入れ確認済み。

## 目的

バックエンドのテスト実行とカバレッジ計測・HTMLレポート生成を一つの標準コマンドにまとめ、テストカバレッジを確認できるようにする。

## 合意事項

- 通常のテストコマンドは維持し、カバレッジを含めた一括確認には専用の PowerShell スクリプトを使う。
- Coverlet で Cobertura 形式を収集し、ReportGenerator で HTML レポートを生成する。
- テストアセンブリはカバレッジ集計から除外する。
- 生成物は `coverage/` 配下に置き、既存の `.gitignore` の対象とする。
- 最初の対象はバックエンドとし、フロントエンドのテスト・カバレッジ導入は対象外とする。
- テスト実行結果とカバレッジ率は別の品質情報として扱い、未合意の最低率は設定しない。

## 追加の判断

- Coverlet と ReportGenerator のバージョンをプロジェクト依存関係・ローカル .NET ツールとして固定し、実行環境ごとの差を抑える。
- カバレッジスクリプトは前回の専用出力ディレクトリだけを削除してから実行し、古い結果が新しいレポートに混在しないようにする。
- 通常の `dotnet test` は既存どおりの動作を保ち、全体チェックの標準手順をカバレッジスクリプトに切り替える。
- 選定の参考：[Microsoft Learn - Use code coverage for unit testing](https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-code-coverage)。
- 会議記録などの原資料はない。合意事項の出典は本セッションでの利用者との会話。

## 未決事項

- なし。

## 受け入れ確認

- 自動テスト：`.\scripts\Test-WithCoverage.ps1` 成功。APIテスト38件合格、失敗0、スキップ0。テスト本体とReportGeneratorによるHTML生成が連続実行され、`coverage\backend\index.html` と `coverage\backend\Summary.txt` が出力された。
- カバレッジ：バックエンド8アセンブリ、470行を対象に、行カバレッジ97.4%、ブランチカバレッジ90.1%。テストアセンブリと `.g.cs`、`.generated.cs`、`obj` の自動生成コードが集計から除外されていることを確認。
- 全体チェック：`dotnet build .\Parts.slnx` 成功（警告0、エラー0）、`npm --prefix .\src\frontend run build` 成功、`npm --prefix .\src\frontend run lint` 成功。
- 生成されたレポートと Cobertura ファイルは既存の `.gitignore` の `coverage/` ルールで除外されることを確認。`git diff --check` はエラーなし。

## 対象外

- フロントエンドのテスト基盤とカバレッジ計測
- CI でのカバレッジ公開、履歴保存、率のしきい値設定
- 通常の `dotnet test` に対する自動フック

## 出典

- 利用者との会話（本セッション）：テスト実行時にカバレッジを計測・レポート生成する方法の検討、および標準手順への導入依頼。
- 技術的な選択の根拠：[Microsoft Learn - Use code coverage for unit testing](https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-code-coverage)。
- 既存手順：[README.md](../../README.md)、[開発の進め方](../../docs/development-workflow.md)。
