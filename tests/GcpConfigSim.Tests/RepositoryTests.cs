using GcpConfigSim.Core.Data;
using GcpConfigSim.Core.Diagram;
using GcpConfigSim.Core.Models;
using Microsoft.Data.SqlClient;

namespace GcpConfigSim.Tests;

/// <summary>SQL Server 上での読み書き。db/01_schema.sql と 02_seed.sql を流したテスト用 DB に対して実行する。</summary>
[Collection("database")]
public class RepositoryTests
{
    private readonly DatabaseFixture _db;

    public RepositoryTests(DatabaseFixture db)
    {
        _db = db;
        Assert.True(db.Available,
            $"SQL Server ({db.Server}) に接続できないためテストを実行できません。{db.SkipReason}");
    }

    private GcpRegion Japan => _db.Services.FindRegion("asia-northeast1")!;

    // ---------------------------------------------------------------- マスター

    [Fact]
    public void 分類は階層つきで読み出せる()
    {
        var categories = _db.Services.Master.GetCategories();

        Assert.True(categories.Count >= 16);
        Assert.All(categories, c => Assert.InRange(c.LayerNo, 0, 6));
        Assert.Contains(categories, c => c.CategoryCode == "compute");
        Assert.Contains(categories, c => c.CategoryCode == ServiceCatalogUpdaterFallback);
    }

    private const string ServiceCatalogUpdaterFallback = "other";

    [Fact]
    public void リージョンにグローバルが含まれる()
    {
        var regions = _db.Services.Master.GetRegions();

        Assert.Contains(regions, r => r.ArmRegionName == "asia-northeast1");
        var global = Assert.Single(regions, r => r.ArmRegionName == GcpRegion.GlobalRegionName);
        Assert.Equal(string.Empty, global.ApiRegionName);
    }

    [Fact]
    public void アプリ設定が読み書きできる()
    {
        var key = "TestSetting_" + Guid.NewGuid().ToString("N")[..8];

        _db.Services.Master.SaveSetting(key, "値1");
        Assert.Equal("値1", _db.Services.Master.GetSettings()[key]);

        _db.Services.Master.SaveSetting(key, "値2");
        Assert.Equal("値2", _db.Services.Master.GetSettings()[key]);
    }

    // ---------------------------------------------------------------- サービス一覧 (機能 1)

    [Fact]
    public void シードのサービスがすべて一覧に出る()
    {
        var rows = _db.Services.Services.GetCatalog(new ServiceQuery { RegionId = Japan.RegionId });

        Assert.Equal(62, rows.Count);
        Assert.All(rows, r =>
        {
            Assert.False(string.IsNullOrWhiteSpace(r.Service.DisplayName));
            Assert.False(string.IsNullOrWhiteSpace(r.Service.Summary));
            Assert.False(string.IsNullOrWhiteSpace(r.Service.CategoryName));
        });
    }

