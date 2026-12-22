# バックエンド設計：部品管理API

この文書は、[製品要求仕様（PRD）](../product/prd.md)にある機能をバックエンドでどう実現しているかを説明します。プロジェクトの構成と依存関係を示し、処理とデータの流れをたどります。

## 1. 全体の構成

バックエンドは、1つのAPIプロセスの中を「部品」と「在庫」の2つの業務モジュールに分けたモジュラーモノリスです。各モジュールは、クリーンアーキテクチャに沿ってDomain、Application、Infrastructureのプロジェクトに分かれています。

```text
lab
├─ Parts.slnx                         全プロジェクトをまとめたソリューション
├─ src\backend
│  ├─ Api                             起動、DI登録、HTTPエンドポイント
│  ├─ Modules\Parts
│  │  ├─ Parts.Domain                 部品（Part）と入力ルール
│  │  ├─ Parts.Contracts              ほかのモジュールに公開する読み取り契約
│  │  ├─ Parts.Application            部品の一覧・登録・変更の処理
│  │  └─ Parts.Infrastructure         EF Core / SQLite（parts.db）
│  ├─ Modules\Inventory
│  │  ├─ Inventory.Domain             現在庫（StockItem）、取引（StockTransaction）
│  │  ├─ Inventory.Application        在庫照会・取引の処理
│  │  └─ Inventory.Infrastructure     EF Core / SQLite（inventory.db）
│  └─ data                            実行時に作成されるDB（Git管理外）
└─ tests\Api.Tests                    HTTP経由のAPIテスト
```

| プロジェクト | 主な型 | 責務 |
|---|---|---|
| `Api` | `Program`、`PartEndpoints`、`InventoryEndpoints`、`PartApiModels` | 全モジュールを組み立てる唯一の場所。HTTPのURL、要求・応答の形、入力検証、状態コードを決める |
| `Parts.Domain` | `Part` | 部品コードと部品名は必須、分類は未入力なら空、最低在庫数は任意の0以上整数、コード以外の情報を変更可能 |
| `Parts.Contracts` | `IPartCatalog`、`PartSummary` | ほかのモジュールが部品情報と最低在庫数を読むための公開契約 |
| `Parts.Application` | `PartService`、`IPartRepository` | 一覧・1件取得・登録・変更の手順。保存先はインターフェースで受け取る |
| `Parts.Infrastructure` | `PartsDbContext`、`PartRepository`（いずれもinternal） | 部品テーブル、初期データ、重複コードの検出、既存DBのスキーマ更新 |
| `Inventory.Domain` | `StockItem`、`StockTransaction` | 0以上の現在庫と、符号付き増減数を持つ追記型取引 |
| `Inventory.Application` | `InventoryInquiryService`、`InventoryTransactionService`、`IStockRepository` | 部品情報と在庫数の照会、取引の検証と登録 |
| `Inventory.Infrastructure` | `InventoryDbContext`、`StockRepository`（いずれもinternal） | 在庫・取引・移行状態の保存、初期データ |

共通の基盤プロジェクト（SharedKernel）、CQRS、メディエーター、イベントバス、認証は使っていません。2モジュールの規模では、共通化するコードがないためです。

## 2. プロジェクトの依存関係

矢印は「参照する」向きです。各`.csproj`の`ProjectReference`と一致しています。

```mermaid
flowchart TD
    Api --> PartsApp[Parts.Application]
    Api --> PartsInfra[Parts.Infrastructure]
    Api --> InvApp[Inventory.Application]
    Api --> InvInfra[Inventory.Infrastructure]
    PartsInfra --> PartsApp
    PartsApp --> PartsDomain[Parts.Domain]
    PartsApp --> PartsContracts[Parts.Contracts]
    InvInfra --> InvApp
    InvApp --> InvDomain[Inventory.Domain]
    InvApp --> PartsContracts
```

守っている決まりは次のとおりです。

