# Azure 構築構成シミュレーション システム

Azure のサービス一覧・利用料を確認し、選んだ構成から公式アイコン入りの構成図を
自動生成して保存する Windows デスクトップアプリケーションです。

- **UI**: C# / .NET 10 / Windows Forms
- **DB**: SQL Server 2022 Express（Windows 認証）
- **外部データ**: Azure 小売価格 API、Azure アーキテクチャアイコン（いずれも認証不要の公開データ）

すべてローカル環境だけで動作確認できます。インターネット接続は機能 (3)(4) の
更新時にだけ使い、取得済みのデータはすべて SQL Server に保持するのでオフラインでも利用できます。

---

## 対象機能

| # | 機能 | 実装箇所 |
|---|------|----------|
| ① | サービス名・機能概要・利用料の一覧表示 | `MainForm` / `ServiceRepository.GetCatalog` |
| ② | 行のダブルクリックで詳細表示 | `ServiceDetailForm` |
| ③ | 最新の Azure サービス情報への更新 | `ServiceCatalogUpdater` / `RetailPriceClient` |
| ④ | 最新の公式アイコンのダウンロード | `IconPackageClient` / `IconPackageInstaller` |
| ⑤ | 選択した構成から構成図を自動作成 | `DiagramBuilder` / `SvgDiagramWriter` / `DiagramForm` |
| ⑥ | 構成図の保存（DB / PNG / SVG） | `ArchitectureRepository` / `DiagramRenderer` |

---

## 必要なもの

| 項目 | 内容 |
|------|------|
| OS | Windows 10 / 11 |
| .NET SDK | .NET 10 以降 |
| SQL Server | SQL Server 2022 Express 以降（既定インスタンス名 `.\SQLEXPRESS`） |
| コマンド | `sqlcmd`（SQL Server Client SDK に同梱） |
| ネットワーク | 機能 (3)(4) を使う場合のみ。`prices.azure.com` と `arch-center.azureedge.net` への HTTPS |

---

## セットアップ

### 1. データベースを作る

```bash
pwsh -File db/deploy.ps1
```

`GcpConfigSimDb` を作成し、17 分類・9 リージョン・**76 サービス**（日本語の機能概要つき）を投入します。

> `01_schema.sql` はテーブルを作り直すため、2 回目以降の実行では確認を求めます。
> 取得済みの価格・アイコン・保存済み構成を残したままマスターだけ更新する場合は
> `pwsh -File db/deploy.ps1 -SeedOnly` を使ってください。

接続先を変える場合:

```bash
pwsh -File db/deploy.ps1 -Server "localhost\SQLEXPRESS02" -Database "GcpConfigSimDb"
```

### 2. ビルドする

```bash
dotnet build GcpConfigSim.slnx
```

### 3. 接続文字列を確認する

`src/GcpConfigSim.App/appsettings.json`（実行ファイルと同じ場所にコピーされます）

```json
{
  "ConnectionString": "Server=.\\SQLEXPRESS;Database=GcpConfigSimDb;Integrated Security=true;TrustServerCertificate=true;",
  "WorkRoot": "",
  "DefaultRegion": "japaneast",
  "DefaultCurrency": "JPY"
}
```

`WorkRoot` を空にすると `%LOCALAPPDATA%\GcpConfigSim` 配下にアイコンと書き出しファイルを置きます。

### 4. 起動する

開発中は次のコマンドで起動します。

```bash
dotnet run --project src/GcpConfigSim.App
```

**デスクトップにショートカットを作る**場合は次を実行します。
Release 構成での発行、アイコンの生成、ショートカットの作成までを行います。

```bash
pwsh -File build/create-shortcut.ps1
```

| 操作 | コマンド |
|------|----------|
| 発行済みの `publish/` をそのまま使う | `pwsh -File build/create-shortcut.ps1 -NoPublish` |
| ショートカット名を変える | `pwsh -File build/create-shortcut.ps1 -Name "任意の名前"` |
| ショートカットを削除する | `pwsh -File build/create-shortcut.ps1 -Remove` |

