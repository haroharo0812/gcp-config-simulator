using GcpConfigSim.Core.Models;
using Microsoft.Data.SqlClient;

namespace GcpConfigSim.Core.Data;

/// <summary>サービス一覧の絞り込み条件。</summary>
public sealed class ServiceQuery
{
    /// <summary>代表価格を引くリージョン。</summary>
    public int RegionId { get; init; }

    public string CurrencyCode { get; init; } = Models.Currencies.Display;

    /// <summary>併記する基準通貨。Google Cloud の定価は USD 建てなので既定は USD。</summary>
    public string BaseCurrencyCode { get; init; } = Models.Currencies.Base;

    /// <summary>null なら全カテゴリ。</summary>
    public int? CategoryId { get; init; }

    /// <summary>サービス名／概要／分類の部分一致。</summary>
    public string? Keyword { get; init; }

    /// <summary>true なら価格が登録済みのサービスだけを返す。</summary>
    public bool PricedOnly { get; init; }

    public bool IncludeInactive { get; init; }
}

/// <summary>サービスマスターと代表価格の参照・更新。</summary>
public sealed class ServiceRepository
{
    private readonly SqlConnectionFactory _factory;

    public ServiceRepository(SqlConnectionFactory factory) => _factory = factory;

    /// <summary>
    /// 代表価格つきのサービス一覧を返す。
    ///
    /// 代表価格は月額概算 (単価 × default_monthly_units) の基になるため、
    /// まず default_unit と課金単位が一致するメーターを優先する。
    /// 単位が違うメーターを選ぶと「1 GB あたりの単価 × 730 時間」のような
    /// 意味の通らない概算になってしまう。
    /// 次に default_sku 一致、そのあと 0 より大きい最安メーターの順に選ぶ。
    /// </summary>
    private const string CatalogSql = """
        SET NOCOUNT ON;
        DECLARE @globalRegionId INT =
            (SELECT region_id FROM dbo.m_region WHERE arm_region_name = N'global');

        /* 表示通貨と基準通貨 (USD) の代表価格を、同じ規則でそれぞれ選ぶ。 */
        WITH ranked AS (
            SELECT  sp.service_id,
                    sp.retail_price,
                    sp.unit_of_measure,
                    sp.sku_name,
                    sp.currency_code,
                    ROW_NUMBER() OVER (
                        PARTITION BY sp.service_id, sp.currency_code
                        ORDER BY
                            -- 課金単位の一致を最優先にする。単位が違うメーターを選ぶと
                            -- 「1 GB あたりの単価 × 730 時間」のような計算になってしまう。
                            -- リージョンの一致はその次。グローバル課金のサービス
                            -- (CloudFront など) は、同じリージョンに別単位の行を持つことがある。
                            CASE WHEN s.default_unit IS NOT NULL AND sp.unit_of_measure = s.default_unit THEN 0 ELSE 1 END,
                            CASE WHEN sp.region_id = @regionId THEN 0 ELSE 1 END,
                            -- 代表 SKU は接尾一致でも拾う。AWS / Google Cloud の SKU 名は
                            -- APN1- のようなリージョン接頭辞が付くので、完全一致だけだと
                            -- リージョンを変えた途端に当たらなくなる。
                            CASE WHEN s.default_sku IS NOT NULL
                                  AND (sp.sku_name = s.default_sku
                                       OR sp.sku_name LIKE N'%' + s.default_sku) THEN 0 ELSE 1 END,
                            CASE WHEN sp.sku_name LIKE N'%Spot%'
                                   OR sp.sku_name LIKE N'%Low Priority%' THEN 1 ELSE 0 END,
                            CASE WHEN sp.retail_price > 0 THEN 0 ELSE 1 END,
                            sp.retail_price,
                            sp.sku_name
                    ) AS rn,
                    COUNT(*) OVER (PARTITION BY sp.service_id, sp.currency_code) AS price_count
            FROM dbo.t_service_price AS sp
            INNER JOIN dbo.m_service AS s ON s.service_id = sp.service_id
            WHERE (sp.region_id = @regionId OR sp.region_id = @globalRegionId)
              AND sp.currency_code IN (@currency, @baseCurrency)
              AND sp.price_type = @onDemand
              AND sp.reservation_term = N''
        ),
        p AS (SELECT * FROM ranked WHERE rn = 1 AND currency_code = @currency),
        b AS (SELECT * FROM ranked WHERE rn = 1 AND currency_code = @baseCurrency)
        SELECT  v.service_id, v.service_code, v.service_name, v.display_name_ja, v.summary, v.description,
                v.doc_url, v.icon_key, v.icon_id, v.default_sku, v.default_unit, v.default_monthly_units,
                v.service_family, v.is_seed, v.is_active, v.updated_at,
                v.category_id, v.category_code, v.category_name, v.layer_no, v.category_order,
                p.retail_price, p.unit_of_measure, p.sku_name AS rep_sku,
                b.retail_price AS base_retail_price,
                ISNULL(p.price_count, 0) AS price_count
        FROM dbo.v_service_catalog AS v
        LEFT JOIN p ON p.service_id = v.service_id
        LEFT JOIN b ON b.service_id = v.service_id
        WHERE (@includeInactive = 1 OR v.is_active = 1)
          AND (@categoryId IS NULL OR v.category_id = @categoryId)
          AND (@pricedOnly = 0 OR p.retail_price IS NOT NULL)
          AND (@keyword IS NULL
               OR v.service_name   LIKE @like
               OR v.display_name_ja LIKE @like
               OR v.summary        LIKE @like
               OR v.category_name  LIKE @like
               OR v.service_family LIKE @like)
        ORDER BY v.category_order, v.layer_no, v.service_name;
        """;