- DomainとContractsは、ほかのプロジェクトもEF CoreもASP.NET Coreも参照しません。
- ApplicationはDomainと契約だけを参照し、データの保存方法を知りません。DIの登録に`Microsoft.Extensions.DependencyInjection.Abstractions`だけを使います。
- EF CoreとSQLiteを参照するのはInfrastructureだけです。両モジュールで同じバージョン（10.0.16）を使います。
- 在庫モジュールが参照できる部品モジュールのプロジェクトは`Parts.Contracts`だけです。`PartsDbContext`や`PartRepository`はinternalなので、在庫モジュールから部品のテーブルを直接読むことはできません。
- 具体的な実装の組み合わせは`Api`の`Program.cs`だけで決めます。

## 3. 処理の流れ

### 3.1 部品の変更

`PUT /api/parts/by-code?code=P-001`の流れです。

1. `PartEndpoints`が要求を`UpdatePartRequest`として受け取ります。部品名は必須で、最低在庫数は省略可能な0以上の整数です。要求に`code`など定義にない項目が含まれていれば、JSONの読み取りで400を返します。
2. `PartService.UpdateAsync`が`IPartRepository.FindAsync`で部品を取得し、`Part.ChangeDetails`で部品名・分類・最低在庫数を変更して保存します。部品がなければ`null`を返し、エンドポイントが404にします。
3. 部品コードを変更する処理は、APIの要求にもDomainにもありません。

部品の登録では、`PartRepository.TryAddAsync`が保存時の一意制約違反を検出し、警告ログを出して`false`を返します。エンドポイントはこれを409にします。部品コードの比較はSQLiteの既定どおり大文字と小文字を区別します。

### 3.2 在庫照会

`GET /api/inventory`の流れです。

```mermaid
sequenceDiagram
    participant UI as 在庫照会画面
    participant Api as InventoryEndpoints
    participant Inq as InventoryInquiryService
    participant Cat as IPartCatalog（部品モジュール）
    participant Stock as IStockRepository（在庫モジュール）
    UI->>Api: GET /api/inventory
    Api->>Inq: ListAsync
    Inq->>Cat: ListAsync（全部品、コード昇順）
    Cat-->>Inq: PartSummary の一覧
    Inq->>Stock: GetQuantitiesByPartCodeAsync
    Stock-->>Inq: 部品コード → 在庫数
    Inq-->>Api: InventoryItem の一覧
    Api-->>UI: partCode, partName, partCategory, quantity, minimumStock, isBelowMinimum
```

- 部品情報は毎回`IPartCatalog`から読むため、部品マスターでの変更がそのまま照会結果に表示されます。
- DBへの問い合わせは、部品の一覧と在庫数の一覧の2回だけです。部品ごとに問い合わせることはありません。
- 照会結果の行は部品モジュールの全部品です。在庫記録のない部品は`quantity`を`null`にします。画面は`null`を「在庫記録なし」、`0`を`0`と表示し、両者を区別します。
- `InventoryInquiryService` は部品全体の在庫数 `quantity` が部品マスターの最低在庫数 `minimumStock` 以下かを判定します。API が返す `isBelowMinimum` が `true` なら画面には「不足」、`false` なら「正常」と表示します。
- 比較できないときは `isBelowMinimum` が `null` になります。最低在庫数が未設定なら状態は「—」、最低在庫数が設定されていて在庫記録がなければ「判定保留」です。
- 部品モジュールにない部品コードの在庫記録は、照会結果に含めません。
- 検索と状態の絞り込みはフロントエンドが取得済みの一覧に対して行います。API契約とDB問い合わせは変更せず、検索は部品コード・部品名・分類の大文字小文字を区別しない部分一致、状態条件は在庫状態との一致です。
- 画面は絞り込み後の一覧から不足部品数を数え、表示中の行をCSV出力します。在庫記録なしと0を区別し、UTF-8 BOM、CSV引用符処理、表計算ソフトの数式対策を適用します。

### 3.3 在庫取引

`POST /api/inventory/{partCode}/transactions`の処理は次のとおりです。