ショートカットは `publish\GcpConfigSim.App.exe` を、作業フォルダーを `publish` にして起動します
（`appsettings.json` を同じ場所から読むため）。
アイコンはこのアプリ用に描いた図柄で、Microsoft の公式アイコンは使っていません
（公式アイコンはアーキテクチャ図での利用が前提で、製品自身のアイコンには使えないため）。

### 5. 最新データを取り込む（初回のみ）

起動したら、この順で実行してください。

1. **[(4) 公式アイコン取得]** — 約 1 MB の ZIP を取得し、714 件の SVG を DB とローカルへ展開します（30 秒程度）
2. **[(3) 最新情報に更新]** — 選択中リージョンとグローバル課金分の価格を取得します（2〜3 万件 / 1 分程度）

どちらも進捗ダイアログで中断でき、結果は [データ] > [更新履歴] に残ります。

---

## 使い方

### ① サービス一覧

起動直後に表示されます。**サービス名 / 分類 / 機能概要 / 代表 SKU / 利用料（単価）/ 単位 / 月額概算 /
利用料 (USD) / 月額概算 (USD) / 価格件数 / アイコン** を一覧します。

- 上部でリージョン・通貨・分類・キーワードを切り替えると即座に絞り込まれます
- 「価格ありのみ」で、価格が取得済みのサービスだけに絞れます

**USD の併記について** — Azure の定価は USD 建てで決まり、円価格はその換算値にあたります。
根拠が追えるよう、表示通貨（既定は JPY）と USD の両方を常に並べて表示します。
一覧・選択リスト・構成図・保存済み構成のいずれにも併記されます。
表示通貨を USD にしたときは重複するため併記欄は隠れます。

### ② サービス詳細

**一覧の行をダブルクリック**すると詳細画面が開きます。

- アイコン・機能概要・詳細説明・公式ドキュメントリンク
- そのサービスの**全メーターの価格一覧**（SKU・製品名・課金種別・予約期間・単価・単位・適用開始日）
- 価格行をダブルクリックすると、その SKU と課金単位が既定値に取り込まれます
- 機能概要・説明・既定値はその場で編集して保存できます
- [アイコンを変更] から公式アイコン 714 件を検索して差し替えられます

### ③ 最新の Azure サービス情報に更新

Azure 小売価格 API から、選択中リージョンとグローバル課金分の価格を
**表示通貨と USD の両方**で取得します（東日本の場合およそ 56,000 件 / 58 ページ / 50 秒）。

- 既知のサービスは**日本語の機能概要を保持したまま**、分類と価格だけを更新します
- 未登録のサービスは自動で追加され、機能概要は空のまま「未登録」と表示されます（詳細画面から入力できます）

### ④ 最新の公式アイコンを取得

Microsoft が公開している Azure アーキテクチャアイコンの ZIP を取得し、展開して DB に取り込みます。

- 版数は URL を上下に探索して自動判定します（確認時点の最新は V24 / 714 件）
- 取り込み後、`icon_key` の一致でサービスへ自動割り当てします（76 件中 75 件が自動一致）

### ⑤ 構成図の自動作成

一覧の **[選択]** 列にチェックを付け、**[(5) 構成図を作成]** を押します。

分類に割り当てられた段（レイヤー）に従って自動配置します。

| 段 | 内容 |
|----|------|
| 0 | エッジ / コンテンツ配信 |
| 1 | ネットワーク |
| 2 | コンピューティング / アプリケーション |
| 3 | データ |
| 4 | 統合 / AI / IoT |
| 5・6 | ID・セキュリティ / 運用管理（右側の「横断的サービス」帯） |

隣り合う段は、横位置がいちばん近いノードどうしを自動で接続します。
入力線が付かないノードが残らないよう、下段側からも補います。

構成図の画面では次の操作ができます。

- 左の表で**表示名・SKU・単価・月間使用量・数量**を直接編集 → 月額と図が即座に更新されます
- 右クリックで「構成から外す」「上の段へ移動」「下の段へ移動」
- 配置を「階層」「グリッド」で切り替え、[再レイアウト] で配置し直し
- 表示倍率（全体表示 / 50〜200%）