    public IReadOnlyList<ServiceCatalogRow> GetCatalog(ServiceQuery query)
    {
        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(CatalogSql, cn);
        cmd.Parameters.AddWithValue("@regionId", query.RegionId);
        cmd.Parameters.AddWithValue("@currency", query.CurrencyCode);
        cmd.Parameters.AddWithValue("@onDemand", Models.PriceTypes.OnDemand);
        cmd.Parameters.AddWithValue("@baseCurrency", query.BaseCurrencyCode);
        cmd.Parameters.AddWithValue("@categoryId", (object?)query.CategoryId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@pricedOnly", query.PricedOnly ? 1 : 0);
        cmd.Parameters.AddWithValue("@includeInactive", query.IncludeInactive ? 1 : 0);

        var kw = string.IsNullOrWhiteSpace(query.Keyword) ? null : query.Keyword.Trim();
        cmd.Parameters.AddWithValue("@keyword", (object?)kw ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@like", kw is null ? DBNull.Value : $"%{Escape(kw)}%");

        var list = new List<ServiceCatalogRow>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ServiceCatalogRow
            {
                Service = ReadService(r),
                RepresentativePrice = r.GetNullableDecimal("retail_price"),
                RepresentativeUnit = r.GetStringOrNull("unit_of_measure"),
                RepresentativeSku = r.GetStringOrNull("rep_sku"),
                CurrencyCode = query.CurrencyCode,
                BasePrice = r.GetNullableDecimal("base_retail_price"),
                BaseCurrencyCode = query.BaseCurrencyCode,
                PriceCount = r.GetInt32Or("price_count"),
            });
        }
        return list;
    }

