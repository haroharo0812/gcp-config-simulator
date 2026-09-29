using System.Xml.Linq;
using GcpConfigSim.Core.Data;
using GcpConfigSim.Core.Diagram;
using GcpConfigSim.Core.Models;
using GcpConfigSim.Core.Rendering;
using Microsoft.Data.SqlClient;

namespace GcpConfigSim.Tests;

/// <summary>
/// 基準通貨 (USD) の併記。
/// Google Cloud の定価は USD 建てで、円は換算値にあたるため、両方を持ち回って表示する。
/// </summary>
public class BaseCurrencyModelTests
{
    private static DiagramInput Input(int id, decimal jpy, decimal usd, decimal units = 730m, decimal qty = 1m) => new()
    {
        ServiceId = id,
        Label = $"サービス{id}",
        LayerNo = id % 5,
        UnitPrice = jpy,
        BaseUnitPrice = usd,
        MonthlyUnits = units,
        Quantity = qty,
        UnitOfMeasure = "1 Hour",
    };

    [Fact]
    public void 構成の合計は表示通貨と基準通貨の両方で出る()
    {
        var arch = DiagramBuilder.Build("併記", new[]
        {
            Input(1, 19.7557m, 0.1240m),
            Input(2, 3.0271m, 0.0190m),
        }, currencyCode: "JPY", baseCurrencyCode: "USD");

        Assert.Equal("JPY", arch.CurrencyCode);
        Assert.Equal("USD", arch.BaseCurrencyCode);
        Assert.True(arch.ShowBaseCurrency);

        Assert.Equal(arch.Nodes.Sum(n => n.MonthlyCost), arch.MonthlyTotal);
        Assert.Equal(arch.Nodes.Sum(n => n.BaseMonthlyCost), arch.BaseMonthlyTotal);
        Assert.True(arch.BaseMonthlyTotal > 0);
    }

    [Fact]
    public void ノードの基準通貨の月額も単価と使用量の積になる()
    {
        var arch = DiagramBuilder.Build("単価", new[] { Input(1, 19.7557m, 0.1240m, units: 730m, qty: 2m) },
            currencyCode: "JPY", baseCurrencyCode: "USD");

        var node = Assert.Single(arch.Nodes);
        Assert.Equal(DiagramBuilder.CalculateMonthlyCost(0.1240m, 730m, 2m), node.BaseMonthlyCost);
    }

    [Fact]
    public void 表示通貨が基準通貨と同じなら併記しない()
    {
        var arch = DiagramBuilder.Build("同一", new[] { Input(1, 0.124m, 0.124m) },
            currencyCode: "USD", baseCurrencyCode: "USD");

        Assert.False(arch.ShowBaseCurrency);
    }

    [Fact]
    public void 大文字小文字の違いは同じ通貨として扱う()
    {
        var arch = DiagramBuilder.Build("表記ゆれ", new[] { Input(1, 1m, 1m) },
            currencyCode: "usd", baseCurrencyCode: "USD");

        Assert.False(arch.ShowBaseCurrency);
    }

    [Fact]
    public void 一覧行の月額概算も両通貨で求まる()
    {
        var row = new ServiceCatalogRow
        {
            Service = new GcpServiceItem { DefaultMonthlyUnits = 730m },
            RepresentativePrice = 19.7557m,
            BasePrice = 0.1240m,
            CurrencyCode = "JPY",
            BaseCurrencyCode = "USD",
        };

        Assert.Equal(decimal.Round(19.7557m * 730m, 2, MidpointRounding.AwayFromZero), row.EstimatedMonthlyCost);
        Assert.Equal(decimal.Round(0.1240m * 730m, 2, MidpointRounding.AwayFromZero), row.EstimatedBaseMonthlyCost);
        Assert.True(row.ShowBaseCurrency);
    }

    [Fact]
    public void 基準通貨の価格が無ければnullになる()
    {
        var row = new ServiceCatalogRow
        {
            Service = new GcpServiceItem { DefaultMonthlyUnits = 730m },
            RepresentativePrice = 10m,
            BasePrice = null,
        };

        Assert.NotNull(row.EstimatedMonthlyCost);
        Assert.Null(row.EstimatedBaseMonthlyCost);
    }
}

