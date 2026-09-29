using System.Data;
using System.Diagnostics;
using System.Text;
using GcpConfigSim.Core.Data;
using GcpConfigSim.Core.Models;
using Microsoft.Data.SqlClient;

namespace GcpConfigSim.Core.GcpApi;

/// <summary>
/// 機能 (3)：Cloud Billing Catalog API から最新のサービスと価格を取り込む。
///
/// Azure は 1 本の問い合わせで全サービスの価格が返り、AWS はサービスごとに
/// 価格ファイルが分かれている。Google Cloud はその中間で、
/// まず課金対象サービスの一覧 (services) を取り、
/// 次にサービス単位で SKU (skus) を辿る二段構えになる。
///
/// サービスの突き合わせは表示名 (displayName) で行う。
/// シードの m_service.service_name にこの表示名を入れてあるため、
/// 日本語の機能概要を保ったまま価格だけを更新できる。
/// </summary>
public sealed class GcpCatalogUpdater
{
    private readonly SqlConnectionFactory _factory;
    private readonly UpdateLogRepository _logs;

    public GcpCatalogUpdater(SqlConnectionFactory factory, UpdateLogRepository logs)
    {
        _factory = factory;
        _logs = logs;
    }

    /// <summary>1 サービスあたりに取り込む SKU の既定上限。Compute Engine のように数千件あるサービスの歯止め。</summary>
    public const int DefaultMaxSkusPerService = 5000;

    /// <summary>
    /// 登録済みサービスの価格を、選択リージョンとグローバル分について取り込む。
    /// </summary>
    public async Task<UpdateResult> UpdateAsync(
        GcpRegion region,
        string currencyCode,
        GcpBillingClient client,
        IProgress<UpdateProgress>? progress = null,
        int maxSkusPerService = 0,
        CancellationToken ct = default,
        IReadOnlyCollection<string>? onlyDisplayNames = null)
    {
        var sw = Stopwatch.StartNew();
        var result = new UpdateResult();
        var logId = _logs.Start(UpdateTypes.Price);

        if (maxSkusPerService <= 0) maxSkusPerService = DefaultMaxSkusPerService;

        try
        {
            client.EnsureApiKey();

            using var cn = await _factory.CreateOpenAsync(ct).ConfigureAwait(false);
            var master = new MasterRepository(_factory);

            var regionId = master.EnsureRegion(cn, null, region.ArmRegionName, region.RegionLabel);
            var globalId = master.EnsureRegion(cn, null, GcpRegion.GlobalRegionName, "グローバル (地域非依存)");

            var catalog = LoadServiceIndex(cn);

            progress?.Report(new UpdateProgress("サービス一覧", 0, 0, "Cloud Billing API へ問い合わせ中"));
            var billingServices = await client.GetServicesAsync(progress, ct).ConfigureAwait(false);

            var targets = MatchServices(catalog, billingServices, onlyDisplayNames);

            if (targets.Count == 0)
            {
                result.Notes.Add(
                    $"登録済みサービスと Cloud Billing API の {billingServices.Count:N0} 件を突き合わせましたが、" +
                    "一致するサービスがありませんでした。m_service.service_name が API の displayName と" +
                    "一致しているか確認してください。");
                result.Status = UpdateStatuses.Partial;
                Finish(logId, result, sw);
                return result;
            }

            var done = 0;
            foreach (var target in targets)
            {
                ct.ThrowIfCancellationRequested();
                done++;

                progress?.Report(new UpdateProgress(
                    "取得", done, targets.Count, $"{target.DisplayName} ({done} / {targets.Count})"));

                try
                {
                    var fetched = await ImportServiceAsync(
                        cn, client, target, region, regionId, globalId,
                        currencyCode, maxSkusPerService, progress, ct).ConfigureAwait(false);

                    result.FetchedItems += fetched.Rows;
                    result.Updated += fetched.Merged;
                    result.Pages++;

                    if (fetched.Rows == 0) result.Skipped++;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // 1 サービスの失敗で全体を止めない。
                    result.Skipped++;
                    result.Notes.Add($"{target.DisplayName}: {ex.Message}");
                }
            }

            var covered = targets.Sum(t => t.ServiceIds.Count);
            var unmatched = catalog.Count - covered;
            if (unmatched > 0)
                result.Notes.Add($"Cloud Billing API に見つからなかったサービスが {unmatched:N0} 件あります (価格は既存のまま)。");

            progress?.Report(new UpdateProgress("完了", targets.Count, targets.Count, null));

            result.Status = result.Notes.Count > 0 ? UpdateStatuses.Partial : UpdateStatuses.Success;
            Finish(logId, result, sw);
            return result;
        }
        catch (OperationCanceledException)
        {
            result.Status = UpdateStatuses.Canceled;
            result.Notes.Add("利用者の操作により中断しました。");
            Finish(logId, result, sw);
            throw;
        }
        catch (Exception ex)
        {
            result.Status = UpdateStatuses.Failed;
            result.Notes.Add(ex.Message);
            Finish(logId, result, sw);
            throw;
        }
    }

