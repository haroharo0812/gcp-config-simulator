# Google Cloud 構築構成シミュレーション システム

Google Cloud のサービス一覧・利用料を確認し、選んだ構成から公式アイコン入りの構成図を
自動生成して保存する Windows デスクトップアプリケーションです。

- **UI**: C# / .NET 10 / Windows Forms
- **DB**: SQL Server 2022 Express（Windows 認証）
- **外部データ**: Cloud Billing Catalog API（**API キーが必要**）、Google Cloud 公式アイコン（認証不要）

すべてローカル環境だけで動作確認できます。インターネット接続は機能 (3)(4) の
更新時にだけ使い、取得済みのデータはすべて SQL Server に保持するのでオフラインでも利用できます。

> 同じ作りの Azure 版・AWS 版が `../azure-config-simulator` と
> `../aws-config-simulator` にあります。データベースも実行ファイルも別々なので、
> 3 つを同時に入れて使い分けられます。

---

## Azure 版・AWS 版との違い（先に読んでください）

**Google Cloud には、認証なしで使える料金 API がありません。**
Azure の小売価格 API と AWS の Price List Bulk API は誰でも叩けますが、
Cloud Billing Catalog API は API キーを要求します（キーの作成と利用は無料）。

そのため、このアプリでは次のようになります。

| 機能 | API キーなし | API キーあり |
|------|-------------|-------------|
| ① サービス一覧 | 動く（利用料の列は空欄） | 動く |
| ② サービス詳細 | 動く | 動く |
| ③ 最新の利用料に更新 | **実行できない** | 動く |
| ④ 公式アイコンの取得 | 動く | 動く |
| ⑤ 構成図の自動作成 | 動く（月額は 0） | 動く |
| ⑥ 構成図の保存 | 動く | 動く |

キーの取得手順はアプリの `[ファイル] > [Cloud Billing API キーの設定]` に
画面として出ます。キーは接続先データベースの `m_app_setting` に平文で保存するので、
共用の DB では取り扱いに注意してください。

---

## 対象機能

| # | 機能 | 実装箇所 |
|---|------|----------|
| ① | サービス名・機能概要・利用料の一覧表示 | `MainForm` / `ServiceRepository.GetCatalog` |
| ② | 行のダブルクリックで詳細表示 | `ServiceDetailForm` |
| ③ | 最新の利用料への更新 | `GcpCatalogUpdater` / `GcpBillingClient` |
| ④ | 最新の公式アイコンのダウンロード | `GcpIconPackageClient` / `GcpIconPackageInstaller` |
| ⑤ | 選択した構成から構成図を自動作成 | `DiagramBuilder` / `SvgDiagramWriter` / `DiagramForm` |
| ⑥ | 構成図の保存（DB / PNG / SVG / EMF） | `ArchitectureRepository` / `DiagramRenderer` |

---

## 必要なもの

| 項目 | 内容 |
|------|------|
| OS | Windows 10 / 11 |
| .NET SDK | .NET 10 以降 |
| SQL Server | SQL Server 2022 Express 以降（既定インスタンス名 `.\SQLEXPRESS`） |
| コマンド | `sqlcmd`（SQL Server Client SDK に同梱） |
| ネットワーク | 機能 (3)(4) を使う場合のみ。`cloudbilling.googleapis.com` と `cloud.google.com` への HTTPS |
| API キー | 機能 (3) を使う場合のみ。Cloud Billing API の API キー（無料） |

---

## セットアップ

### 1. データベースを作る

```bash
pwsh -File db/deploy.ps1
```

`GcpConfigSimDb` を作成し、17 分類・10 リージョン・**62 サービス**（日本語の機能概要つき）を投入します。

> `01_schema.sql` はテーブルを作り直すため、2 回目以降の実行では確認を求めます。
> 取得済みの価格・アイコン・保存済み構成を残したままマスターだけ更新する場合は
> `pwsh -File db/deploy.ps1 -SeedOnly` を使ってください。
> `-SeedOnly` では登録済みの API キーは消えません。

