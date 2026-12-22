# 部品管理アプリの開発手順

ここでの作業フォルダーは `lab` です。アプリの目的と受け入れ条件は [PRD](docs/product/prd.md)、API の構成は[バックエンド設計](docs/design/backend-architecture.md)を参照してください。

要望の確認から実装・受け入れ確認までの共通手順は[開発の進め方](docs/development-workflow.md)を参照してください。

## 依存パッケージ

.NET SDK 10.0.4xx（10.0.405 以降）、Node.js 26.x（26.13.1 以降）、npm 11.x を使います。初回や依存パッケージが不足している場合は次のコマンドで復元します。

```powershell
dotnet restore .\Parts.slnx --locked-mode
npm --prefix .\src\frontend ci
```

## ローカルで起動する

**ハンズオンや動作確認では、専用の DB とポートを使います。** 開発用のデータを変えず、通常の API（`5080`）や画面（`5173`）が起動中でも別のポートで試せます。開発用のデータを使う場合だけ、後述の「通常の開発用 DB で起動する」に進みます。

どちらの方法でも、API と画面を別々に起動するため、PowerShell のターミナルを2つ開きます。両方とも `lab` を作業フォルダーにします。

### 専用の DB とポートで動作を確認する

以下では API に `15080`、画面に `15173` を使います。使用中のポートがあれば、`5080` と `5173` 以外の空きポートを選び、以下のコマンドと URL の該当する番号を置き換えてください。

**ターミナル1：API**。一時フォルダーを新しく作り、部品と在庫の DB の保存先を今回の API だけに指定します。

```powershell
$db = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([guid]::NewGuid())) -ErrorAction Stop
dotnet run --project .\src\backend\Api --no-launch-profile -- `
  --urls http://localhost:15080 `
  --ConnectionStrings:Parts "Data Source=$($db.FullName)\parts.db" `
  --ConnectionStrings:Inventory "Data Source=$($db.FullName)\inventory.db"
```

ログの `Parts DB:` と `Inventory DB:` がどちらも新しい一時フォルダーを指し、`Now listening on:` が `http://localhost:15080` になったことを確認してから、次に進みます。

**ターミナル2：画面**。`dev:check` に **API のポート、画面のポート** の順で指定します。画面のポートだけを変えても、通常の起動方法では `/api` のリクエストが開発用の `5080` に届いてしまいます。

```powershell
npm --prefix .\src\frontend run dev:check -- 15080 15173
```

ログの `/api -> http://localhost:15080` がターミナル1の API と一致することを確認します。ブラウザーで `http://localhost:15173/` を開き、メニューから「在庫照会」を選びます。画面が `/api/inventory` を通じて専用の API から在庫を取得するので、一覧が表示されることを確認します。

### 通常の開発用 DB で起動する

この方法では、既定で `src\backend\data` にデータを保存します。まずターミナル1で API を起動し、`http://localhost:5080` で待ち受けることを確認します。

```powershell
dotnet run --project .\src\backend\Api
```

ターミナル2で画面を起動し、ブラウザーで `http://localhost:5173/` を開きます。

```powershell
npm --prefix .\src\frontend run dev
```

### 起動したアプリを終了する

どちらの方法でも、今回起動した画面と API のターミナルでそれぞれ `Ctrl+C` を押し、両方が終了したことを確認します。

## バックアップと復元

Windowsで操作します。先にアプリとDBへのすべての書き込みを停止してください。2つのDBは別々のため、稼働中の保存では業務上同じ時点の組を保証できません。バックアップには業務データが含まれるため、ZIPと作業先の親ディレクトリは操作者がアクセスを管理してください。

保存先の親ディレクトリはあらかじめ用意し、存在しないZIP名を指定します。

```powershell
dotnet run --project .\src\backend\Api --no-launch-profile -- --backup "<部品DBの絶対パス>" "<在庫DBの絶対パス>" "<新しいZIPの絶対パス>"
```

復元先の親ディレクトリを用意し、ローカルの固定NTFS/ReFS上に**まだ存在しない**復元先を指定します。

```powershell
dotnet run --project .\src\backend\Api --no-launch-profile -- --restore "<ZIPの絶対パス>" "<新しい復元先ディレクトリの絶対パス>"
```

成功すると表示されるPowerShellの接続設定を、復元を実行したWindowsユーザーの新しいアプリ起動プロセスに設定します。復元先はそのユーザー専用に保護されるため、別ユーザーで起動する場合はアクセス権を別途管理してください。起動ログで両方の接続先を確認してください。既存DBや既存の復元先は上書きされません。操作後の接続設定は使用したPowerShellセッションに残るため、不要になれば削除してください。

両DBは各128 MiB、ZIPは256 MiBが上限です。現バージョンで検証できない旧形式、不正な内容、部品と在庫の参照不整合などはエラーになります。保存時は元DBを読み書き可能な状態で開くため、SQLiteのWALチェックポイント等によってファイルのバイト列が変わる場合があります。復元前にはZIPを安全に保管し、失敗時のエラーを確認してください。

## 変更を確かめる

業務ルールは .NET の単体テスト、画面と API の間でやり取りする内容は HTTP 経由のテストで確かめます。画面の入力や表示の切り替えもテストし、実際の操作で確かめる点を明記します。

新しいテストも通常のテスト実行で見つかるようにし、次のコマンドでアプリ全体を確認します。

```powershell
dotnet build .\Parts.slnx
.\scripts\Test-WithCoverage.ps1
npm --prefix .\src\frontend run build
npm --prefix .\src\frontend run lint
npm --prefix .\src\frontend test
```

`Test-WithCoverage.ps1` はバックエンドのテストを実行し、Coverlet で計測した Cobertura 結果から HTML レポートを生成します。レポートは `coverage\backend\index.html`、計測結果は `coverage\test-results\` に出力されます。次回実行時はこれらの生成先を作り直します。初回実行時はローカル .NET ツールの復元に NuGet への接続が必要です。`dotnet test .\Parts.slnx` を直接実行した場合はカバレッジを計測しません。

現在カバレッジの対象はバックエンドのみです。フロントエンドのテストは Node.js の組み込みテストランナーで実行します。レポートは実行されたコードの割合を示す指標であり、テストの十分性そのものを保証しません。