1. `InventoryTransactionService`が部品カタログに部品コードが存在すること、種別・数量が有効であること、在庫調整に理由があることを確認します。出庫入力は正の数量で受け、保存時は負の増減数にします。
2. `StockRepository`はSQLiteの条件付きUPSERTで現在庫を原子的に増減します。新規在庫記録は非負の初期値に限り作成でき、更新後の数量が0未満または`Int32`の上限を超える場合は更新しません。
3. 現在庫の更新と`StockTransactions`への取引追加を、同じDBトランザクションで保存します。履歴の保存に失敗した場合、現在庫の変更もロールバックされます。
4. `GET /api/inventory/{partCode}/transactions`は取引IDの降順で履歴を返します。訂正は理由付きの在庫調整として記録し、元取引への参照は持ちません。
5. 期間絞り込みはフロントエンドが取得済みの部品別履歴に対して行います。開始日・終了日は画面に表示される現地日付として扱い、指定した境界日を含めます。API契約とDB問い合わせは変更しません。
6. 履歴のCSV出力は選択部品の期間絞り込み後の行を対象にし、画面と同じ現地日時を使用します。

### 3.4 倉庫・棚と場所間移動

`/api/warehouses`で倉庫と所属する棚を一覧・登録・名称変更します。`GET /api/inventory/{partCode}/locations`は部品の場所別数量を返します。取引の`shelfId`省略または`null`は未割当です。棚IDは存在を確認し、出庫・調整では対象場所の数量も負にならないよう条件付き更新します。

`POST /api/inventory/{partCode}/transfers`は異なる2場所と正の数量を受け取ります。未割当は`null`で指定します。同一DBトランザクションで移動元を減らし、移動先を増やして、対応する出庫・入庫と移動の対応関係を記録します。どちらかの更新や履歴保存に失敗すれば全体をロールバックします。合計在庫は変わりません。APIの履歴では2取引を1件の`Transfer`として表し、移動元・移動先・移動数を返します。

旧履歴には場所情報がないため`locationKnown`を`false`とし、新しい未割当取引と区別します。履歴表示とCSVは場所、移動先、移動数を表示します。

## 4. データの保存

| モジュール | DBファイル | テーブル | 主キー | 初期データ |
|---|---|---|---|---|
| 部品 | `src\backend\data\parts.db` | `Parts`（`Code`、`Name`、`Category`、`MinimumStock`）、`PartsSchemaMigrations` | `Code` / `Version` | P-001〜P-003 |
| 在庫 | `src\backend\data\inventory.db` | `StockItems`（合計）、`LocationStocks`（場所別）、`StockTransactions`、`TransactionLocations`、`StockTransfers`、`Warehouses`、`Shelves`、`InventorySchemaMigrations` | 部品コード、場所キー、ID、移行バージョン | P-001=24、P-002=500、P-003=0、および開始残高 |

### 4.1 部品と在庫の関係

`StockItems.PartCode` は部品コードを指します。部品を削除したりコードを変更したりできないため、参照先は残ります。モジュールごとにDBを分けた理由と制約は [ADR 0001](../adr/0001-module-data-ownership.md) に記載しています。

在庫数が0未満にならないことはテーブルのCHECK制約（`CK_StockItems_Quantity`）と条件付き更新の両方で守ります。`StockTransactions`には種別、符号付き増減数、自動記録日時、任意の理由を保存します。取引種別と増減数の整合性、および調整理由の必須条件もDBのCHECK制約で守ります。
`LocationStocks`の場所キー0は未割当、それ以外は棚IDです。部品ごとの場所別数量の合計は`StockItems`の数量と一致します。倉庫単位の在庫はありません。

### 4.2 DBの場所と作成