/// <summary>構成図の描画に両通貨が出ること。</summary>
public class BaseCurrencyRenderingTests
{
    private static Architecture Build(string currency, string baseCurrency) =>
        DiagramBuilder.Build("描画", new[]
        {
            new DiagramInput
            {
                ServiceId = 1, Label = "Compute Engine", LayerNo = 2,
                UnitPrice = 19.7557m, BaseUnitPrice = 0.1240m,
                MonthlyUnits = 730m, UnitOfMeasure = "1 Hour", SkuName = "D2s v4",
            },
        },
        new GcpRegion { RegionId = 1, ArmRegionName = "asia-northeast1", RegionLabel = "東京" },
        currency, baseCurrencyCode: baseCurrency);

    [Fact]
    public void 副題に両通貨の合計が入る()
    {
        var arch = Build("JPY", "USD");
        var subtitle = SvgDiagramWriter.BuildSubtitle(arch);

        Assert.Contains("¥", subtitle);
        Assert.Contains("$", subtitle);
    }

    [Fact]
    public void 同じ通貨なら副題に併記しない()
    {
        var arch = Build("USD", "USD");
        var subtitle = SvgDiagramWriter.BuildSubtitle(arch);

        Assert.Contains("$", subtitle);
        Assert.DoesNotContain("¥", subtitle);
    }

    [Fact]
    public void ノードにも両通貨の月額が描かれる()
    {
        var arch = Build("JPY", "USD");
        var svg = SvgDiagramWriter.Compose(arch, DictionaryIconSource.Empty);

        var texts = XDocument.Parse(svg).Descendants()
            .Where(e => e.Name.LocalName == "text")
            .Select(e => e.Value)
            .ToList();

        Assert.Contains(texts, t => t.Contains("月額") && t.Contains("¥"));
        Assert.Contains(texts, t => t.StartsWith("$", StringComparison.Ordinal));
    }

    [Fact]
    public void 注記に基準通貨の説明が入る()
    {
        var arch = Build("JPY", "USD");
        var svg = SvgDiagramWriter.Compose(arch, DictionaryIconSource.Empty);

        Assert.Contains("USD 建ての定価", svg);
    }

    [Fact]
    public void 両通貨を描いてもSVGは妥当なまま()
    {
        var arch = Build("JPY", "USD");
        var svg = SvgDiagramWriter.Compose(arch, DictionaryIconSource.Empty);

        var doc = XDocument.Parse(svg);
        Assert.Equal("svg", doc.Root!.Name.LocalName);
    }
}

/// <summary>DB を通した両通貨の取り回し。</summary>
[Collection("database")]
public class BaseCurrencyRepositoryTests
{
    private readonly DatabaseFixture _db;

    public BaseCurrencyRepositoryTests(DatabaseFixture db)
    {
        _db = db;
        Assert.True(db.Available,
            $"SQL Server ({db.Server}) に接続できないためテストを実行できません。{db.SkipReason}");
    }

    private GcpRegion Japan => _db.Services.FindRegion("asia-northeast1")!;

    /// <summary>
    /// このテストが使うサービスの価格を総入れ替えする。
    /// 代表価格は同じサービスの他の行との比較で決まるため、
    /// 他のテストが入れた行が残っていると結果が実行順に左右される。
    /// </summary>
    private void ResetPrices(int serviceId)
    {
        using var cn = new SqlConnection(_db.ConnectionString);
        cn.Open();
        using var cmd = new SqlCommand(
            "SET NOCOUNT ON; DELETE FROM dbo.t_service_price WHERE service_id = @sid;", cn);
        cmd.Parameters.AddWithValue("@sid", serviceId);
        cmd.ExecuteNonQuery();
    }

