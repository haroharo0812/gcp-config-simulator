/* ============================================================
   GcpConfigSimDb : seed master data

   service_name には Cloud Billing Catalog API の displayName を入れる。
   オンライン更新はこの値でマスターと SKU を突き合わせる。
   icon_key は公式アイコン (<名前>/<名前>.svg) を正規化した値。
   ============================================================ */
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

USE [$(DbName)];
GO

SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

/* ---------- m_app_setting ---------- */
MERGE dbo.m_app_setting AS t
USING (VALUES
    (N'BillingApiBaseUrl', N'https://cloudbilling.googleapis.com/v1', N'Cloud Billing Catalog API のエンドポイント'),
    (N'BillingApiKey',     N'',          N'Cloud Billing API の API キー。未設定だと (3) の更新は実行できない'),
    (N'IconZipUrl',        N'https://cloud.google.com/static/icons/files/google-cloud-icons.zip', N'公式アイコンZIPのURL'),
    (N'DefaultCurrency',   N'JPY',       N'既定の通貨コード'),
    (N'BaseCurrency',      N'USD',       N'併記する基準通貨(Google の定価は USD 建て)'),
    (N'DefaultRegion',     N'asia-northeast1', N'既定のリージョン'),
    (N'HoursPerMonth',     N'730',       N'月額換算に用いる時間数'),
    (N'MaxSkusPerService', N'5000',      N'1サービスあたりに取り込む SKU の上限')
) AS s (setting_key, setting_value, remarks)
ON t.setting_key = s.setting_key
WHEN MATCHED THEN UPDATE SET t.remarks = s.remarks, t.updated_at = SYSDATETIME()
WHEN NOT MATCHED THEN INSERT (setting_key, setting_value, remarks) VALUES (s.setting_key, s.setting_value, s.remarks);
GO

/* API キーは利用者が入れるものなので、既存値があれば上書きしない */
UPDATE dbo.m_app_setting
SET setting_value = N''
WHERE setting_key = N'BillingApiKey' AND setting_value IS NULL;
GO

/* ---------- m_service_category ----------
   layer_no が構成図の自動レイアウト段を決める。
*/
MERGE dbo.m_service_category AS t
USING (VALUES
    (N'edge',        N'エッジ / コンテンツ配信',   N'networking',   0, 10),
    (N'network',     N'ネットワーク',              N'networking',   1, 20),
    (N'compute',     N'コンピューティング',        N'compute',      2, 30),
    (N'container',   N'コンテナー',                N'containers',   2, 40),
    (N'web',         N'Web / アプリケーション',    N'serverless',   2, 50),
    (N'database',    N'データベース',              N'databases',    3, 60),
    (N'storage',     N'ストレージ',                N'storage',      3, 70),
    (N'analytics',   N'分析 / データ基盤',         N'analytics',    3, 80),
    (N'integration', N'統合 / メッセージング',     N'integration',  4, 90),
    (N'ai',          N'AI / 機械学習',             N'ai',           4, 100),
    (N'iot',         N'IoT',                       N'iot',          4, 110),
    (N'identity',    N'ID / アクセス管理',         N'identity',     5, 120),
    (N'security',    N'セキュリティ',              N'security',     5, 130),
    (N'management',  N'管理 / ガバナンス',         N'management',   6, 140),
    (N'devops',      N'DevOps / 開発者ツール',     N'devops',       6, 150),
    (N'hybrid',      N'ハイブリッド / 移行',       N'migration',    6, 160),
    (N'other',       N'その他 (自動取り込み)',     N'general',      2, 900)
) AS s (category_code, category_name, icon_folder, layer_no, display_order)
ON t.category_code = s.category_code
WHEN MATCHED THEN UPDATE SET t.category_name = s.category_name, t.icon_folder = s.icon_folder,
                             t.layer_no = s.layer_no, t.display_order = s.display_order, t.is_active = 1
WHEN NOT MATCHED THEN INSERT (category_code, category_name, icon_folder, layer_no, display_order)
                      VALUES (s.category_code, s.category_name, s.icon_folder, s.layer_no, s.display_order);
GO

/* ---------- m_region ----------
   'global' は Cloud CDN / Cloud DNS / IAM のように
   リージョンを持たないサービスの価格を入れる先。
*/
MERGE dbo.m_region AS t
USING (VALUES
    (N'asia-northeast1', N'東京',                    N'Asia Pacific',   10),
    (N'asia-northeast2', N'大阪',                    N'Asia Pacific',   20),
    (N'asia-northeast3', N'ソウル',                  N'Asia Pacific',   30),
    (N'asia-southeast1', N'シンガポール',            N'Asia Pacific',   40),
    (N'australia-southeast1', N'シドニー',           N'Asia Pacific',   50),
    (N'us-central1',     N'アイオワ',                N'North America',  60),
    (N'us-east1',        N'サウスカロライナ',        N'North America',  70),
    (N'europe-west1',    N'ベルギー',                N'Europe',         80),
    (N'europe-west4',    N'オランダ',                N'Europe',         90),
    (N'global',          N'グローバル (地域非依存)', N'Global',        100)
) AS s (arm_region_name, region_label, geography, display_order)
ON t.arm_region_name = s.arm_region_name
WHEN MATCHED THEN UPDATE SET t.region_label = s.region_label, t.geography = s.geography,
                             t.display_order = s.display_order, t.is_active = 1
WHEN NOT MATCHED THEN INSERT (arm_region_name, region_label, geography, display_order)
                      VALUES (s.arm_region_name, s.region_label, s.geography, s.display_order);