すでに古い版で作った DB がある場合は、`db/03_migration_emf.sql` 以降の移行スクリプトを
順に流してください。`05_migration_price_type.sql` と `06_migration_price_precision.sql` は
利用料の表示に直接効くので、流し忘れると一覧の利用料が空欄または 0 になります。

### 2. ビルドする

```bash
dotnet build GcpConfigSim.slnx
```

### 3. 接続文字列を確認する

`src/GcpConfigSim.App/appsettings.json`（発行後は `publish/appsettings.json`）を見ます。

```json
{
  "ConnectionString": "Server=.\\SQLEXPRESS;Database=GcpConfigSimDb;Integrated Security=true;TrustServerCertificate=true;",
  "WorkRoot": "",
  "DefaultRegion": "asia-northeast1",
  "DefaultCurrency": "JPY"
}
```

> `Server=.\SQLEXPRESS` の `\` は JSON では `\\` と 2 個書きます。1 個だと
> JSON として壊れ、ビルドは通るのに起動時だけ失敗します。テストで検査しています。

### 4. 起動する

```bash
dotnet run --project src/GcpConfigSim.App
```

デスクトップにショートカットを作る場合:

```bash
pwsh -File build/create-shortcut.ps1
```

Release 構成で `publish/` に発行し、アイコンを生成して
`Google Cloud 構築構成シミュレーター.lnk` をデスクトップに置きます。
発行済みのものを使い回すなら `-NoPublish`、消すなら `-Remove` を付けます。

### 5. 最新データを取り込む（初回のみ）

アプリを起動して次の順に実行します。

1. `[データ] > [最新の公式アイコンを取得]` — 約 2.2MB の ZIP を取得し、216 件のアイコンを取り込みます（10 秒前後）
2. `[ファイル] > [Cloud Billing API キーの設定]` — キーを入れて `[保存して接続確認]`
3. `[データ] > [最新の利用料に更新]` — 選択中リージョンの価格を取り込みます

1 と 3 は進捗ダイアログが出て、途中で中止できます。

#### API キーの取り方

1. Google Cloud コンソール（console.cloud.google.com）にサインインし、プロジェクトを選ぶ
2. `[API とサービス] > [ライブラリ]` で「Cloud Billing API」を検索し、`[有効にする]`
3. `[API とサービス] > [認証情報] > [認証情報を作成] > [API キー]`
4. `[キーを制限]` の「API の制限」で Cloud Billing API だけを指定する（推奨）
5. アプリの `[ファイル] > [Cloud Billing API キーの設定]` に貼り付ける

---

## 使い方

### ① サービス一覧

起動すると全サービスが分類順に並びます。上部で次を切り替えられます。

- **リージョン** — 代表価格を引くリージョン（既定は東京 `asia-northeast1`）
- **通貨** — `JPY` / `USD` / `EUR`（Cloud Billing API が換算して返します）
- **分類** — エッジ / ネットワーク / コンピューティング / …
- **検索** — サービス名・機能概要・分類の部分一致
- **価格ありのみ** — 価格が取り込めているサービスだけを残します

Google Cloud の定価は USD 建てで決まり、円価格は換算値にあたります。
表示通貨に JPY を選ぶと、右側に USD 建ての単価と月額も併記します。

### ② サービス詳細

行をダブルクリックすると詳細画面が開きます。

- 機能概要・説明・公式ドキュメントへのリンク
- そのリージョンで取り込んだ価格の一覧（従量課金を上に、単価の安い順）
- 機能概要・説明・既定 SKU・既定の課金単位・既定使用量の編集と保存

編集した内容は `m_service` に保存され、機能 (3) を実行しても
日本語の機能概要は上書きされません。

### ③ 最新の利用料に更新

Cloud Billing Catalog API から、選択中リージョンとグローバル課金分の価格を取り込みます。

- **API キーが必要です。** 未設定なら設定画面へ誘導します
- まず課金対象サービスの一覧（`services`）を取り、次にサービス単位で SKU（`skus`）を辿ります
- 突き合わせはサービスの表示名（`displayName`）で行います。
  シードの `m_service.service_name` にこの表示名を入れてあります
- Networking のように 1 つの課金サービスを複数のマスター行が共有する場合
  （VPC / Cloud NAT / ネットワーク下り）は、取得を 1 回で済ませて
  共有する行すべてに同じ SKU を入れ、どれを代表にするかは `default_unit` で決めます
- 段階料金は最初の区分（`startUsageAmount` が最小のもの）を代表として採ります
- 確約利用（`Commit1Yr` など）とプリエンプティブは既定では取り込みません
- 1 サービスあたりの取り込み SKU 数に上限（既定 5,000、設定 `MaxSkusPerService`）があります
- 既存のサービスは価格だけを更新し、日本語の機能概要は残します

### ④ 最新の公式アイコンを取得

Google が公開している公式アイコンの ZIP を取得し、展開して DB に取り込みます。

配布 URL は固定（`https://cloud.google.com/static/icons/files/google-cloud-icons.zip`）で、
版数が URL に入りません。このため配布物の更新日時（`Last-Modified`）を版として扱います。