    /// <summary>
    /// 取り込み対象 1 件。
    /// 1 つの課金サービスを複数のマスター行が共有することがあるため
    /// (Networking = VPC / Cloud NAT / 下り通信、Compute Engine = VM / Persistent Disk)、
    /// 取得は 1 回で済ませ、同じ SKU を共有するマスター行すべてへ書き込む。
    /// </summary>
    internal sealed record UpdateTarget(string DisplayName, string BillingServiceId, IReadOnlyList<int> ServiceIds);

    /// <summary>
    /// 登録済みサービスと API のサービス一覧を表示名で突き合わせる。
    /// 表記の揺れを吸収するため、正規化キー (小文字・記号をハイフン化) でも照合する。
    /// </summary>
    internal static List<UpdateTarget> MatchServices(
        IReadOnlyCollection<ServiceIndexEntry> catalog,
        IReadOnlyCollection<GcpBillingService> billingServices,
        IReadOnlyCollection<string>? onlyDisplayNames)
    {
        var byName = new Dictionary<string, GcpBillingService>(StringComparer.OrdinalIgnoreCase);
        var byKey = new Dictionary<string, GcpBillingService>(StringComparer.Ordinal);

        foreach (var svc in billingServices)
        {
            if (string.IsNullOrWhiteSpace(svc.DisplayName) || string.IsNullOrWhiteSpace(svc.ServiceId)) continue;
            byName.TryAdd(svc.DisplayName.Trim(), svc);
            byKey.TryAdd(MakeCode(svc.DisplayName), svc);
        }

        var targets = new List<UpdateTarget>();
        var groups = catalog
            .GroupBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Min(e => e.ServiceId));

        foreach (var group in groups)
        {
            if (onlyDisplayNames is not null &&
                !onlyDisplayNames.Contains(group.Key, StringComparer.OrdinalIgnoreCase))
                continue;

            if (!byName.TryGetValue(group.Key.Trim(), out var svc) &&
                !byKey.TryGetValue(MakeCode(group.Key), out svc))
                continue;

            targets.Add(new UpdateTarget(
                group.Key, svc.ServiceId, group.Select(e => e.ServiceId).OrderBy(id => id).ToList()));
        }