GO

/* ---------- m_service ---------- */
IF OBJECT_ID(N'tempdb..#seed_service') IS NOT NULL DROP TABLE #seed_service;
CREATE TABLE #seed_service
(
    service_code    NVARCHAR(160) NOT NULL PRIMARY KEY,
    service_name    NVARCHAR(200) NOT NULL,
    display_name_ja NVARCHAR(200) NOT NULL,
    category_code   NVARCHAR(60)  NOT NULL,
    service_family  NVARCHAR(100) NULL,
    summary         NVARCHAR(400) NOT NULL,
    description     NVARCHAR(MAX) NOT NULL,
    doc_url         NVARCHAR(400) NOT NULL,
    icon_key        NVARCHAR(200) NOT NULL,
    default_sku     NVARCHAR(200) NULL,
    default_unit    NVARCHAR(60)  NULL,
    default_monthly_units DECIMAL(18,4) NOT NULL
);
GO

INSERT INTO #seed_service
(service_code, service_name, display_name_ja, category_code, service_family, summary, description, doc_url, icon_key, default_sku, default_unit, default_monthly_units)
VALUES
/* === layer 0 : エッジ / コンテンツ配信 === */
(N'cloud-cdn', N'Cloud CDN', N'Cloud CDN', N'edge', N'Network',
 N'Google のエッジから静的・動的コンテンツを配信する CDN。',
 N'Google のグローバルネットワークにある 200 か所以上のエッジキャッシュからコンテンツを配信する。Cloud Load Balancing の背後に置く形で有効化し、キャッシュモード、署名付き URL、キャッシュ無効化に対応する。キャッシュから配信した転送量とキャッシュ検索回数で課金される。',
 N'https://cloud.google.com/cdn/docs?hl=ja', N'cloud-cdn', NULL, N'gibibyte', 1000),
(N'cloud-dns', N'Cloud DNS', N'Cloud DNS', N'edge', N'Network',
 N'100% の SLA を掲げる権威 DNS サービス。',
 N'パブリックゾーンとプライベートゾーンをホストする。Anycast により世界中から低遅延で解決でき、DNSSEC、DNS ピアリング、転送に対応する。マネージドゾーン数と解決クエリ数で課金される。',
 N'https://cloud.google.com/dns/docs?hl=ja', N'cloud-dns', NULL, N'mebibyte', 1),
(N'cloud-armor', N'Cloud Armor', N'Cloud Armor', N'edge', N'Network',
 N'DDoS 防御と WAF を提供するエッジのセキュリティサービス。',
 N'Cloud Load Balancing の前段で L3/L4 の DDoS を吸収し、L7 のセキュリティポリシーで SQL インジェクションや XSS などを遮断する。事前構成の WAF ルール、レート制限、Adaptive Protection による異常検知、地理ベースのアクセス制御に対応する。ポリシー数・ルール数・リクエスト数で課金される。',
 N'https://cloud.google.com/armor/docs?hl=ja', N'cloud-armor', NULL, N'count', 10000000),

/* === layer 1 : ネットワーク === */
(N'vpc', N'Networking', N'Virtual Private Cloud', N'network', N'Network',
 N'プロジェクト全体にまたがるグローバルな仮想ネットワーク。',
 N'他クラウドと違い VPC はグローバルで、サブネットがリージョンに属する。ファイアウォールルール、ルート、共有 VPC、VPC ピアリング、Private Service Connect を組み合わせて設計する。VPC 自体は無償で、リージョン間・ゾーン間の通信料や外部 IP、Cloud NAT が費用となる。すべての構成の土台。',
 N'https://cloud.google.com/vpc/docs?hl=ja', N'virtual-private-cloud', NULL, N'gibibyte', 1000),
(N'cloud-load-balancing', N'Cloud Load Balancing', N'Cloud Load Balancing', N'network', N'Network',
 N'単一の Anycast IP で世界中に分散するロードバランサー。',
 N'グローバル外部アプリケーション LB(L7)、外部パススルー LB(L4)、内部 LB を用途で使い分ける。単一の IP でリージョンをまたいで負荷分散でき、事前ウォームアップ無しで急増に追随する。Cloud CDN や Cloud Armor と統合される。転送ルール数と処理データ量で課金される。',
 N'https://cloud.google.com/load-balancing/docs?hl=ja', N'cloud-load-balancing', NULL, N'hour', 730),
(N'cloud-nat', N'Networking', N'Cloud NAT', N'network', N'Network',
 N'外部 IP を持たない VM からの送信通信を可能にするマネージド NAT。',
 N'インスタンスに外部 IP を付けずにインターネットへ出られるため、受信を遮断したまま更新や外部 API 呼び出しができる。ゲートウェイを立てずに済み、可用性とスケールは Google 側が担保する。NAT ゲートウェイ時間と処理データ量で課金される。',
 N'https://cloud.google.com/nat/docs/overview?hl=ja', N'cloud-nat', NULL, N'hour', 730),
(N'cloud-interconnect', N'Cloud Interconnect', N'Cloud Interconnect', N'network', N'Network',
 N'オンプレミスと Google のネットワークを専用線で接続する。',
 N'Dedicated Interconnect は 10Gbps/100Gbps の専用接続、Partner Interconnect は接続事業者経由で 50Mbps〜50Gbps を提供する。インターネットを経由しないため、帯域と遅延が安定する。接続時間と送信データ量で課金される。',
 N'https://cloud.google.com/network-connectivity/docs/interconnect?hl=ja', N'cloud-interconnect', NULL, N'hour', 730),