ZIP は `<名前>/<名前>.svg` と `<名前>/<名前>.png` の対で入っています。
構成図ではどの倍率でも劣化しない SVG を使うので、SVG だけを取り込みます（216 件）。
フォルダー名から作った照合キーで `m_service.icon_key` と突き合わせ、
62 サービスすべてに自動で割り当てます。

### ⑤ 構成図の自動作成

一覧で行のチェックを入れ、`[この構成で構成図を作成]` を押します。

- 分類ごとの **段**（`layer_no`）にサービスを並べます
- 上の段から下の段へ接続線を引きます
- ID・セキュリティ / 運用管理のサービスは右側の「横断的サービス」枠にまとめます
- 各ノードに代表 SKU・既定使用量・月額概算を表示します

構成図画面では次ができます。

- ノードの数量（台数）を変えて月額概算を再計算
- 配置方式の切り替え（段組み / 格子）
- 構成名を付けて保存

### ⑥ 構成図の保存

- **データベース** — 構成名・リージョン・通貨・ノード・接続線・月額をまとめて保存し、
  `[構成] > [保存済みの構成を開く]` から読み戻せます
- **PNG** — 2 倍解像度のビットマップ
- **SVG** — 公式アイコンの SVG をそのまま埋め込んだベクター画像
- **EMF** — Word / Excel / PowerPoint に貼るための拡張メタファイル

#### Word / Excel の資料に貼る

構成図画面の `[クリップボードにコピー]` は、拡張メタファイル（`CF_ENHMETAFILE`）と
ビットマップ（`CF_DIB`）の両方をクリップボードに載せます。
Word・Excel・PowerPoint は拡張メタファイルを優先して受け取るため、
貼り付けた後に拡大しても文字や線がぼけません。

ファイルで渡す場合は `[名前を付けて保存]` で `.emf` を選びます。
Word の `[挿入] > [画像] > [このデバイス]` からそのまま挿入できます。

---

## 動作確認

### 単体テスト・結合テスト（170 件）

```bash
dotnet test tests/GcpConfigSim.Tests
```

| 範囲 | 件数の目安 | 内容 |
|------|-----------|------|
| リポジトリ | 40 | 一覧の絞り込み・代表価格の選び方・構成の保存と読み戻し |
| Cloud Billing API | 43 | URL 組み立て・ページング・SKU の展開・金額の桁・サービスの突き合わせ |
| 構成図 | 30 | 配置・接続・費用計算・格子配置 |
| 描画 | 25 | SVG 生成・ID 衝突の回避・文字の折り返し |
| 基準通貨 | 18 | 表示通貨と基準通貨の併記 |
| 設定ファイル | 4 | `appsettings.json` の妥当性 |

通信はすべて差し替えたハンドラーで行うため、テストの実行に API キーは要りません。
SQL Server に接続できない環境では、DB を使うテストは理由を示して失敗します
（`ACS_TEST_SERVER` でサーバー名を変えられます）。
テスト用 DB は `GcpConfigSimDb_Test` を作って使い、終了時に削除します。

### 通し検証（Core の機能 ③④⑤⑥ を実際に実行）