    private void InsertPrice(int serviceId, string currency, decimal price, string unit)
    {
        const string sql = """
            SET NOCOUNT ON;
            DELETE FROM dbo.t_service_price
            WHERE service_id = @sid AND region_id = @rid AND meter_id = @mid AND currency_code = @cur;

            INSERT INTO dbo.t_service_price
                (service_id, region_id, meter_id, meter_name, sku_name, price_type, reservation_term,
                 unit_of_measure, retail_price, unit_price, currency_code, source)
            VALUES (@sid, @rid, @mid, N'test', N'Standard', N'OnDemand', N'', @unit, @p, @p, @cur, N'test');
            """;

        using var cn = new SqlConnection(_db.ConnectionString);
        cn.Open();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@sid", serviceId);
        cmd.Parameters.AddWithValue("@rid", Japan.RegionId);
        cmd.Parameters.AddWithValue("@mid", "base-cur-test");
        cmd.Parameters.AddWithValue("@unit", unit);
        cmd.Parameters.AddWithValue("@p", price);
        cmd.Parameters.AddWithValue("@cur", currency);
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void 一覧は表示通貨と基準通貨の代表価格を同時に返す()
    {
        var service = _db.Services.Services
            .GetCatalog(new ServiceQuery { RegionId = Japan.RegionId, Keyword = "Secret Manager" }).First().Service;

        ResetPrices(service.ServiceId);
        InsertPrice(service.ServiceId, "JPY", 30.27m, service.DefaultUnit ?? "1 Hour");
        InsertPrice(service.ServiceId, "USD", 0.19m, service.DefaultUnit ?? "1 Hour");

        var row = _db.Services.Services
            .GetCatalog(new ServiceQuery
            {
                RegionId = Japan.RegionId,
                CurrencyCode = "JPY",
                BaseCurrencyCode = "USD",
                Keyword = "Secret Manager",
            }).First();

        Assert.Equal(30.27m, row.RepresentativePrice);
        Assert.Equal(0.19m, row.BasePrice);
        Assert.Equal("USD", row.BaseCurrencyCode);
        Assert.True(row.ShowBaseCurrency);
    }

    [Fact]
    public void 基準通貨の価格が無くても一覧は返る()
    {
        var service = _db.Services.Services
            .GetCatalog(new ServiceQuery { RegionId = Japan.RegionId, Keyword = "Eventarc" }).First().Service;

        ResetPrices(service.ServiceId);
        InsertPrice(service.ServiceId, "JPY", 15.93m, service.DefaultUnit ?? "1K");

        var row = _db.Services.Services
            .GetCatalog(new ServiceQuery
            {
                RegionId = Japan.RegionId,
                CurrencyCode = "JPY",
                BaseCurrencyCode = "USD",
                Keyword = "Eventarc",
            }).First();

        Assert.Equal(15.93m, row.RepresentativePrice);
        Assert.Null(row.BasePrice);
        Assert.Null(row.EstimatedBaseMonthlyCost);
    }

    [Fact]
    public void 構成を保存すると基準通貨の金額も残る()
    {
        var rows = _db.Services.Services
            .GetCatalog(new ServiceQuery { RegionId = Japan.RegionId })
            .Take(3)
            .ToList();

        var arch = DiagramBuilder.Build("基準通貨の保存",
            rows.Select(r => new DiagramInput
            {
                ServiceId = r.Service.ServiceId,
                Label = r.Service.DisplayName,
                LayerNo = r.Service.LayerNo,
                UnitPrice = 100m,
                BaseUnitPrice = 0.63m,
                MonthlyUnits = 730m,
            }).ToList(),
            Japan, "JPY", baseCurrencyCode: "USD");

        var id = _db.Services.Architectures.Save(arch);
        try
        {
            var loaded = _db.Services.Architectures.Load(id)!;

            Assert.Equal("USD", loaded.BaseCurrencyCode);
            Assert.Equal(arch.BaseMonthlyTotal, loaded.BaseMonthlyTotal);
            Assert.All(loaded.Nodes, n =>
            {
                Assert.Equal(0.63m, n.BaseUnitPrice);
                Assert.True(n.BaseMonthlyCost > 0);
            });

            var summary = _db.Services.Architectures.GetSummaries().First(s => s.ArchitectureId == id);
            Assert.Equal("USD", summary.BaseCurrencyCode);
            Assert.Equal(arch.BaseMonthlyTotal, summary.BaseMonthlyTotal);
        }
        finally
        {
            _db.Services.Architectures.Delete(id);
        }
    }
}