(N'cloud-vpn', N'Cloud VPN', N'Cloud VPN', N'network', N'Network',
 N'IPsec でオンプレミスと VPC を接続するマネージド VPN。',
 N'HA VPN は 99.99% の SLA を持ち、2 つのインターフェイスで冗長化する。Cloud Router と BGP を組み合わせて動的に経路交換する。トンネル時間と送信データ量で課金される。',
 N'https://cloud.google.com/network-connectivity/docs/vpn?hl=ja', N'cloud-vpn', NULL, N'hour', 730),

/* === layer 2 : コンピューティング / コンテナー / Web === */
(N'compute-engine', N'Compute Engine', N'Compute Engine', N'compute', N'Compute',
 N'Linux / Windows の仮想マシンを従量課金で利用する IaaS の中核。',
 N'汎用(E2/N2/N4)、コンピューティング最適化(C2/C3)、メモリ最適化(M1/M3)、GPU 付き(A2/G2)など多数のマシンタイプがある。カスタムマシンタイプで vCPU とメモリを自由に決められる点が特徴。マネージドインスタンスグループによる自動スケール、ライブマイグレーション、継続利用割引(自動適用)、確約利用割引、Spot VM に対応する。',
 N'https://cloud.google.com/compute/docs?hl=ja', N'compute-engine', NULL, N'hour', 730),
(N'persistent-disk', N'Compute Engine', N'Persistent Disk', N'storage', N'Storage',
 N'VM に接続する永続ブロックストレージ。',
 N'標準(HDD)、バランス(SSD)、SSD、エクストリームの各タイプがある。ゾーン永続ディスクとリージョン永続ディスク(2 ゾーン同期複製)を選べ、スナップショットは増分で保存される。VM を停止してもデータは残る。Compute Engine と同じサービスの中で課金される。',
 N'https://cloud.google.com/compute/docs/disks?hl=ja', N'persistent-disk', NULL, N'gibibyte month', 500),
(N'cloud-run', N'Cloud Run', N'Cloud Run', N'web', N'Serverless',
 N'コンテナーをリクエスト単位で実行するサーバーレス基盤。',
 N'任意のコンテナーイメージを HTTPS エンドポイントとして公開し、リクエストが無いときはゼロまで縮小する。同時実行数の指定、リビジョンごとのトラフィック分割、Cloud SQL への直接接続、VPC アクセスに対応する。CPU 時間・メモリ時間・リクエスト数で課金され、無償枠がある。',
 N'https://cloud.google.com/run/docs?hl=ja', N'cloud-run', NULL, N'second', 1000000),
(N'cloud-functions', N'Cloud Functions', N'Cloud Run functions', N'compute', N'Serverless',
 N'イベント駆動で関数を実行するサーバーレスコンピューティング。',
 N'HTTP、Pub/Sub、Cloud Storage、Firestore、Eventarc などのイベントで起動する。第 2 世代は Cloud Run を基盤とし、実行時間の上限延長と同時実行に対応する。呼び出し回数、GHz 秒、GB 秒で課金され、無償枠がある。',
 N'https://cloud.google.com/functions/docs?hl=ja', N'cloud-functions', NULL, N'count', 1000000),
(N'gke', N'Kubernetes Engine', N'Google Kubernetes Engine', N'container', N'Containers',
 N'Kubernetes の生みの親が提供するマネージド Kubernetes。',
 N'Standard モードではノードを自分で管理し、Autopilot モードでは Pod のリソース要求だけを指定してノード管理を Google に任せる。自動アップグレード、自動修復、ノード自動プロビジョニング、Workload Identity、GKE Enterprise によるマルチクラスター管理に対応する。クラスター管理料とノードの Compute Engine 料金で課金される。',
 N'https://cloud.google.com/kubernetes-engine/docs?hl=ja', N'google-kubernetes-engine', NULL, N'hour', 730),
(N'artifact-registry', N'Artifact Registry', N'Artifact Registry', N'container', N'Containers',
 N'コンテナーイメージと言語パッケージを保管するレジストリ。',
 N'Docker イメージに加えて Maven、npm、Python、Go、Apt、Yum のパッケージを扱える。Container Registry の後継で、リージョン単位のリポジトリ、CMEK、脆弱性スキャン、リモートリポジトリとバーチャルリポジトリに対応する。保管容量と送信データ量で課金される。',
 N'https://cloud.google.com/artifact-registry/docs?hl=ja', N'artifact-registry', NULL, N'gibibyte month', 50),
(N'app-engine', N'App Engine', N'App Engine', N'web', N'Serverless',
 N'コードをデプロイするだけで動く、Google 最初期からの PaaS。',
 N'スタンダード環境はサンドボックス上で高速に起動しゼロスケールでき、フレキシブル環境は任意のランタイムをコンテナーで動かす。バージョン管理とトラフィック分割、cron によるスケジュール実行を備える。インスタンス時間で課金され、無償枠がある。',
 N'https://cloud.google.com/appengine/docs?hl=ja', N'app-engine', NULL, N'hour', 730),
(N'batch', N'Batch', N'Batch', N'compute', N'Compute',
 N'バッチジョブの実行と計算資源の調達を自動化する。',
 N'ジョブを投入すると Compute Engine のインスタンスを自動で確保し、完了後に解放する。Spot VM の利用、配列ジョブ、MPI による並列実行に対応する。Batch 自体は無償で、使われた Compute Engine の料金がかかる。',
 N'https://cloud.google.com/batch/docs?hl=ja', N'batch', NULL, N'hour', 730),