```bash
dotnet run --project tools/GcpConfigSim.Verify -- <出力フォルダー> [icons] [prices] [app]
```

引数を省略するとすべて実行します。API キーが未設定のときは (3) だけ
`[SKIP]` と表示して見送り、他はそのまま検証します。

### 画面確認（スクリーンショットの取得）

```bash
dotnet run --project tools/GcpConfigSim.UiSmoke -- build/screenshots
```

各画面を実際に表示して操作し、`build/screenshots/` に PNG を残します。
API キーが未設定のときは、(3) の実行に代えて案内画面を確認します。

---

## プロジェクト構成

```
gcp-config-simulator/
├── GcpConfigSim.slnx
├── db/
│   ├── 01_schema.sql                    テーブル・ビュー・索引
│   ├── 02_seed.sql                      分類・リージョン・62 サービス
│   ├── 03_migration_emf.sql             書き出し形式に EMF を追加
│   ├── 04_migration_base_currency.sql   基準通貨の併記
│   ├── 05_migration_price_type.sql      price_type を OnDemand に
│   ├── 06_migration_price_precision.sql 単価の桁を 28,12 に
│   └── deploy.ps1
├── src/
│   ├── GcpConfigSim.Core/
│   │   ├── GcpApi/      Cloud Billing API・アイコン ZIP の取得と取り込み
│   │   ├── Data/        リポジトリ
│   │   ├── Diagram/     構成図の組み立て
│   │   ├── Models/      モデル
│   │   └── Rendering/   SVG / PNG / EMF の生成
│   └── GcpConfigSim.App/
│       ├── Forms/       画面（ApiKeyForm を含む）
│       └── appsettings.json
├── tests/GcpConfigSim.Tests/
├── tools/
│   ├── GcpConfigSim.Verify/    通し検証
│   └── GcpConfigSim.UiSmoke/   画面確認
├── build/
│   ├── make-icon.ps1           アプリのアイコン生成
│   ├── create-shortcut.ps1     発行とショートカット作成
│   └── screenshots/            画面確認の出力
└── docs/設計書.md
```

---

## 利用料の扱いについて

一覧と構成図に表示される金額は、**Cloud Billing Catalog API が返す公開単価をもとにした概算**です。

```
月額概算 = 代表 SKU の単価 × m_service.default_monthly_units × ノードの数量
```

`default_monthly_units` はサービスごとの既定使用量です（例: 時間課金なら 730 時間、
ストレージなら 1,000GiB）。詳細画面から変更できます。

次のものは含みません。

- 確約利用割引（CUD）・継続利用割引（SUD）・プリエンプティブ / Spot VM の割引
- 無料枠、段階料金の 2 段目以降
- リージョン間・インターネットへの下り通信（`ネットワーク下り(外向き)` を明示的に選んだ場合を除く）
- 課金単位が複数あるサービスの 2 つ目以降の SKU
  （例: Cloud SQL は vCPU 時間のみで、メモリとストレージは含みません）
- 販売パートナー経由の個別契約による割引

見積もりの根拠として使う場合は、
[Google Cloud 料金計算ツール](https://cloud.google.com/products/calculator)
で再計算してください。

### 金額の桁について

Cloud Billing API は金額を整数部（`units`）と 10 億分の 1 単位の小数部（`nanos`）に
分けて返します。1 リクエスト 0.0000004 のような単価があるため、
DB の単価列は `DECIMAL(28,12)` にしてあります。
`DECIMAL(19,6)` のままだと 0 に丸まり、月額概算まで 0 になります。

---

## 出典

| データ | URL |
|--------|-----|
| Cloud Billing Catalog API | <https://cloud.google.com/billing/docs/reference/rest/v1/services.skus/list> |
| API キーの作成 | <https://cloud.google.com/docs/authentication/api-keys> |
| Google Cloud 公式アイコン | <https://cloud.google.com/icons> |

公式アイコンは Google の利用条件に従ってアーキテクチャ図の中でのみ使用しています。
アプリ自身のアイコンには使わず、`build/make-icon.ps1` で描いた図柄を使っています。