### ⑥ 構成図の保存

| 保存先 | 内容 |
|--------|------|
| **データベース** | ヘッダー・ノード座標・接続線・月額合計を保存。[保存済み構成] から開き直せます |
| **PNG** | 2 倍解像度のビットマップ。どのアプリにも貼れます |
| **SVG** | 公式アイコンの SVG をそのまま入れ子で埋め込みます。ブラウザーや図ツールで開けます |
| **EMF** | Windows の拡張メタファイル。**Word / Excel / PowerPoint に図形として貼れ、拡大・印刷しても劣化しません** |
| **図をコピー** | クリップボードへ載せます。Word / Excel にそのまま貼り付けられます |

書き出したファイルのパスとサイズは履歴として残り、[保存済み構成] 画面から確認できます。

#### Word / Excel の資料に貼る

**[図をコピー] を押して、Word や Excel で貼り付け**るのが最も簡単です。
ファイルとして残す場合は **EMF** を選んでください。

3 形式とも Word / Excel へ挿入できることを実機で確認しています
（`build/check-office-paste.ps1`、`build/check-clipboard-paste.ps1`）。
いずれも同じ物理サイズ（Excel で 750 × 950 pt）で貼り付きます。

| 形式 | 拡大時 | 貼り付け先 |
|------|--------|-----------|
| EMF | 劣化しない | Word / Excel / PowerPoint |
| SVG | 劣化しない | Word / Excel（Microsoft 365）、ブラウザー、図ツール |
| PNG | 粗くなる | すべて |

クリップボードには拡張メタファイル（図形）とビットマップの両方を載せているため、
貼り付け先が扱える方を自動で選びます。

---

## 動作確認

### 単体テスト・結合テスト（159 件）

```bash
dotnet test tests/GcpConfigSim.Tests/GcpConfigSim.Tests.csproj
```

`GcpConfigSimDb_Test` を自動で作成・削除します（本番の `GcpConfigSimDb` には触れません）。

| 分類 | 件数 | 内容 |
|------|------|------|
| 構成図の生成 | 23 | 配置・重なり・接続・費用計算・折り返し・階層とグリッドの往復 |
| USD 併記 | 14 | 両通貨の計算・描画・保存と読み戻し |
| 描画 / 書き出し | 20 | SVG の妥当性・id 衝突・PNG 解像度と DPI・EMF がベクターであること |
| SVG / 文字組み | 21 | id 付け替え・寸法解析・折り返し・金額表記 |
| Azure API | 29 | クエリ組み立て・ページング・エラー処理・アイコン名解析 |
| SQL Server | 26 | 一覧・絞り込み・代表価格・構成の保存と読み戻し・アイコンの再取り込み |
| 設定ファイル | 3 | `appsettings.json` が JSON として読め、接続文字列が解釈できる |

### 通し検証（Core の機能 ③④⑤⑥ を実際に実行）

```bash
dotnet run --project tools/GcpConfigSim.Verify -- build/verify
```

アイコンの取得、価格の更新、構成図の生成、DB 保存、PNG / SVG 書き出しまでを通して実行し、
`build/verify/` に成果物を残します。特定の工程だけ実行する場合は末尾に `icons` / `prices` を指定します。

### 画面確認（スクリーンショットの取得）

```bash
dotnet run --project tools/GcpConfigSim.UiSmoke -- build/screenshots
```

全 6 画面を実際に開いて操作し、`build/screenshots/` に PNG を保存します。
あわせて、利用者がボタンを押したときにだけ通る次の経路も実機で確認します。

| 確認項目 | 内容 |
|----------|------|
| (4) アイコン取得の実行 | 進捗ダイアログ経由で最後まで実行し、取り込み件数を確認 |
| (3) 価格更新の実行 | 同上。更新履歴に成功が記録されることを確認 |
| 更新処理の中断 | [中断] を押してから 10 秒以内に停止して閉じることを確認 |
| 更新処理の失敗通知 | 例外が呼び出し側へ伝わることを確認 |
| 画面の応答性 | 更新中に UI が 1.5 秒を超えて固まらないことを計測 |
| (6) 保存と書き出し | 画面から DB 保存・PNG / SVG / EMF 書き出しを行い、読み戻して照合 |
| クリップボード | [図をコピー] 後に拡張メタファイルとビットマップが載っていること |