(N'vmware-engine', N'Google Cloud VMware Engine', N'Google Cloud VMware Engine', N'compute', N'Compute',
 N'VMware 環境をそのまま Google Cloud 上で動かす。',
 N'vSphere、vSAN、NSX-T を含む VMware スタックを専有ノード上で提供する。既存の VMware 資産を書き換えずに移行でき、移行後は Google Cloud のサービスと接続できる。ノード時間で課金される。',
 N'https://cloud.google.com/vmware-engine/docs?hl=ja', N'vmware-engine', NULL, N'hour', 730),

/* === layer 3 : データベース / ストレージ / 分析 === */
(N'cloud-storage', N'Cloud Storage', N'Cloud Storage', N'storage', N'Storage',
 N'容量無制限のオブジェクトストレージ。',
 N'Standard・Nearline・Coldline・Archive のストレージクラスがあり、Autoclass やライフサイクル管理で自動的に移行できる。ロケーションは単一リージョン・デュアルリージョン・マルチリージョンから選ぶ。オブジェクトのバージョニング、保持ポリシー、均一なバケットレベルアクセス、署名付き URL に対応する。保管容量、オペレーション数、送信データ量で課金される。',
 N'https://cloud.google.com/storage/docs?hl=ja', N'cloud-storage', NULL, N'gibibyte month', 1000),
(N'filestore', N'Cloud Filestore', N'Filestore', N'storage', N'Storage',
 N'NFS のマネージドファイルストレージ。',
 N'Basic・Zonal・Regional・Enterprise の各ティアがあり、容量とスループットが異なる。GKE のワークロードや、共有ファイルシステムを前提とするアプリケーションで使われる。プロビジョニングした容量で課金される。',
 N'https://cloud.google.com/filestore/docs?hl=ja', N'filestore', NULL, N'gibibyte month', 1024),
(N'cloud-sql', N'Cloud SQL', N'Cloud SQL', N'database', N'Databases',
 N'MySQL / PostgreSQL / SQL Server のマネージドデータベース。',
 N'パッチ適用、バックアップ、レプリケーション、フェイルオーバーを Google が受け持つ。高可用性構成ではリージョン内の別ゾーンへ同期複製し、自動フェイルオーバーする。リードレプリカ、Point-in-Time リカバリ、IAM 認証、Private IP 接続に対応する。vCPU・メモリ・ストレージで課金される。',
 N'https://cloud.google.com/sql/docs?hl=ja', N'cloud-sql', NULL, N'hour', 730),
(N'cloud-spanner', N'Cloud Spanner', N'Cloud Spanner', N'database', N'Databases',
 N'水平分散しながら強整合性を保つグローバルなリレーショナルデータベース。',
 N'リレーショナルの表現力とトランザクションを保ったまま、ノードを足して書き込みも含めて水平にスケールする。マルチリージョン構成では複数大陸にまたがって 99.999% の可用性を提供する。TrueTime による外部整合性が特徴。ノード時間とストレージで課金される。',
 N'https://cloud.google.com/spanner/docs?hl=ja', N'cloud-spanner', NULL, N'hour', 730),
(N'firestore', N'Firestore', N'Firestore', N'database', N'Databases',
 N'リアルタイム同期とオフライン対応を備えたドキュメントデータベース。',
 N'クライアントから直接読み書きでき、変更をリアルタイムに購読できる。セキュリティルールでアクセス制御し、モバイル・Web アプリのバックエンドとして使われる。読み取り・書き込み・削除の回数とストレージで課金される。',
 N'https://cloud.google.com/firestore/docs?hl=ja', N'firestore', NULL, N'count', 1000000),
(N'bigtable', N'Cloud Bigtable', N'Cloud Bigtable', N'database', N'Databases',
 N'時系列や IoT の大量データに向くワイドカラム型 NoSQL。',
 N'HBase 互換 API を持ち、ペタバイト級のデータに対して 1 桁ミリ秒の応答を返す。行キーの設計が性能を決める。ノードを足すことで線形にスループットが伸びる。ノード時間とストレージで課金される。',
 N'https://cloud.google.com/bigtable/docs?hl=ja', N'bigtable', NULL, N'hour', 730),
(N'memorystore', N'Cloud Memorystore', N'Memorystore', N'database', N'Databases',
 N'Redis / Valkey / Memcached のマネージドインメモリストア。',
 N'データベースの負荷軽減、セッション管理、キャッシュに使われる。Standard ティアではレプリカによる自動フェイルオーバーに対応する。Private IP で VPC 内から接続する。容量と時間で課金される。',
 N'https://cloud.google.com/memorystore/docs?hl=ja', N'memorystore', NULL, N'gibibyte hour', 730),
(N'alloydb', N'AlloyDB', N'AlloyDB for PostgreSQL', N'database', N'Databases',
 N'PostgreSQL 互換で分析クエリも速いデータベース。',
 N'ストレージとコンピューティングを分離し、列指向エンジンを併せ持つことで、同じデータに対する分析クエリを大幅に高速化する。読み取りプールで読み取りを分散し、自動バックアップと Point-in-Time リカバリを備える。vCPU・メモリ・ストレージで課金される。',
 N'https://cloud.google.com/alloydb/docs?hl=ja', N'cloud-sql', NULL, N'hour', 730),