- `Program.cs`は、`ContentRoot`の1つ上の`data`フォルダーをDBの場所にします。`dotnet run --project .\src\backend\Api`で起動すると`ContentRoot`は`src\backend\Api`になるため、どのフォルダーでコマンドを実行してもDBは`src\backend\data`に作成されます。ビルド済みDLLを直接実行するなど別の方法で起動すると`ContentRoot`が変わるため、教材ではこの起動方法だけを前提にします。
- 構成`ConnectionStrings:Parts`、`ConnectionStrings:Inventory`があれば、そちらを使います。テストはこの構成でメモリ内または一時フォルダーのDBに切り替えます。
- 起動時に、使用する接続文字列（DBの絶対パス）をログに出力します。
- 起動時に各モジュールが`EnsureCreated`を実行します。DBファイルがない、またはテーブルが1つもない場合は、テーブルと初期データを作成します。部品モジュールは続けて移行状態テーブルを冪等に用意し、移行バージョン1が未適用なら`Parts.MinimumStock`列を追加します。既存の部品情報を保持したまま列を追加し、移行記録と同じトランザクションで完了します。在庫モジュールは取引・移行状態テーブルを冪等に用意し、移行バージョン1が未適用なら既存の`StockItems`を開始残高取引として一度だけ記録します。移行記録は現在庫と同じDBトランザクションで保存し、以後の起動で新規取引を誤って開始残高として重複登録しません。

`EnsureCreated` は既存の表に列を追加したり、列の定義を変更したりしません。DBを作り直すと保存済みのデータを失うため、データを残して表の構造を変えるには別の処理が必要です。

在庫の移行バージョン2は既存の各`StockItems`を未割当の`LocationStocks`へ一度だけコピーします。数量0の記録も保持し、既存履歴には場所を付けません。移行記録と変更は同じトランザクションに保存します。

### 4.3 バックアップと復元

`Api.Backup`はHTTPエンドポイントを公開せず、起動引数によるコマンドとして動作します。保存時は2つのDBの書き込みロックを取得しSQLite Backup APIでそれぞれをコピーします。ただしDB間に業務トランザクションはないため、両DBの一貫した業務時点を保証するには、事前にアプリと全書き込みを停止する必要があります。

保存・復元とも現バージョンのスキーマ、移行状態、SQLiteの整合性、データと在庫履歴の整合、在庫・履歴の部品参照を検証します。復元はZIPのエントリとサイズ、CRCも検証し、保護された一時ディレクトリから新しいディレクトリへ公開します。旧スキーマを含む未対応形式は拒否します。Windowsでの利用を前提とし、復元先はローカルのNTFSまたはReFSに限定します。DBは各128 MiB、ZIPは256 MiBが上限です。バックアップの保管と復元先親ディレクトリのアクセス管理は操作者の責任です。具体的な手順は[開発手順](../../README.md#バックアップと復元)を参照してください。

在庫のバージョン1形式も検証・復元でき、次回起動時にバージョン2へ移行します。バージョン2では場所別数量、棚参照、移動の対応関係も検証します。

## 5. テスト

`tests\Api.Tests`は`WebApplicationFactory<Program>`でAPIを起動し、HTTP経由で確認します。

| ファイル | 確認すること |
|---|---|
| `PartApiTests.cs` | 必須入力、コード重複、コード変更の拒否、最低在庫数の登録・変更・解除と入力検証、旧DBの列追加とデータ保持 |
| `InventoryApiTests.cs` | 在庫照会と最低在庫数、取引登録と履歴順、マイナス在庫・理由の拒否、旧DBの開始残高移行、再起動後のデータ保持 |
| `ApiFactory.cs` | テストごとに専用のDBへ接続先を切り替える |
| `DatabaseBackupTests.cs`、`DatabaseRestoreTests.cs` | 保存・復元、既存データの保護、不正データの拒否 |
| `WarehouseInventoryTests.cs` | 倉庫・棚、場所別取引・移動、同時操作、旧DB移行、バックアップ・復元 |

テストは手元の`src\backend\data`のDBを使いません。

## 6. 実装していないこと

訂正元取引の関連付けと部品の削除は実装していません。汎用的なEF Core Migrationは導入せず、スキーマ更新はバージョン管理した冪等な初期化処理で行います。[設計案](warehouse-shelf-proposal.md)は検討時の資料であり、現行の仕様はPRDと本書を参照してください。