---

## プロジェクト構成

```
gcp-config-simulator/
├─ GcpConfigSim.slnx
├─ db/
│  ├─ 01_schema.sql          テーブル・ビュー定義
│  ├─ 02_seed.sql            分類・リージョン・76 サービスのマスター
│  ├─ 03_migration_emf.sql   既存 DB へ EMF 書き出しを許可する差分
│  ├─ 04_migration_base_currency.sql  既存 DB へ USD 併記用の列を足す差分
│  └─ deploy.ps1             配置スクリプト
├─ src/
│  ├─ GcpConfigSim.Core/   ドメイン・データアクセス・API 連携・構成図エンジン
│  │  ├─ Models/             マスター / アイコン / 構成のモデル
│  │  ├─ Data/               SQL Server へのリポジトリ
│  │  ├─ GcpApi/           小売価格 API・アイコンパッケージの取得
│  │  ├─ Diagram/            配置と接続の自動生成
│  │  └─ Rendering/          SVG 組み立て・ラスタライズ・書き出し
│  └─ GcpConfigSim.App/    Windows Forms の画面
├─ tests/GcpConfigSim.Tests/
├─ tools/
│  ├─ GcpConfigSim.Verify/   通し検証（コンソール）
│  └─ GcpConfigSim.UiSmoke/  画面確認とスクリーンショット取得
├─ build/
│  ├─ make-icon.ps1               アプリアイコン (app.ico) の生成
│  ├─ create-shortcut.ps1         発行とデスクトップショートカットの作成
│  ├─ check-office-paste.ps1      書き出した図の Word / Excel への挿入確認
│  └─ check-clipboard-paste.ps1   クリップボード経由の Excel 貼り付け確認
└─ docs/設計書.md
```

---

## 利用料の扱いについて

一覧と構成図に表示される金額は、**Azure 小売価格 API が返す公開単価をもとにした概算**です。

```
月額概算 = 代表メーターの単価 × 月間使用量 × 数量
```

代表メーターは、表示通貨と USD のそれぞれについて次の順で選びます。

1. 選択中リージョンの価格（無ければグローバル課金分）
2. サービスの**既定の課金単位と一致する**メーター
3. 既定 SKU と一致するメーター
4. Spot / 低優先度**でない**メーター
5. 単価が 0 でないメーター
6. 最安のメーター

この順序は、たとえば「1 GB あたりの単価 × 730 時間」のような意味の通らない計算を避けるためのものです。
初期データの 76 サービスは、すべて実在するメーターの課金単位・SKU 名に合わせてあります。

両通貨で同じ規則を使うため、同じメーターが選ばれます。
東日本での実測では、全サービスで JPY / USD の比がおよそ 159.3 で一致しました。

次の点で実際の請求額とは異なります。

- 段階課金（使うほど単価が下がる区分）を考慮していません
- 予約インスタンス・Savings Plan・Azure Hybrid Benefit・EA/CSP の割引を含みません
- 無償利用枠を差し引いていません
- ライセンス課金のサービス（Microsoft Entra ID など）は小売価格 API に掲載がないため 0 円になります

見積もりの根拠として使う場合は、[Azure 料金計算ツール](https://azure.microsoft.com/ja-jp/pricing/calculator/)
での確認を併用してください。

---

## 出典

| 内容 | URL |
|------|-----|
| Azure 小売価格 API | <https://learn.microsoft.com/ja-jp/rest/api/cost-management/retail-prices/azure-retail-prices> |
| Azure アーキテクチャアイコン | <https://learn.microsoft.com/ja-jp/azure/architecture/icons/> |

アイコンは Microsoft のアイコン利用条件に従ってください（アーキテクチャ図での利用は許諾されていますが、
改変や製品ロゴとしての利用には制限があります）。