(N'bigquery', N'BigQuery', N'BigQuery', N'analytics', N'Analytics',
 N'サーバーレスでペタバイト級を扱うデータウェアハウス。',
 N'インフラを一切管理せず標準 SQL で分析する。オンデマンド(スキャン量課金)と Editions(スロット課金)の 2 つの料金体系があり、後者は自動スケールする。BigQuery ML による SQL での機械学習、BigQuery Omni による他クラウドのデータ分析、ストリーミング挿入、マテリアライズドビューに対応する。パーティション分割とクラスタリングでスキャン量を減らせる。',
 N'https://cloud.google.com/bigquery/docs?hl=ja', N'bigquery', NULL, N'tebibyte', 10),
(N'dataflow', N'Cloud Dataflow', N'Dataflow', N'analytics', N'Analytics',
 N'Apache Beam によるバッチ / ストリーム処理の実行基盤。',
 N'同じコードでバッチとストリームの両方を処理できる。ワーカーの自動スケールと動的な処理再配分により、遅れているワーカーの仕事を他へ回す。Pub/Sub から読み BigQuery へ書く構成がよく使われる。vCPU・メモリ・ストレージの使用時間で課金される。',
 N'https://cloud.google.com/dataflow/docs?hl=ja', N'dataflow', NULL, N'hour', 200),
(N'dataproc', N'Cloud Dataproc', N'Dataproc', N'analytics', N'Analytics',
 N'Spark / Hadoop をマネージドで実行するクラスター。',
 N'クラスターを 90 秒程度で起動でき、ジョブ単位で作って捨てる使い方ができる。Spot VM の併用でコストを抑えられる。Dataproc Serverless ではクラスター管理が不要になる。Dataproc のサーチャージに加え Compute Engine の料金がかかる。',
 N'https://cloud.google.com/dataproc/docs?hl=ja', N'dataproc', NULL, N'hour', 730),
(N'pubsub', N'Cloud Pub/Sub', N'Pub/Sub', N'integration', N'Analytics',
 N'グローバルに分散した非同期メッセージングサービス。',
 N'トピックとサブスクリプションで発行側と購読側を切り離す。プッシュ配信とプル配信、順序指定、デッドレタートピック、Pub/Sub Lite(低コスト版)、BigQuery サブスクリプションによる直接書き込みに対応する。取り込み・配信したデータ量で課金される。',
 N'https://cloud.google.com/pubsub/docs?hl=ja', N'pubsub', NULL, N'tebibyte', 1),
(N'looker', N'Looker', N'Looker', N'analytics', N'Analytics',
 N'LookML でデータモデルを定義する BI プラットフォーム。',
 N'指標の定義を LookML として一元管理するため、部門ごとに数字が食い違う状態を避けられる。ダッシュボード、探索、埋め込み分析、スケジュール配信に対応する。プラットフォーム料金とユーザーライセンスで課金される。',
 N'https://cloud.google.com/looker/docs?hl=ja', N'looker', NULL, N'month', 1),
(N'data-fusion', N'Cloud Data Fusion', N'Cloud Data Fusion', N'analytics', N'Analytics',
 N'画面上で組み立てるフルマネージドのデータ統合基盤。',
 N'CDAP をベースに、150 以上のコネクタとプラグインをドラッグ操作でつないで ETL/ELT パイプラインを作る。生成されたパイプラインは Dataproc 上で実行される。インスタンス時間で課金される。',
 N'https://cloud.google.com/data-fusion/docs?hl=ja', N'cloud-data-fusion', NULL, N'hour', 730),

/* === layer 4 : 統合 / AI / IoT === */
(N'api-gateway', N'API Gateway', N'API Gateway', N'integration', N'Serverless',
 N'バックエンドの API を保護し公開するマネージドゲートウェイ。',
 N'OpenAPI 仕様から構成し、API キー・JWT・Firebase・Auth0 による認証、レート制限、監視を行う。Cloud Run・Cloud Functions・App Engine をバックエンドにできる。API 呼び出し数で課金される。',
 N'https://cloud.google.com/api-gateway/docs?hl=ja', N'cloud-api-gateway', NULL, N'count', 1000000),
(N'apigee', N'Apigee', N'Apigee API Management', N'integration', N'Integration',
 N'企業向けの本格的な API 管理プラットフォーム。',
 N'API プロキシ、ポリシーによる流量制御と変換、開発者ポータル、収益化、詳細な分析を提供する。API を製品として外部へ提供する場合に選ばれる。環境数と API 呼び出し数で課金される。',
 N'https://cloud.google.com/apigee/docs?hl=ja', N'apigee-api-platform', NULL, N'count', 1000000),
(N'workflows', N'Workflows', N'Workflows', N'integration', N'Serverless',
 N'サービス間の処理順序を YAML で定義するオーケストレーション。',
 N'HTTP 呼び出し、条件分岐、繰り返し、再試行、待機を宣言的に記述する。Cloud Run や Cloud Functions、外部 API をつなぐ。実行したステップ数で課金され、無償枠がある。',
 N'https://cloud.google.com/workflows/docs?hl=ja', N'workflows', NULL, N'count', 100000),
(N'eventarc', N'Eventarc', N'Eventarc', N'integration', N'Serverless',
 N'Google Cloud のイベントを CloudEvents 形式で配信する。',
 N'Cloud Audit Logs、Pub/Sub、直接イベントを源に、Cloud Run や Workflows へ配信する。標準の CloudEvents 形式なので受け側の実装が揃う。イベント数で課金される。',
 N'https://cloud.google.com/eventarc/docs?hl=ja', N'eventarc', NULL, N'count', 1000000),
