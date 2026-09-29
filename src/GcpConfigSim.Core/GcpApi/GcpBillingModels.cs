using System.Text.Json.Serialization;

namespace GcpConfigSim.Core.GcpApi;

/// <summary>Cloud Billing Catalog API : services の応答。</summary>
public sealed class GcpServiceListResponse
{
    [JsonPropertyName("services")] public List<GcpBillingService> Services { get; set; } = new();
    [JsonPropertyName("nextPageToken")] public string? NextPageToken { get; set; }
}

/// <summary>課金対象サービス 1 件。</summary>
public sealed class GcpBillingService
{
    /// <summary>services/6F81-5844-456A の形。</summary>
    [JsonPropertyName("name")] public string? Name { get; set; }

    [JsonPropertyName("serviceId")] public string ServiceId { get; set; } = string.Empty;

    /// <summary>「Compute Engine」のような表示名。マスターとの突き合わせに使う。</summary>
    [JsonPropertyName("displayName")] public string DisplayName { get; set; } = string.Empty;

    [JsonPropertyName("businessEntityName")] public string? BusinessEntityName { get; set; }
}

/// <summary>Cloud Billing Catalog API : skus の応答。</summary>
public sealed class GcpSkuListResponse
{
    [JsonPropertyName("skus")] public List<GcpSku> Skus { get; set; } = new();
    [JsonPropertyName("nextPageToken")] public string? NextPageToken { get; set; }
}

/// <summary>課金単位 (SKU) 1 件。</summary>
public sealed class GcpSku
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("skuId")] public string SkuId { get; set; } = string.Empty;

    /// <summary>「N1 Predefined Instance Core running in Tokyo」のような説明。</summary>
    [JsonPropertyName("description")] public string? Description { get; set; }

    [JsonPropertyName("category")] public GcpSkuCategory? Category { get; set; }

    /// <summary>この SKU が適用されるリージョン。global を含むことがある。</summary>
    [JsonPropertyName("serviceRegions")] public List<string> ServiceRegions { get; set; } = new();

    [JsonPropertyName("pricingInfo")] public List<GcpPricingInfo> PricingInfo { get; set; } = new();

    [JsonPropertyName("serviceProviderName")] public string? ServiceProviderName { get; set; }
}

public sealed class GcpSkuCategory
{
    [JsonPropertyName("serviceDisplayName")] public string? ServiceDisplayName { get; set; }
    [JsonPropertyName("resourceFamily")] public string? ResourceFamily { get; set; }
    [JsonPropertyName("resourceGroup")] public string? ResourceGroup { get; set; }

    /// <summary>OnDemand / Preemptible / Commit1Yr など。</summary>
    [JsonPropertyName("usageType")] public string? UsageType { get; set; }
}

public sealed class GcpPricingInfo
{
    [JsonPropertyName("effectiveTime")] public DateTime? EffectiveTime { get; set; }
    [JsonPropertyName("summary")] public string? Summary { get; set; }
    [JsonPropertyName("pricingExpression")] public GcpPricingExpression? PricingExpression { get; set; }
    [JsonPropertyName("currencyConversionRate")] public double? CurrencyConversionRate { get; set; }
}

public sealed class GcpPricingExpression
{
    /// <summary>h / GiBy.mo / count など、課金の単位。</summary>
    [JsonPropertyName("usageUnit")] public string? UsageUnit { get; set; }

    /// <summary>「hour」「gibibyte month」のような読みやすい単位名。</summary>
    [JsonPropertyName("usageUnitDescription")] public string? UsageUnitDescription { get; set; }

    [JsonPropertyName("baseUnit")] public string? BaseUnit { get; set; }
    [JsonPropertyName("displayQuantity")] public double? DisplayQuantity { get; set; }
    [JsonPropertyName("tieredRates")] public List<GcpTieredRate> TieredRates { get; set; } = new();
}

public sealed class GcpTieredRate
{
    [JsonPropertyName("startUsageAmount")] public double StartUsageAmount { get; set; }
    [JsonPropertyName("unitPrice")] public GcpMoney? UnitPrice { get; set; }
}

/// <summary>
/// 金額。GCP は整数部 (units) と 10 億分の 1 単位の小数部 (nanos) に分けて返す。
/// 浮動小数の丸め誤差を避けるため、decimal に直してから使う。
/// </summary>
public sealed class GcpMoney
{
    [JsonPropertyName("currencyCode")] public string CurrencyCode { get; set; } = "USD";