    public GcpServiceItem? GetById(int serviceId)
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT service_id, service_code, service_name, display_name_ja, summary, description, doc_url,
                   icon_key, icon_id, default_sku, default_unit, default_monthly_units, service_family,
                   is_seed, is_active, updated_at, category_id, category_code, category_name, layer_no, category_order
            FROM dbo.v_service_catalog WHERE service_id = @id;
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@id", serviceId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadService(r) : null;
    }

    /// <summary>
    /// 詳細画面で表示する、そのサービスの全メーター価格。
    /// リージョンを持たないサービス (Front Door / CDN / DNS など) の分も拾えるよう、
    /// 指定リージョンとグローバルの両方を返す。
    /// </summary>
    public IReadOnlyList<ServicePrice> GetPrices(int serviceId, int regionId, string currencyCode)
    {
        const string sql = """
            SET NOCOUNT ON;
            DECLARE @globalRegionId INT =
                (SELECT region_id FROM dbo.m_region WHERE arm_region_name = N'global');

            SELECT price_id, service_id, region_id, meter_id, meter_name, sku_name, product_name, arm_sku_name,
                   price_type, reservation_term, unit_of_measure, retail_price, unit_price, currency_code,
                   tier_minimum_units, is_primary_region, effective_start, source, fetched_at
            FROM dbo.t_service_price
            WHERE service_id = @sid
              AND (region_id = @rid OR region_id = @globalRegionId)
              AND currency_code = @cur
            ORDER BY CASE WHEN region_id = @rid THEN 0 ELSE 1 END,
                     price_type, reservation_term, retail_price, sku_name;
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@sid", serviceId);
        cmd.Parameters.AddWithValue("@rid", regionId);
        cmd.Parameters.AddWithValue("@cur", currencyCode);

        var list = new List<ServicePrice>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ServicePrice
            {
                PriceId = r.GetInt64Or("price_id"),
                ServiceId = r.GetInt32Or("service_id"),
                RegionId = r.GetInt32Or("region_id"),
                MeterId = r.GetStringOrEmpty("meter_id"),
                MeterName = r.GetStringOrNull("meter_name"),
                SkuName = r.GetStringOrEmpty("sku_name"),
                ProductName = r.GetStringOrNull("product_name"),
                ArmSkuName = r.GetStringOrNull("arm_sku_name"),
                PriceType = r.GetStringOrEmpty("price_type"),
                ReservationTerm = r.GetStringOrEmpty("reservation_term"),
                UnitOfMeasure = r.GetStringOrNull("unit_of_measure"),
                RetailPrice = r.GetDecimalOr("retail_price"),
                UnitPrice = r.GetDecimalOr("unit_price"),
                CurrencyCode = r.GetStringOrEmpty("currency_code"),
                TierMinimumUnits = r.GetDecimalOr("tier_minimum_units"),
                IsPrimaryRegion = r.GetBooleanOr("is_primary_region"),
                EffectiveStart = r.GetNullableDateTime("effective_start"),
                Source = r.GetStringOrEmpty("source"),
                FetchedAt = r.GetDateTimeOr("fetched_at"),
            });
        }
        return list;
    }

    /// <summary>アイコン取り込み後に icon_key からアイコンを割り当てる。戻り値は割り当て件数。</summary>
    public int AssignIconsByKey(int packageId)
    {
        // 同じ icon_key のファイルが複数のフォルダーに入っていることがあるため、
        // icon_id が最小のものを 1 つだけ採って一意に決める。
        const string sql = """
            SET NOCOUNT ON;
            WITH pick AS (
                SELECT icon_key, MIN(icon_id) AS icon_id
                FROM dbo.t_icon WHERE package_id = @pkg
                GROUP BY icon_key
            )
            UPDATE s
            SET s.icon_id = p.icon_id, s.updated_at = SYSDATETIME()
            FROM dbo.m_service AS s
            INNER JOIN pick AS p ON p.icon_key = s.icon_key
            WHERE s.icon_key IS NOT NULL
              AND (s.icon_id IS NULL OR s.icon_id <> p.icon_id);
            SELECT @@ROWCOUNT;
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@pkg", packageId);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// <summary>詳細画面やアイコン一覧から、サービスに使うアイコンを差し替える。</summary>
    public void UpdateServiceIcon(int serviceId, int? iconId, string? iconKey)
    {
        const string sql = """
            SET NOCOUNT ON;
            UPDATE dbo.m_service
            SET icon_id = @icon,
                icon_key = ISNULL(@key, icon_key),
                updated_at = SYSDATETIME()
            WHERE service_id = @id;
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@id", serviceId);
        cmd.Parameters.AddWithValue("@icon", (object?)iconId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@key", (object?)iconKey ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>詳細画面から編集した機能概要・説明・既定値を保存する。</summary>
    public void UpdateEditableFields(int serviceId, string? summary, string? description, string? docUrl,
                                     string? defaultSku, string? defaultUnit, decimal defaultMonthlyUnits,
                                     int? categoryId, bool isActive)
    {
        const string sql = """
            SET NOCOUNT ON;
            UPDATE dbo.m_service
            SET summary = @summary,
                description = @description,
                doc_url = @docUrl,
                default_sku = @sku,
                default_unit = @unit,
                default_monthly_units = @units,
                category_id = ISNULL(@categoryId, category_id),
                is_active = @active,
                updated_at = SYSDATETIME()
            WHERE service_id = @id;
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@id", serviceId);
        cmd.Parameters.AddWithValue("@summary", (object?)summary ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@description", (object?)description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@docUrl", (object?)docUrl ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@sku", (object?)defaultSku ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@unit", (object?)defaultUnit ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@units", defaultMonthlyUnits);
        cmd.Parameters.AddWithValue("@categoryId", (object?)categoryId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@active", isActive);
        cmd.ExecuteNonQuery();
    }

    internal static GcpServiceItem ReadService(SqlDataReader r) => new()
    {
        ServiceId = r.GetInt32Or("service_id"),
        ServiceCode = r.GetStringOrEmpty("service_code"),
        ServiceName = r.GetStringOrEmpty("service_name"),
        DisplayNameJa = r.GetStringOrNull("display_name_ja"),
        CategoryId = r.GetInt32Or("category_id"),
        CategoryCode = r.GetStringOrEmpty("category_code"),
        CategoryName = r.GetStringOrEmpty("category_name"),
        LayerNo = r.GetInt32Or("layer_no"),
        CategoryOrder = r.GetInt32Or("category_order"),
        ServiceFamily = r.GetStringOrNull("service_family"),
        Summary = r.GetStringOrNull("summary"),
        Description = r.GetStringOrNull("description"),
        DocUrl = r.GetStringOrNull("doc_url"),
        IconKey = r.GetStringOrNull("icon_key"),
        IconId = r.GetNullableInt32("icon_id"),
        DefaultSku = r.GetStringOrNull("default_sku"),
        DefaultUnit = r.GetStringOrNull("default_unit"),
        DefaultMonthlyUnits = r.GetDecimalOr("default_monthly_units", 1m),
        IsSeed = r.GetBooleanOr("is_seed"),
        IsActive = r.GetBooleanOr("is_active"),
        UpdatedAt = r.GetDateTimeOr("updated_at"),
    };

    /// <summary>LIKE のワイルドカードを無効化する。</summary>
    private static string Escape(string s) =>
        s.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");
}