(N'cloud-tasks', N'Cloud Tasks', N'Cloud Tasks', N'integration', N'Serverless',
 N'非同期タスクをキューに積んで実行制御する。',
 N'配信レートの制御、再試行、スケジュール実行を細かく設定できる。Pub/Sub が「イベントの配信」なのに対し、Cloud Tasks は「個々の仕事の実行制御」に向く。操作数で課金される。',
 N'https://cloud.google.com/tasks/docs?hl=ja', N'cloud-tasks', NULL, N'count', 1000000),
(N'cloud-scheduler', N'Cloud Scheduler', N'Cloud Scheduler', N'integration', N'Serverless',
 N'cron 形式のフルマネージドなジョブスケジューラー。',
 N'HTTP エンドポイント、Pub/Sub、App Engine へ定期的に実行を投げる。再試行とタイムゾーン指定に対応する。ジョブ数で課金され、3 ジョブまで無償。',
 N'https://cloud.google.com/scheduler/docs?hl=ja', N'cloud-scheduler', NULL, N'month', 10),
(N'vertex-ai', N'Vertex AI', N'Vertex AI', N'ai', N'AI',
 N'機械学習と生成 AI を 1 つにまとめた統合プラットフォーム。',
 N'Gemini をはじめとする基盤モデルの呼び出し、Model Garden からのモデル選択、AutoML、カスタム学習、パイプライン、特徴量ストア、オンライン/バッチ推論を提供する。RAG のためのベクトル検索や Agent Builder も含む。学習・推論に使ったコンピューティング時間、生成 AI はトークン数で課金される。',
 N'https://cloud.google.com/vertex-ai/docs?hl=ja', N'vertexai', NULL, N'count', 1000000),
(N'document-ai', N'Cloud Document AI', N'Document AI', N'ai', N'AI',
 N'帳票や契約書から構造化データを取り出す文書解析。',
 N'汎用の OCR に加えて、請求書・領収書・本人確認書類などに特化したプロセッサーを持つ。Custom Document Extractor で独自の帳票も学習できる。処理したページ数で課金される。',
 N'https://cloud.google.com/document-ai/docs?hl=ja', N'document-ai', NULL, N'count', 10000),
(N'cloud-vision', N'Cloud Vision API', N'Cloud Vision API', N'ai', N'AI',
 N'画像からラベル・文字・顔・物体を検出する画像解析 API。',
 N'ラベル検出、OCR、ランドマーク・ロゴ検出、顔検出、不適切コンテンツ検出、物体位置推定に対応する。学習不要で呼び出すだけで使える。処理した画像枚数(ユニット)で課金される。',
 N'https://cloud.google.com/vision/docs?hl=ja', N'cloud-vision-api', NULL, N'count', 100000),
(N'speech-to-text', N'Cloud Speech API', N'Speech-to-Text', N'ai', N'AI',
 N'音声を文字に変換する音声認識 API。',
 N'125 以上の言語に対応し、ストリーミング認識、話者分離、句読点の自動付与、単語ごとの信頼度と時刻を返す。電話音声や動画に特化したモデルも選べる。処理した音声の秒数で課金される。',
 N'https://cloud.google.com/speech-to-text/docs?hl=ja', N'speech-to-text', NULL, N'second', 36000),
(N'translation', N'Cloud Translation API', N'Cloud Translation', N'ai', N'AI',
 N'文章を機械翻訳する翻訳 API。',
 N'Basic は汎用の翻訳、Advanced は用語集・バッチ翻訳・カスタムモデル(AutoML Translation)に対応する。文字数で課金される。',
 N'https://cloud.google.com/translate/docs?hl=ja', N'cloud-translation-api', NULL, N'count', 1000000),
(N'dialogflow', N'Dialogflow', N'Dialogflow CX', N'ai', N'AI',
 N'対話フローを設計して作るチャットボット / 音声ボット基盤。',
 N'状態遷移としてフローを設計でき、複雑な会話の分岐を見通しよく組める。生成 AI との組み合わせ、多言語、電話音声(CCAI)との統合に対応する。リクエスト数または音声の分数で課金される。',
 N'https://cloud.google.com/dialogflow/cx/docs?hl=ja', N'dialogflow-cx', NULL, N'count', 10000),
(N'iot-core', N'Cloud IoT Core', N'Cloud IoT Core', N'iot', N'IoT',
 N'デバイスの接続とデータ取り込みを担う IoT ゲートウェイ。',
 N'MQTT と HTTP でデバイスを接続し、デバイスレジストリと鍵で認証する。受信したメッセージは Pub/Sub へ流れる。※ Google はこのサービスの提供を終了しており、新規構成では Pub/Sub や IoT パートナー製品への置き換えが必要になる。',
 N'https://cloud.google.com/iot/docs?hl=ja', N'iot-core', NULL, N'mebibyte', 1000),

/* === layer 5 : ID / セキュリティ === */
(N'iam', N'Identity and Access Management', N'Cloud IAM', N'identity', N'Security',
 N'誰がどのリソースに何をできるかを決める認証・認可の基盤。',
 N'プリンシパル(ユーザー・グループ・サービスアカウント)にロールをバインドして権限を与える。基本ロール・事前定義ロール・カスタムロールがあり、組織・フォルダ・プロジェクト・リソースの階層で継承される。条件付きロール、Policy Analyzer、Recommender による過剰権限の削減に対応する。IAM 自体は無償。',
 N'https://cloud.google.com/iam/docs?hl=ja', N'identity-and-access-management', NULL, N'month', 1),