    /// <summary>整数部。JSON では文字列で返る。</summary>
    [JsonPropertyName("units")] public string? Units { get; set; }

    /// <summary>10 億分の 1 単位の小数部。</summary>
    [JsonPropertyName("nanos")] public long Nanos { get; set; }

    public decimal ToDecimal()
    {
        var units = long.TryParse(Units, out var u) ? u : 0L;
        return units + (decimal)Nanos / 1_000_000_000m;
    }
}

/// <summary>取り込み時に扱いやすくした 1 件分の価格。</summary>
public sealed class GcpPriceRow
{
    public string ServiceId { get; init; } = string.Empty;
    public string ServiceDisplayName { get; init; } = string.Empty;
    public string SkuId { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string? ResourceFamily { get; init; }
    public string? ResourceGroup { get; init; }
    public string UsageType { get; init; } = "OnDemand";
    public string? UsageUnit { get; init; }
    public string? UsageUnitDescription { get; init; }
    public decimal UnitPrice { get; init; }
    public string CurrencyCode { get; init; } = "USD";
    public decimal StartUsageAmount { get; init; }
    public string? RegionCode { get; init; }
    public DateTime? EffectiveTime { get; init; }

    /// <summary>一覧の「代表 SKU」に出す識別子。</summary>
    public string DisplaySku =>
        !string.IsNullOrWhiteSpace(ResourceGroup) ? ResourceGroup!
        : !string.IsNullOrWhiteSpace(ResourceFamily) ? ResourceFamily!
        : SkuId;
}

/// <summary>取り込み対象の指定。</summary>
public sealed class GcpSkuQuery
{
    public string ServiceId { get; init; } = string.Empty;
    public string CurrencyCode { get; init; } = "JPY";

    /// <summary>絞り込むリージョン。global 扱いの SKU は常に取り込む。</summary>
    public string RegionCode { get; init; } = string.Empty;

    /// <summary>取り込む SKU 数の上限。0 以下なら無制限。</summary>
    public int MaxSkus { get; init; }

    /// <summary>OnDemand 以外 (確約利用・プリエンプティブ) も取り込むか。</summary>
    public bool IncludeCommitments { get; init; }
}

/// <summary>更新処理の進捗通知。</summary>
public sealed record UpdateProgress(string Phase, int Current, int Total, string? Detail = null)
{
    public int Percent => Total <= 0 ? 0 : (int)Math.Clamp(Current * 100L / Total, 0, 100);
}

/// <summary>更新処理の結果。</summary>
public sealed class UpdateResult
{
    public string Status { get; set; } = Models.UpdateStatuses.Success;
    public int Added { get; set; }
    public int Updated { get; set; }
    public int Skipped { get; set; }
    public int FetchedItems { get; set; }
    public int Pages { get; set; }
    public TimeSpan Elapsed { get; set; }
    public List<string> Notes { get; } = new();

    public string BuildMessage()
    {
        var head = $"取得 {FetchedItems:N0} 件 / {Pages} サービス、追加 {Added:N0}、更新 {Updated:N0}、" +
                   $"スキップ {Skipped:N0}、所要 {Elapsed.TotalSeconds:N1} 秒";
        return Notes.Count == 0 ? head : head + Environment.NewLine + string.Join(Environment.NewLine, Notes);
    }
}

/// <summary>API キーが未設定のときに投げる。画面はこれを捕まえて取得手順を案内する。</summary>
public sealed class GcpApiKeyMissingException : InvalidOperationException
{
    public GcpApiKeyMissingException()
        : base("""
            Cloud Billing API の API キーが設定されていません。

            Google Cloud には認証なしで使える料金 API がないため、(3) の更新には
            無料の API キーが必要です。次の手順で取得し、設定してください。

              1. Google Cloud コンソール → [API とサービス] → [ライブラリ]
                 から「Cloud Billing API」を有効にする
              2. [API とサービス] → [認証情報] → [認証情報を作成] → [API キー]
              3. 作成したキーを「キーを制限」で Cloud Billing API のみに限定する
              4. 本アプリの [ファイル] → [接続設定] で API キーを入力する

            キーが無くても、一覧・詳細・構成図の作成と保存は初期データで動作します。
            """)
    {
    }
}
