using GcpConfigSim.Core.Data;
using GcpConfigSim.Core.Diagram;
using GcpConfigSim.Core.Models;

namespace GcpConfigSim.Tests;

/// <summary>
/// 機能 (4) を繰り返し実行したときの挙動。
/// 同じ版を取り込み直すと t_icon_package を作り直すため、
/// m_service.icon_id からの参照が残っていると外部キーに阻まれて失敗する。
/// </summary>
[Collection("database")]
public class IconReimportTests
{
    private readonly DatabaseFixture _db;

    public IconReimportTests(DatabaseFixture db)
    {
        _db = db;
        Assert.True(db.Available,
            $"SQL Server ({db.Server}) に接続できないためテストを実行できません。{db.SkipReason}");
    }

    private const string SampleSvg =
        """<svg xmlns="http://www.w3.org/2000/svg" width="18" height="18" viewBox="0 0 18 18"><circle cx="9" cy="9" r="8"/></svg>""";

    /// <summary>実際のパッケージと同じ形（サービスの icon_key に一致するアイコン）を作る。</summary>
    private int ImportPackage(string versionTag, out int assigned)
    {
        var packageId = _db.Services.Icons.CreatePackage(
            versionTag, $"https://example.invalid/{versionTag}.zip", 1024, "hash", null);

        // 公式 ZIP と同じく <名前>/<名前>.svg の形で、シードの icon_key に一致させる。
        var keys = new[] { "compute-engine", "cloud-run", "cloud-sql", "cloud-storage" };
        var icons = keys.Select((key, i) => new IconItem
        {
            PackageId = packageId,
            FileName = $"{key.Replace('-', '_')}.svg",
            IconFolder = key.Replace('-', '_'),
            IconNumber = null,
            IconKey = key,
            IconTitle = key,
            SvgContent = SampleSvg,
        }).ToList();

        _db.Services.Icons.BulkInsertIcons(packageId, icons);
        _db.Services.Icons.SetCurrent(packageId);
        assigned = _db.Services.Services.AssignIconsByKey(packageId);
        return packageId;
    }

    [Fact]
    public void 同じ版を取り込み直しても失敗しない()
    {
        var first = ImportPackage("V90", out var firstAssigned);
        Assert.True(firstAssigned > 0, "1 回目でアイコンが割り当てられていません。");

        // 2 回目。ここで fk_m_service_icon に阻まれて落ちていた。
        var second = ImportPackage("V90", out var secondAssigned);

        Assert.NotEqual(first, second);
        Assert.Equal(firstAssigned, secondAssigned);

        var current = _db.Services.Icons.GetCurrentPackage();
        Assert.NotNull(current);
        Assert.Equal("V90", current!.VersionTag);
        Assert.Equal(4, current.IconCount);

        CleanUp("V90");
    }

    [Fact]
    public void 取り込み直してもサービスのアイコンは復元される()
    {
        ImportPackage("V91", out _);

        var before = _db.Services.Services
            .GetCatalog(new ServiceQuery { RegionId = RegionId })
            .Where(r => r.Service.IconId is not null)
            .Select(r => r.Service.ServiceCode)
            .OrderBy(c => c, StringComparer.Ordinal)
            .ToList();

        ImportPackage("V91", out _);

        var after = _db.Services.Services
            .GetCatalog(new ServiceQuery { RegionId = RegionId })
            .Where(r => r.Service.IconId is not null)
            .Select(r => r.Service.ServiceCode)
            .OrderBy(c => c, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(before, after);
        Assert.NotEmpty(after);

        CleanUp("V91");
    }

    [Fact]
    public void 保存済み構成はアイコン再取り込み後も図柄を失わない()
    {
        ImportPackage("V92", out _);

        var rows = _db.Services.Services
            .GetCatalog(new ServiceQuery { RegionId = RegionId })
            .Where(r => r.Service.IconId is not null)
            .Take(3)
            .ToList();
        Assert.NotEmpty(rows);

        var arch = DiagramBuilder.Build("アイコン再取り込みの確認",
            rows.Select(r => new DiagramInput
            {
                ServiceId = r.Service.ServiceId,
                Label = r.Service.DisplayName,
                LayerNo = r.Service.LayerNo,
                IconId = r.Service.IconId,
                UnitPrice = 1m,
                MonthlyUnits = 1m,
            }).ToList(),
            _db.Services.FindRegion("asia-northeast1"));

        var id = _db.Services.Architectures.Save(arch);

        // 取り込み直すと t_icon の行は総入れ替えになり、保存した icon_id はどこも指さなくなる。
        ImportPackage("V92", out _);

        var loaded = _db.Services.Architectures.Load(id);
        Assert.NotNull(loaded);
        Assert.All(loaded!.Nodes, n =>
            Assert.True(n.IconId is not null, $"{n.NodeLabel} のアイコンが失われています。"));

        // 指し先が実在することも確かめる。
        var svgMap = _db.Services.Icons.GetSvgMap(loaded.Nodes.Select(n => n.IconId!.Value));
        Assert.All(loaded.Nodes, n => Assert.True(svgMap.ContainsKey(n.IconId!.Value)));

        _db.Services.Architectures.Delete(id);
        CleanUp("V92");
    }

    private int RegionId => _db.Services.FindRegion("asia-northeast1")!.RegionId;

    /// <summary>テスト用に作った版を消して、既定の状態へ戻す。</summary>
    private void CleanUp(string versionTag)
    {
        using var cn = new Microsoft.Data.SqlClient.SqlConnection(_db.ConnectionString);
        cn.Open();

        using var cmd = new Microsoft.Data.SqlClient.SqlCommand("""
            SET NOCOUNT ON;
            UPDATE s SET s.icon_id = NULL
            FROM dbo.m_service AS s
            INNER JOIN dbo.t_icon AS i ON i.icon_id = s.icon_id
            INNER JOIN dbo.t_icon_package AS p ON p.package_id = i.package_id
            WHERE p.version_tag = @tag;
            DELETE FROM dbo.t_icon_package WHERE version_tag = @tag;
            """, cn);
        cmd.Parameters.AddWithValue("@tag", versionTag);
        cmd.ExecuteNonQuery();
    }
}