(N'identity-platform', N'Identity Platform', N'Identity Platform', N'identity', N'Security',
 N'アプリの利用者向けのサインアップ・サインインを提供する CIAM。',
 N'メール・電話・ソーシャル ID・SAML・OIDC での認証に対応し、多要素認証やブロッキング関数によるカスタム処理を組める。Firebase Authentication の企業向け版にあたる。月間アクティブユーザーで課金され、無償枠がある。',
 N'https://cloud.google.com/identity-platform/docs?hl=ja', N'identity-platform', NULL, N'count', 50000),
(N'iap', N'Identity-Aware Proxy', N'Identity-Aware Proxy', N'identity', N'Security',
 N'VPN を使わずにアプリへのアクセスを ID で制御する。',
 N'アプリの前段で利用者を認証し、IAM のポリシーに従って通過させる。BeyondCorp の考え方に基づき、ネットワーク境界ではなく ID と端末の状態で判断する。多くの構成で追加費用なしに使える。',
 N'https://cloud.google.com/iap/docs?hl=ja', N'identity-aware-proxy', NULL, N'month', 1),
(N'kms', N'Cloud Key Management Service (KMS)', N'Cloud KMS', N'security', N'Security',
 N'暗号鍵を作成・管理し、各サービスの暗号化に使わせる。',
 N'ソフトウェア鍵、HSM 鍵(Cloud HSM)、外部鍵(Cloud EKM)を扱える。自動ローテーション、IAM による利用制御、Cloud Audit Logs による記録に対応する。顧客管理の暗号鍵(CMEK)として Cloud Storage・BigQuery・Compute Engine などに適用する。鍵バージョンの月額と暗号操作数で課金される。',
 N'https://cloud.google.com/kms/docs?hl=ja', N'key-management-service', NULL, N'month', 10),
(N'secret-manager', N'Secret Manager', N'Secret Manager', N'security', N'Security',
 N'API キーやパスワードを保管し、バージョン管理する。',
 N'シークレットをバージョンとして管理し、IAM でアクセスを制御する。自動ローテーションの通知、CMEK による暗号化、監査ログに対応する。アプリは実行時に取得するため、設定ファイルに秘密を書かずに済む。シークレットバージョンの月額とアクセス回数で課金される。',
 N'https://cloud.google.com/secret-manager/docs?hl=ja', N'secret-manager', NULL, N'month', 10),
(N'security-command-center', N'Security Command Center', N'Security Command Center', N'security', N'Security',
 N'クラウド全体のセキュリティ状態と脅威を一元的に把握する。',
 N'設定ミスの検出(Security Health Analytics)、脆弱性スキャン、脅威検出(Event Threat Detection・Container Threat Detection)、コンプライアンス評価を提供する。Standard と Premium/Enterprise でカバー範囲が異なる。',
 N'https://cloud.google.com/security-command-center/docs?hl=ja', N'security-command-center', NULL, N'month', 1),
(N'dlp', N'Cloud Data Loss Prevention', N'Sensitive Data Protection', N'security', N'Security',
 N'データに含まれる機微情報を検出し、マスキングする。',
 N'150 種類以上の検出器でクレジットカード番号、マイナンバー、氏名などを見つけ、トークン化・マスキング・日付シフトなどで匿名化する。BigQuery や Cloud Storage のスキャン、API による逐次処理に対応する。処理したデータ量で課金される。',
 N'https://cloud.google.com/sensitive-data-protection/docs?hl=ja', N'data-loss-prevention-api', NULL, N'gibibyte', 100),
(N'certificate-manager', N'Certificate Manager', N'Certificate Manager', N'security', N'Security',
 N'TLS 証明書を発行・管理し、ロードバランサーへ配布する。',
 N'Google マネージド証明書は自動で発行・更新される。自己管理証明書の持ち込み、証明書マップによるドメインごとの割り当てに対応する。証明書数で課金される。',
 N'https://cloud.google.com/certificate-manager/docs?hl=ja', N'certificate-manager', NULL, N'month', 10),

/* === layer 6 : 管理 / ガバナンス / DevOps === */
(N'cloud-logging', N'Stackdriver Logging', N'Cloud Logging', N'management', N'Management',
 N'ログを集約・検索・保持する運用基盤。',
 N'Google Cloud のサービスは既定でログを送る。ログルーターのシンクで BigQuery・Cloud Storage・Pub/Sub へ転送し、ログベースの指標でアラートを作る。Log Analytics により SQL で分析できる。取り込み量と保持で課金され、_Required バケットは無償。',
 N'https://cloud.google.com/logging/docs?hl=ja', N'cloud-logging', NULL, N'gibibyte', 100),
(N'cloud-monitoring', N'Stackdriver Monitoring', N'Cloud Monitoring', N'management', N'Management',
 N'メトリクスの収集・ダッシュボード・アラートを提供する。',
 N'Google Cloud の標準メトリクスは無償で収集される。カスタム指標、稼働時間チェック、アラートポリシー、SLO の管理、Managed Service for Prometheus に対応する。取り込んだ課金対象メトリクスの量で課金される。',
 N'https://cloud.google.com/monitoring/docs?hl=ja', N'cloud-monitoring', NULL, N'count', 1000000),
(N'cloud-trace', N'Stackdriver Trace', N'Cloud Trace', N'management', N'Management',
 N'分散トレースにより処理の遅延箇所を特定する。',
 N'リクエストがどのサービスでどれだけ時間を使ったかを可視化する。OpenTelemetry と統合でき、App Engine や Cloud Run では自動で収集される。取り込んだスパン数で課金され、無償枠がある。',
 N'https://cloud.google.com/trace/docs?hl=ja', N'trace', NULL, N'count', 10000000),