    [Fact]
    public void 分類で絞り込める()
    {
        var database = _db.Services.Master.GetCategories().First(c => c.CategoryCode == "database");
        var rows = _db.Services.Services.GetCatalog(new ServiceQuery
        {
            RegionId = Japan.RegionId,
            CategoryId = database.CategoryId,
        });

        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Equal(database.CategoryId, r.Service.CategoryId));
    }

    [Fact]
    public void キーワードは名前と概要の両方に効く()
    {
        var byName = _db.Services.Services.GetCatalog(new ServiceQuery
        {
            RegionId = Japan.RegionId,
            Keyword = "Kubernetes",
        });
        Assert.Contains(byName, r => r.Service.ServiceCode == "gke");

        // 「権威」はサービス名には現れず、Cloud DNS の機能概要にだけ出てくる。
        var bySummary = _db.Services.Services.GetCatalog(new ServiceQuery
        {
            RegionId = Japan.RegionId,
            Keyword = "権威",
        });
        Assert.Contains(bySummary, r => r.Service.ServiceCode == "cloud-dns");
    }

    [Fact]
    public void LIKEのワイルドカードは文字として扱われる()
    {
        // "%" をそのまま渡すと全件返ってしまう作りになっていないこと。
        // シードには "100% の SLA" のように % を含む説明があるため、
        // 「全件より明らかに少なく、かつ本当に % を含む行だけ」であることを見る。
        var all = _db.Services.Services.GetCatalog(new ServiceQuery { RegionId = Japan.RegionId });
        var rows = _db.Services.Services.GetCatalog(new ServiceQuery
        {
            RegionId = Japan.RegionId,
            Keyword = "%",
        });

        Assert.True(rows.Count < all.Count,
            $"% がワイルドカードとして扱われています ({rows.Count} / {all.Count} 件)。");
        Assert.All(rows, r => Assert.True(
            (r.Service.DisplayName + r.Service.ServiceName + r.Service.Summary + r.Service.Description)
                .Contains('%'),
            $"{r.Service.ServiceCode} は % を含まないのに一致しています。"));
    }

    [Fact]
    public void 詳細はIDで引ける()
    {
        var target = _db.Services.Services
            .GetCatalog(new ServiceQuery { RegionId = Japan.RegionId, Keyword = "Spanner" })
            .First();

        var detail = _db.Services.Services.GetById(target.Service.ServiceId);

        Assert.NotNull(detail);
        Assert.Equal("cloud-spanner", detail!.ServiceCode);
        Assert.False(string.IsNullOrWhiteSpace(detail.Description));
        Assert.StartsWith("https://cloud.google.com/", detail.DocUrl);
    }

    [Fact]
    public void 存在しないIDはnullを返す() => Assert.Null(_db.Services.Services.GetById(999_999));

    [Fact]
    public void 詳細画面からの編集が保存される()
    {
        var id = _db.Services.Services
            .GetCatalog(new ServiceQuery { RegionId = Japan.RegionId, Keyword = "Identity-Aware" })
            .First().Service.ServiceId;

        var before = _db.Services.Services.GetById(id)!;
        try
        {
            _db.Services.Services.UpdateEditableFields(
                id, "書き換えた概要", "書き換えた説明", "https://example.com/doc",
                "TestSku", "1 Hour", 123.5m, null, true);

            var after = _db.Services.Services.GetById(id)!;
            Assert.Equal("書き換えた概要", after.Summary);
            Assert.Equal("書き換えた説明", after.Description);
            Assert.Equal("https://example.com/doc", after.DocUrl);
            Assert.Equal("TestSku", after.DefaultSku);
            Assert.Equal(123.5m, after.DefaultMonthlyUnits);
        }
        finally
        {
            _db.Services.Services.UpdateEditableFields(
                id, before.Summary, before.Description, before.DocUrl,
                before.DefaultSku, before.DefaultUnit, before.DefaultMonthlyUnits,
                before.CategoryId, before.IsActive);
        }
    }

    // ---------------------------------------------------------------- 価格 (機能 3)

    [Fact]
    public void 代表価格は既定の課金単位に一致するものが選ばれる()
    {
        var service = _db.Services.Services
            .GetCatalog(new ServiceQuery { RegionId = Japan.RegionId, Keyword = "Cloud NAT" }).First().Service;

        var unit = service.DefaultUnit!;                 // Cloud NAT は "hour"
        Assert.False(string.IsNullOrWhiteSpace(unit));

        InsertPrice(service.ServiceId, Japan.RegionId, "m-gb", "Standard", 0.1m, "gibibyte");
        InsertPrice(service.ServiceId, Japan.RegionId, "m-hour", "Standard", 30.0m, unit);

        var row = _db.Services.Services
            .GetCatalog(new ServiceQuery { RegionId = Japan.RegionId, Keyword = "Cloud NAT" }).First();

        // default_unit と一致する課金単位なので、単価が高くてもこちらを採る。
        Assert.Equal(unit, row.RepresentativeUnit);
        Assert.Equal(30.0m, row.RepresentativePrice);
        Assert.Equal(30.0m * service.DefaultMonthlyUnits, row.EstimatedMonthlyCost);
    }

    [Fact]
    public void グローバル課金の価格は選択リージョンでも拾える()
    {
        var global = _db.Services.FindRegion(GcpRegion.GlobalRegionName)!;
        var service = _db.Services.Services
            .GetCatalog(new ServiceQuery { RegionId = Japan.RegionId, Keyword = "Cloud CDN" }).First().Service;

        InsertPrice(service.ServiceId, global.RegionId, "m-cdn", "Standard", 796.6m, "gibibyte");

        var row = _db.Services.Services
            .GetCatalog(new ServiceQuery { RegionId = Japan.RegionId, Keyword = "Cloud CDN" }).First();

        Assert.Equal(796.6m, row.RepresentativePrice);
    }

    [Fact]
    public void 同じリージョンの価格がグローバルより優先される()
    {
        var global = _db.Services.FindRegion(GcpRegion.GlobalRegionName)!;
        var service = _db.Services.Services
            .GetCatalog(new ServiceQuery { RegionId = Japan.RegionId, Keyword = "Cloud DNS" }).First().Service;

        var unit = service.DefaultUnit!;
        InsertPrice(service.ServiceId, global.RegionId, "m-g", "Global", 100m, unit);
        InsertPrice(service.ServiceId, Japan.RegionId, "m-jp", "Tokyo", 200m, unit);

        var row = _db.Services.Services
            .GetCatalog(new ServiceQuery { RegionId = Japan.RegionId, Keyword = "Cloud DNS" }).First();

        Assert.Equal(200m, row.RepresentativePrice);
    }

    [Fact]
    public void 価格ありのみで絞り込める()
    {
        var service = _db.Services.Services
            .GetCatalog(new ServiceQuery { RegionId = Japan.RegionId, Keyword = "Cloud Trace" }).First().Service;
        InsertPrice(service.ServiceId, Japan.RegionId, "m-trace", "Standard", 1.5m, "count");

        var rows = _db.Services.Services.GetCatalog(new ServiceQuery
        {
            RegionId = Japan.RegionId,
            PricedOnly = true,
        });

        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.NotNull(r.RepresentativePrice));
    }

    [Fact]
    public void 価格一覧は種別と単価の順で返る()
    {
        var service = _db.Services.Services
            .GetCatalog(new ServiceQuery { RegionId = Japan.RegionId, Keyword = "Cloud Armor" }).First().Service;

        InsertPrice(service.ServiceId, Japan.RegionId, "f1", "A", 30m, "count");
        InsertPrice(service.ServiceId, Japan.RegionId, "f2", "B", 10m, "count");

        var prices = _db.Services.Services.GetPrices(service.ServiceId, Japan.RegionId, "JPY");

        Assert.True(prices.Count >= 2);
        var consumption = prices.Where(p => p.PriceType == PriceTypes.OnDemand).Select(p => p.RetailPrice).ToList();
        Assert.Equal(consumption.OrderBy(x => x), consumption);
    }

    // ---------------------------------------------------------------- 構成の保存 (機能 6)

    [Fact]
    public void 構成を保存して同じ内容で読み戻せる()
    {
        var arch = BuildArchitecture("往復テスト");
        var id = _db.Services.Architectures.Save(arch);

        Assert.True(id > 0);
        var loaded = _db.Services.Architectures.Load(id);

        Assert.NotNull(loaded);
        Assert.Equal(arch.ArchitectureName, loaded!.ArchitectureName);
        Assert.Equal(arch.CurrencyCode, loaded.CurrencyCode);
        Assert.Equal(arch.CanvasWidth, loaded.CanvasWidth);
        Assert.Equal(arch.MonthlyTotal, loaded.MonthlyTotal);
        Assert.Equal(arch.Nodes.Count, loaded.Nodes.Count);
        Assert.Equal(arch.Edges.Count, loaded.Edges.Count);

        foreach (var original in arch.Nodes)
        {
            var copy = loaded.Nodes.Single(n => n.SeqNo == original.SeqNo);
            Assert.Equal(original.NodeLabel, copy.NodeLabel);
            Assert.Equal(original.LayerNo, copy.LayerNo);
            Assert.Equal(original.PosX, copy.PosX);
            Assert.Equal(original.PosY, copy.PosY);
            Assert.Equal(original.MonthlyCost, copy.MonthlyCost);
        }

        _db.Services.Architectures.Delete(id);
    }

    [Fact]
    public void 接続線は読み戻しても同じノードを結ぶ()
    {
        var arch = BuildArchitecture("接続線テスト");
        var id = _db.Services.Architectures.Save(arch);
        var loaded = _db.Services.Architectures.Load(id)!;

        var expected = arch.Edges.Select(e => (e.FromSeq, e.ToSeq)).OrderBy(x => x).ToList();
        var actual = loaded.Edges.Select(e => (e.FromSeq, e.ToSeq)).OrderBy(x => x).ToList();

        Assert.Equal(expected, actual);
        _db.Services.Architectures.Delete(id);
    }

    [Fact]
    public void 上書き保存でノードが二重にならない()
    {
        var arch = BuildArchitecture("上書きテスト");
        var id = _db.Services.Architectures.Save(arch);

        arch.ArchitectureName = "上書きテスト（改）";
        arch.Nodes.RemoveAt(arch.Nodes.Count - 1);
        DiagramBuilder.Layout(arch);
        DiagramBuilder.BuildEdges(arch);

        var sameId = _db.Services.Architectures.Save(arch);
        Assert.Equal(id, sameId);

        var loaded = _db.Services.Architectures.Load(id)!;
        Assert.Equal("上書きテスト（改）", loaded.ArchitectureName);
        Assert.Equal(arch.Nodes.Count, loaded.Nodes.Count);

        _db.Services.Architectures.Delete(id);
    }

    [Fact]
    public void 構成を削除するとノードと接続線も消える()
    {
        var arch = BuildArchitecture("削除テスト");
        var id = _db.Services.Architectures.Save(arch);

        _db.Services.Architectures.Delete(id);

        Assert.Null(_db.Services.Architectures.Load(id));
        Assert.Equal(0, CountRows("t_architecture_node", "architecture_id", id));
        Assert.Equal(0, CountRows("t_architecture_edge", "architecture_id", id));
    }

    [Fact]
    public void 同名の構成があるか判定できる()
    {
        var arch = BuildArchitecture("名前の重複");
        var id = _db.Services.Architectures.Save(arch);

        Assert.True(_db.Services.Architectures.NameExists("名前の重複"));
        Assert.False(_db.Services.Architectures.NameExists("名前の重複", excludeId: id));
        Assert.False(_db.Services.Architectures.NameExists("存在しない名前"));

        _db.Services.Architectures.Delete(id);
    }

    [Fact]
    public void 書き出し履歴が記録される()
    {
        var arch = BuildArchitecture("書き出し履歴");
        var id = _db.Services.Architectures.Save(arch);

        _db.Services.Architectures.AddExport(id, "PNG", @"C:\temp\a.png", 12345);
        _db.Services.Architectures.AddExport(id, "SVG", @"C:\temp\a.svg", 6789);

        var exports = _db.Services.Architectures.GetExports(id);
        Assert.Equal(2, exports.Count);
        Assert.Contains(exports, e => e.ExportFormat == "PNG" && e.FileSize == 12345);

        var summary = _db.Services.Architectures.GetSummaries().First(s => s.ArchitectureId == id);
        Assert.Equal(2, summary.ExportCount);
        Assert.Equal(arch.Nodes.Count, summary.NodeCount);

        _db.Services.Architectures.Delete(id);
    }

    // ---------------------------------------------------------------- 更新履歴

    [Fact]
    public void 更新履歴が開始から完了まで記録される()
    {
        var logId = _db.Services.Logs.Start(UpdateTypes.Price);
        _db.Services.Logs.Finish(logId, UpdateStatuses.Success, 10, 20, 30, "テストの実行");

        var entry = _db.Services.Logs.GetRecent(50).First(e => e.LogId == logId);

        Assert.Equal(UpdateTypes.Price, entry.UpdateType);
        Assert.Equal(UpdateStatuses.Success, entry.Status);
        Assert.Equal(10, entry.AddedCount);
        Assert.Equal(30, entry.SkippedCount);
        Assert.Equal("テストの実行", entry.Message);
        Assert.NotNull(entry.FinishedAt);
        Assert.NotNull(entry.Duration);

        Assert.NotNull(_db.Services.Logs.GetLastSuccess(UpdateTypes.Price));
    }

    [Fact]
    public void 失敗した更新は最終成功時刻に数えない()
    {
        var type = "test-" + Guid.NewGuid().ToString("N")[..8];
        var logId = _db.Services.Logs.Start(type);
        _db.Services.Logs.Finish(logId, UpdateStatuses.Failed, 0, 0, 0, "失敗");

        Assert.Null(_db.Services.Logs.GetLastSuccess(type));
    }

    // ---------------------------------------------------------------- 補助

    private Architecture BuildArchitecture(string name)
    {
        var rows = _db.Services.Services
            .GetCatalog(new ServiceQuery { RegionId = Japan.RegionId })
            .Where(r => new[]
            {
                "cloud-cdn", "cloud-load-balancing", "cloud-run",
                "cloud-sql", "pubsub", "kms", "cloud-monitoring",
            }.Contains(r.Service.ServiceCode))
            .ToList();

        Assert.NotEmpty(rows);

        var inputs = rows.Select(r => new DiagramInput
        {
            ServiceId = r.Service.ServiceId,
            Label = r.Service.DisplayName,
            LayerNo = r.Service.LayerNo,
            CategoryOrder = r.Service.CategoryOrder,
            CategoryName = r.Service.CategoryName,
            IconId = r.Service.IconId,
            UnitPrice = r.RepresentativePrice ?? 1.25m,
            UnitOfMeasure = r.RepresentativeUnit ?? "1 Hour",
            SkuName = r.RepresentativeSku ?? "Standard",
            MonthlyUnits = r.Service.DefaultMonthlyUnits,
        }).ToList();

        return DiagramBuilder.Build(name, inputs, Japan, "JPY", description: "テストで作った構成");
    }

    private void InsertPrice(int serviceId, int regionId, string meterId, string sku,
                             decimal price, string unit)
    {
        const string sql = """
            SET NOCOUNT ON;
            DELETE FROM dbo.t_service_price
            WHERE service_id = @sid AND region_id = @rid AND meter_id = @mid
              AND sku_name = @sku AND price_type = N'OnDemand' AND reservation_term = N''
              AND currency_code = N'JPY';

            INSERT INTO dbo.t_service_price
                (service_id, region_id, meter_id, meter_name, sku_name, price_type, reservation_term,
                 unit_of_measure, retail_price, unit_price, currency_code, source)
            VALUES (@sid, @rid, @mid, @mid, @sku, N'OnDemand', N'', @unit, @price, @price, N'JPY', N'test');
            """;

        using var cn = new SqlConnection(_db.ConnectionString);
        cn.Open();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@sid", serviceId);
        cmd.Parameters.AddWithValue("@rid", regionId);
        cmd.Parameters.AddWithValue("@mid", meterId);
        cmd.Parameters.AddWithValue("@sku", sku);
        cmd.Parameters.AddWithValue("@unit", unit);
        cmd.Parameters.AddWithValue("@price", price);
        cmd.ExecuteNonQuery();
    }

    private int CountRows(string table, string column, int value)
    {
        using var cn = new SqlConnection(_db.ConnectionString);
        cn.Open();
        using var cmd = new SqlCommand($"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.{table} WHERE {column} = @v", cn);
        cmd.Parameters.AddWithValue("@v", value);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }
}
