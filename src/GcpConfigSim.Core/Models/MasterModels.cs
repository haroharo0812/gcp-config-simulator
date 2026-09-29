namespace GcpConfigSim.Core.Models;

/// <summary>サービス分類。LayerNo が構成図の自動レイアウト段を決める。</summary>
public sealed class ServiceCategory
{
    public int CategoryId { get; init; }
    public string CategoryCode { get; init; } = string.Empty;
    public string CategoryName { get; init; } = string.Empty;
    public string? IconFolder { get; init; }
    public int LayerNo { get; init; }
    public int DisplayOrder { get; init; }
    public bool IsActive { get; init; }

    public override string ToString() => CategoryName;
}

/// <summary>Google Cloud のリージョン。arm_region_name が global の行はリージョン非依存の課金を表す。</summary>
public sealed class GcpRegion
{
    public const string GlobalRegionName = "global";

    public int RegionId { get; init; }
    public string ArmRegionName { get; init; } = string.Empty;
    public string RegionLabel { get; init; } = string.Empty;
    public string? Geography { get; init; }
    public int DisplayOrder { get; init; }
    public bool IsActive { get; init; }

    /// <summary>Cloud Billing Catalog API へ渡すリージョン名。グローバル課金は空文字で表す。</summary>
    public string ApiRegionName =>
        string.Equals(ArmRegionName, GlobalRegionName, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : ArmRegionName;

    public override string ToString() => $"{RegionLabel} [{ArmRegionName}]";
}

/// <summary>サービスマスター 1 件。</summary>
public sealed class GcpServiceItem
{
    public int ServiceId { get; init; }
    public string ServiceCode { get; init; } = string.Empty;
    public string ServiceName { get; init; } = string.Empty;
    public string? DisplayNameJa { get; init; }
    public int CategoryId { get; init; }
    public string CategoryCode { get; init; } = string.Empty;
    public string CategoryName { get; init; } = string.Empty;
    public int LayerNo { get; init; }
    public int CategoryOrder { get; init; }
    public string? ServiceFamily { get; init; }
    public string? Summary { get; init; }
    public string? Description { get; init; }
    public string? DocUrl { get; init; }
    public string? IconKey { get; init; }
    public int? IconId { get; init; }
    public string? DefaultSku { get; init; }
    public string? DefaultUnit { get; init; }
    public decimal DefaultMonthlyUnits { get; init; } = 1m;
    public bool IsSeed { get; init; }
    public bool IsActive { get; init; }
    public DateTime UpdatedAt { get; init; }

    /// <summary>一覧表示に使う名称。日本語表示名があればそれを優先する。</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(DisplayNameJa) ? ServiceName : DisplayNameJa!;

    public override string ToString() => DisplayName;
}

/// <summary>価格。Cloud Billing Catalog API の 1 SKU に相当する。</summary>
public sealed class ServicePrice
{
    public long PriceId { get; init; }
    public int ServiceId { get; init; }
    public int RegionId { get; init; }
    public string MeterId { get; init; } = string.Empty;
    public string? MeterName { get; init; }
    public string SkuName { get; init; } = string.Empty;
    public string? ProductName { get; init; }
    public string? ArmSkuName { get; init; }
    public string PriceType { get; init; } = PriceTypes.OnDemand;
    public string ReservationTerm { get; init; } = string.Empty;
    public string? UnitOfMeasure { get; init; }
    public decimal RetailPrice { get; init; }
    public decimal UnitPrice { get; init; }
    public string CurrencyCode { get; init; } = "JPY";
    public decimal TierMinimumUnits { get; init; }
    public bool IsPrimaryRegion { get; init; }
    public DateTime? EffectiveStart { get; init; }
    public string Source { get; init; } = "seed";
    public DateTime FetchedAt { get; init; }
}

/// <summary>
/// 一覧画面の 1 行。サービス情報と代表価格を束ねたもの。
///
/// Google Cloud の定価は USD 建てで、円は換算値にあたる。金額の根拠が追えるよう、
/// 表示通貨 (既定は JPY) と基準通貨 (USD) の両方を持つ。
/// </summary>
public sealed class ServiceCatalogRow
{
    public GcpServiceItem Service { get; init; } = new();

    public decimal? RepresentativePrice { get; init; }
    public string? RepresentativeUnit { get; init; }
    public string? RepresentativeSku { get; init; }
    public string CurrencyCode { get; init; } = "JPY";
    public int PriceCount { get; init; }

    /// <summary>基準通貨での単価。未取得なら null。</summary>
    public decimal? BasePrice { get; init; }

    public string BaseCurrencyCode { get; init; } = Currencies.Base;

    /// <summary>表示通貨と基準通貨が同じとき、併記は不要になる。</summary>
    public bool ShowBaseCurrency =>
        !string.Equals(CurrencyCode, BaseCurrencyCode, StringComparison.OrdinalIgnoreCase);

    /// <summary>既定使用量で月額換算した概算。価格が取得できていない場合は null。</summary>
    public decimal? EstimatedMonthlyCost => Multiply(RepresentativePrice);

    /// <summary>基準通貨での月額概算。</summary>
    public decimal? EstimatedBaseMonthlyCost => Multiply(BasePrice);

    private decimal? Multiply(decimal? price) =>
        price is null
            ? null
            : decimal.Round(price.Value * Service.DefaultMonthlyUnits, 2, MidpointRounding.AwayFromZero);
}

/// <summary>通貨コードの既定値。</summary>
/// <summary>
/// 価格の種別。
/// Cloud Billing Catalog API は従量課金を "OnDemand"、確約利用を "Commit1Yr" などと表す。
/// 一覧の代表価格と月額概算は従量課金だけを使う。
/// </summary>
public static class PriceTypes
{
    public const string OnDemand = "OnDemand";
}

public static class Currencies
{
    /// <summary>画面の既定表示通貨。</summary>
    public const string Display = "JPY";

    /// <summary>併記する基準通貨。Google Cloud の定価はこの通貨で決まる。</summary>
    public const string Base = "USD";

    /// <summary>選べる通貨。</summary>
    public static readonly string[] Supported = { "JPY", "USD", "EUR" };
}

/// <summary>アプリ設定 1 件（m_app_setting）。</summary>
public sealed class AppSetting
{
    public string Key { get; init; } = string.Empty;
    public string? Value { get; init; }
    public string? Remarks { get; init; }
}