(N'cloud-build', N'Cloud Build', N'Cloud Build', N'devops', N'DevOps',
 N'ソースのビルド・テスト・デプロイを実行する CI/CD。',
 N'cloudbuild.yaml に手順を書き、コンテナーとして各ステップを実行する。GitHub や Cloud Source Repositories と連携し、プッシュを契機に起動できる。プライベートプールで VPC 内のリソースにも接続できる。ビルド時間(分)で課金され、無償枠がある。',
 N'https://cloud.google.com/build/docs?hl=ja', N'cloud-build', NULL, N'minute', 1000),
(N'cloud-deploy', N'Cloud Deploy', N'Cloud Deploy', N'devops', N'DevOps',
 N'GKE や Cloud Run への段階的なデプロイを管理する。',
 N'開発→ステージング→本番といったデリバリーパイプラインを定義し、承認を挟みながら昇格させる。カナリアデプロイとロールバックに対応する。デリバリーパイプライン数で課金される。',
 N'https://cloud.google.com/deploy/docs?hl=ja', N'cloud-deploy', NULL, N'month', 10),
(N'cloud-composer', N'Cloud Composer', N'Cloud Composer', N'devops', N'Analytics',
 N'Apache Airflow をマネージドで運用するワークフロー基盤。',
 N'DAG を Python で書き、依存関係を持つ処理を順序立てて実行する。データパイプラインのオーケストレーションに広く使われる。環境のコンピューティングとストレージで課金される。',
 N'https://cloud.google.com/composer/docs?hl=ja', N'cloud-composer', NULL, N'hour', 730),
(N'database-migration-service', N'Database Migration Service', N'Database Migration Service', N'hybrid', N'Databases',
 N'データベースを最小限の停止時間で Google Cloud へ移行する。',
 N'MySQL・PostgreSQL・SQL Server・Oracle から Cloud SQL や AlloyDB への継続的レプリケーションを行う。同種エンジン間の移行は多くの場合無償で、異種間の移行が有償となる。',
 N'https://cloud.google.com/database-migration/docs?hl=ja', N'database-migration-service', NULL, N'gibibyte', 100),
(N'migrate-to-vm', N'Migrate for Compute Engine', N'Migrate to Virtual Machines', N'hybrid', N'Migration',
 N'オンプレミスや他クラウドの VM を Compute Engine へ移行する。',
 N'VMware・AWS・Azure の仮想マシンをエージェントレスで複製し、切り替え時にだけ停止する。移行前にテスト用のクローンを起動して検証できる。移行自体は無償で、移行先のリソース料金がかかる。',
 N'https://cloud.google.com/migrate/virtual-machines/docs?hl=ja', N'migrate-for-compute-engine', NULL, N'month', 1),
(N'anthos', N'Anthos', N'Anthos / GKE Enterprise', N'hybrid', N'Containers',
 N'オンプレミスや他クラウドを含めて Kubernetes を統一管理する。',
 N'クラスターをフリートとして束ね、Config Management で構成を統一し、Service Mesh で通信を制御する。マルチクラウド・ハイブリッドで同じ運用を行うための基盤。vCPU 単位の月額で課金される。',
 N'https://cloud.google.com/anthos/docs?hl=ja', N'anthos', NULL, N'hour', 730),
(N'network-egress', N'Networking', N'ネットワーク下り(外向き)', N'network', N'Network',
 N'インターネットやリージョン外へのデータ転送にかかる費用。',
 N'Google Cloud からインターネットへの送信、リージョン間の転送、ゾーン間の通信が課金対象となる。受信は原則無償。プレミアムティア(Google のバックボーン経由)とスタンダードティア(一般のインターネット経由)で単価が異なる。規模が大きくなるほど無視できない割合を占めるため、独立した項目として見積もる。',
 N'https://cloud.google.com/vpc/network-pricing?hl=ja', N'cloud-network', NULL, N'gibibyte', 1000);
GO

/* upsert into m_service (seed rows keep their curated Japanese text) */
MERGE dbo.m_service AS t
USING (
    SELECT s.*, c.category_id
    FROM #seed_service AS s
    INNER JOIN dbo.m_service_category AS c ON c.category_code = s.category_code
) AS src
ON t.service_code = src.service_code
WHEN MATCHED THEN UPDATE SET
    t.service_name    = src.service_name,
    t.display_name_ja = src.display_name_ja,
    t.category_id     = src.category_id,
    t.service_family  = src.service_family,
    t.summary         = src.summary,
    t.description     = src.description,
    t.doc_url         = src.doc_url,
    t.icon_key        = src.icon_key,
    t.default_sku     = src.default_sku,
    t.default_unit    = src.default_unit,
    t.default_monthly_units = src.default_monthly_units,
    t.is_seed         = 1,
    t.is_active       = 1,
    t.updated_at      = SYSDATETIME()
WHEN NOT MATCHED THEN INSERT
    (service_code, service_name, display_name_ja, category_id, service_family, summary, description,
     doc_url, icon_key, default_sku, default_unit, default_monthly_units, is_seed, is_active)
    VALUES
    (src.service_code, src.service_name, src.display_name_ja, src.category_id, src.service_family,
     src.summary, src.description, src.doc_url, src.icon_key, src.default_sku, src.default_unit,
     src.default_monthly_units, 1, 1);
GO

DROP TABLE #seed_service;
GO

DECLARE @cnt INT = (SELECT COUNT(*) FROM dbo.m_service);
PRINT N'seed completed : m_service = ' + CAST(@cnt AS NVARCHAR(10));
GO