        return targets;
    }

    /// <summary>1 サービス分の価格を取り込む。</summary>
    private async Task<(int Rows, int Merged)> ImportServiceAsync(
        SqlConnection cn,
        GcpBillingClient client,
        UpdateTarget target,
        GcpRegion region,
        int regionId,
        int globalId,
        string currencyCode,
        int maxSkus,
        IProgress<UpdateProgress>? progress,
        CancellationToken ct)
    {
        var rows = new PriceRowSet();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;

        var query = new GcpSkuQuery
        {
            ServiceId = target.BillingServiceId,
            CurrencyCode = currencyCode,
            RegionCode = region.ApiRegionName,
            MaxSkus = maxSkus,
        };

        await foreach (var row in client.EnumerateSkusAsync(query, progress, ct).ConfigureAwait(false))
        {
            count++;

            // 通貨は API 側で換算されて返るが、指定と違う通貨で返った行は採らない。
            if (!string.Equals(row.CurrencyCode, currencyCode, StringComparison.OrdinalIgnoreCase)) continue;

            // リージョンを持たない SKU (Cloud DNS / IAM など) はグローバル扱いにする。
            var targetRegion = string.IsNullOrWhiteSpace(row.RegionCode) ||
                               string.Equals(row.RegionCode, GcpRegion.GlobalRegionName, StringComparison.OrdinalIgnoreCase)
                ? globalId
                : regionId;

            var sku = Trim(row.DisplaySku, 200)!;

            // 同じ課金サービスを共有するマスター行すべてに同じ SKU を入れる。
            // どれを代表価格にするかは m_service.default_unit / default_sku が決める。
            foreach (var serviceId in target.ServiceIds)
            {
                var key = string.Join(KeySeparator,
                    serviceId, targetRegion, row.SkuId, sku, row.UsageType, string.Empty, row.CurrencyCode);
                if (!seen.Add(key)) continue;

                rows.Rows.Add(new object?[]
                {
                    serviceId, targetRegion, Trim(row.SkuId, 60), Trim(row.Description, 200), sku,
                    Trim(row.ServiceDisplayName, 300), Trim(row.ResourceFamily, 200),
                    row.UsageType, string.Empty,
                    Trim(row.UsageUnitDescription ?? row.UsageUnit, 60),
                    row.UnitPrice, row.UnitPrice, row.CurrencyCode,
                    row.StartUsageAmount, targetRegion == regionId,
                    (object?)row.EffectiveTime ?? DBNull.Value, "cloud-billing-api",
                });
            }
        }

        if (rows.Rows.Count == 0) return (count, 0);

        var merged = MergePrices(cn, rows, ct);
        return (count, merged);
    }

    private void Finish(long logId, UpdateResult result, Stopwatch sw)
    {
        result.Elapsed = sw.Elapsed;
        _logs.Finish(logId, result.Status, result.Added, result.Updated, result.Skipped, result.BuildMessage());
    }

    private static string? Trim(string? s, int max) =>
        s is null ? null : s.Length <= max ? s : s[..max];

    /// <summary>重複判定でキー要素を区切る制御文字。</summary>
    private const char KeySeparator = (char)1;

    internal sealed record ServiceIndexEntry(int ServiceId, string ServiceCode, string DisplayName);

    /// <summary>有効なマスター行を、API の displayName にあたる service_name とともに読み出す。</summary>
    private static List<ServiceIndexEntry> LoadServiceIndex(SqlConnection cn)
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT service_id, service_code, service_name
            FROM dbo.m_service WHERE is_active = 1
            ORDER BY service_id;
            """;

        var all = new List<ServiceIndexEntry>();
        using var cmd = new SqlCommand(sql, cn);
        using var r = cmd.ExecuteReader();
        while (r.Read()) all.Add(new ServiceIndexEntry(r.GetInt32(0), r.GetString(1), r.GetString(2)));
        return all;
    }

    /// <summary>表示名から service_code 用のスラグを作る。</summary>
    public static string MakeCode(string displayName)
    {
        var sb = new StringBuilder(displayName.Length);
        var lastDash = false;
        foreach (var ch in displayName.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch) && ch < 128)
            {
                sb.Append(ch);
                lastDash = false;
            }
            else if (!lastDash && sb.Length > 0)
            {
                sb.Append('-');
                lastDash = true;
            }
        }
        var s = sb.ToString().Trim('-');
        if (s.Length == 0) s = "service";
        return s.Length <= 150 ? s : s[..150].Trim('-');
    }

    /// <summary>一時テーブルへ一括投入し MERGE で反映する。戻り値は影響行数。</summary>
    private static int MergePrices(SqlConnection cn, PriceRowSet rows, CancellationToken ct)
    {
        if (rows.Rows.Count == 0) return 0;

        const string createTmp = """
            SET NOCOUNT ON;
            IF OBJECT_ID('tempdb..#price_stage') IS NOT NULL DROP TABLE #price_stage;
            CREATE TABLE #price_stage
            (
                service_id INT NOT NULL, region_id INT NOT NULL, meter_id NVARCHAR(60) NOT NULL,
                meter_name NVARCHAR(200) NULL, sku_name NVARCHAR(200) NOT NULL, product_name NVARCHAR(300) NULL,
                arm_sku_name NVARCHAR(200) NULL, price_type NVARCHAR(40) NOT NULL, reservation_term NVARCHAR(40) NOT NULL,
                unit_of_measure NVARCHAR(60) NULL, retail_price DECIMAL(28,12) NOT NULL, unit_price DECIMAL(28,12) NOT NULL,
                currency_code NCHAR(3) NOT NULL, tier_minimum_units DECIMAL(28,12) NOT NULL,
                is_primary_region BIT NOT NULL, effective_start DATETIME2(0) NULL, source NVARCHAR(30) NOT NULL
            );
            """;

        using (var cmd = new SqlCommand(createTmp, cn)) cmd.ExecuteNonQuery();

        var table = rows.ToDataTable();
        using (var bulk = new SqlBulkCopy(cn) { DestinationTableName = "#price_stage", BulkCopyTimeout = 600 })
        {
            foreach (DataColumn c in table.Columns) bulk.ColumnMappings.Add(c.ColumnName, c.ColumnName);
            bulk.WriteToServer(table);
        }

        ct.ThrowIfCancellationRequested();

        const string mergeSql = """
            SET NOCOUNT ON;
            MERGE dbo.t_service_price AS t
            USING #price_stage AS s
            ON  t.service_id = s.service_id
            AND t.region_id = s.region_id
            AND t.meter_id = s.meter_id
            AND t.sku_name = s.sku_name
            AND t.price_type = s.price_type
            AND t.reservation_term = s.reservation_term
            AND t.currency_code = s.currency_code
            WHEN MATCHED THEN UPDATE SET
                t.meter_name = s.meter_name, t.product_name = s.product_name, t.arm_sku_name = s.arm_sku_name,
                t.unit_of_measure = s.unit_of_measure, t.retail_price = s.retail_price, t.unit_price = s.unit_price,
                t.tier_minimum_units = s.tier_minimum_units, t.is_primary_region = s.is_primary_region,
                t.effective_start = s.effective_start, t.source = s.source, t.fetched_at = SYSDATETIME()
            WHEN NOT MATCHED BY TARGET THEN INSERT
                (service_id, region_id, meter_id, meter_name, sku_name, product_name, arm_sku_name, price_type,
                 reservation_term, unit_of_measure, retail_price, unit_price, currency_code, tier_minimum_units,
                 is_primary_region, effective_start, source)
                VALUES
                (s.service_id, s.region_id, s.meter_id, s.meter_name, s.sku_name, s.product_name, s.arm_sku_name,
                 s.price_type, s.reservation_term, s.unit_of_measure, s.retail_price, s.unit_price, s.currency_code,
                 s.tier_minimum_units, s.is_primary_region, s.effective_start, s.source);
            SELECT @@ROWCOUNT;
            """;

        int affected;
        using (var cmd = new SqlCommand(mergeSql, cn) { CommandTimeout = 900 })
            affected = Convert.ToInt32(cmd.ExecuteScalar());

        using (var cmd = new SqlCommand("SET NOCOUNT ON; DROP TABLE #price_stage;", cn)) cmd.ExecuteNonQuery();

        return affected;
    }

    /// <summary>一時テーブルへ流し込む行の入れ物。</summary>
    internal sealed class PriceRowSet
    {
        public List<object?[]> Rows { get; } = new();

        public DataTable ToDataTable()
        {
            var t = new DataTable();
            t.Columns.Add("service_id", typeof(int));
            t.Columns.Add("region_id", typeof(int));
            t.Columns.Add("meter_id", typeof(string));
            t.Columns.Add("meter_name", typeof(string));
            t.Columns.Add("sku_name", typeof(string));
            t.Columns.Add("product_name", typeof(string));
            t.Columns.Add("arm_sku_name", typeof(string));
            t.Columns.Add("price_type", typeof(string));
            t.Columns.Add("reservation_term", typeof(string));
            t.Columns.Add("unit_of_measure", typeof(string));
            t.Columns.Add("retail_price", typeof(decimal));
            t.Columns.Add("unit_price", typeof(decimal));
            t.Columns.Add("currency_code", typeof(string));
            t.Columns.Add("tier_minimum_units", typeof(decimal));
            t.Columns.Add("is_primary_region", typeof(bool));
            t.Columns.Add("effective_start", typeof(DateTime));
            t.Columns.Add("source", typeof(string));

            foreach (var row in Rows) t.Rows.Add(row);
            return t;
        }
    }
}
