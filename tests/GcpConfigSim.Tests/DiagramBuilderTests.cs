using GcpConfigSim.Core.Diagram;
using GcpConfigSim.Core.Models;

namespace GcpConfigSim.Tests;

/// <summary>機能 (5)：構成図の自動生成 — 配置・接続・費用計算。</summary>
public class DiagramBuilderTests
{
    private static DiagramInput Input(int id, string label, int layer, decimal price = 1m,
                                      decimal units = 1m, decimal qty = 1m, string? unit = "1 Hour") => new()
    {
        ServiceId = id,
        Label = label,
        LayerNo = layer,
        CategoryName = $"分類{layer}",
        UnitPrice = price,
        MonthlyUnits = units,
        Quantity = qty,
        UnitOfMeasure = unit,
        SkuName = "Standard",
    };

    private static Architecture BuildThreeTier() => DiagramBuilder.Build("三層構成", new[]
    {
        Input(1, "Cloud CDN", 0),
        Input(2, "Cloud Load Balancing", 1),
        Input(3, "Cloud Run", 2),
        Input(4, "Cloud SQL", 3),
        Input(5, "Cloud KMS", 5),
        Input(6, "Cloud Monitoring", 6),
    });

    [Fact]
    public void すべてのノードが配置される()
    {
        var arch = BuildThreeTier();

        Assert.Equal(6, arch.Nodes.Count);
        Assert.All(arch.Nodes, n =>
        {
            Assert.True(n.Width > 0 && n.Height > 0);
            Assert.True(n.PosX >= 0 && n.PosY >= 0);
        });
    }

    [Fact]
    public void ノードの連番は1から振られ重複しない()
    {
        var arch = BuildThreeTier();
        var seqs = arch.Nodes.Select(n => n.SeqNo).OrderBy(x => x).ToArray();

        Assert.Equal(Enumerable.Range(1, arch.Nodes.Count).ToArray(), seqs);
    }

    [Fact]
    public void ノード同士が重ならない()
    {
        var arch = DiagramBuilder.Build("多数配置",
            Enumerable.Range(1, 24).Select(i => Input(i, $"サービス{i}", i % 7)).ToList());

        foreach (var a in arch.Nodes)
        {
            foreach (var b in arch.Nodes.Where(x => x.SeqNo != a.SeqNo))
            {
                var overlap = a.PosX < b.Right && b.PosX < a.Right &&
                              a.PosY < b.Bottom && b.PosY < a.Bottom;
                Assert.False(overlap, $"{a.NodeLabel} と {b.NodeLabel} が重なっています。");
            }
        }
    }

    [Fact]
    public void キャンバスはすべてのノードを内側に収める()
    {
        var arch = DiagramBuilder.Build("キャンバス",
            Enumerable.Range(1, 18).Select(i => Input(i, $"サービス{i}", i % 5)).ToList());

        Assert.All(arch.Nodes, n =>
        {
            Assert.True(n.Right <= arch.CanvasWidth, $"{n.NodeLabel} が右端をはみ出しています。");
            Assert.True(n.Bottom <= arch.CanvasHeight, $"{n.NodeLabel} が下端をはみ出しています。");
        });
    }

    [Fact]
    public void 本流の段は上から順に並ぶ()
    {
        var arch = BuildThreeTier();

        var mains = arch.Nodes.Where(n => n.LayerNo <= DiagramBuilder.MaxMainLayer)
                              .OrderBy(n => n.LayerNo).ToList();
        for (var i = 0; i + 1 < mains.Count; i++)
            Assert.True(mains[i].PosY < mains[i + 1].PosY,
                $"段 {mains[i].LayerNo} が段 {mains[i + 1].LayerNo} より下にあります。");
    }

    [Fact]
    public void 横断的サービスは本流の右側に置かれる()
    {
        var arch = BuildThreeTier();

        var mainRight = arch.Nodes.Where(n => n.LayerNo <= DiagramBuilder.MaxMainLayer).Max(n => n.Right);
        var sideLeft = arch.Nodes.Where(n => n.LayerNo > DiagramBuilder.MaxMainLayer).Min(n => n.PosX);

        Assert.True(sideLeft > mainRight, "横断帯が本流と重なっています。");
    }

    [Fact]
    public void 隣り合う段がすべて接続される()
    {
        var arch = BuildThreeTier();

        // 本流は 0,1,2,3 段があるので 3 本以上の接続ができる。
        Assert.True(arch.Edges.Count >= 3);

        var bySeq = arch.Nodes.ToDictionary(n => n.SeqNo);
        foreach (var e in arch.Edges)
        {
            var from = bySeq[e.FromSeq];
            var to = bySeq[e.ToSeq];
            Assert.True(from.LayerNo < to.LayerNo, "接続は必ず上の段から下の段へ向かう。");
            Assert.True(to.LayerNo <= DiagramBuilder.MaxMainLayer, "横断帯へは接続しない。");
        }
    }

    [Fact]
    public void 下の段のノードはすべて入力線を持つ()
    {
        var arch = DiagramBuilder.Build("扇形", new[]
        {
            Input(1, "入口", 0),
            Input(2, "A", 2), Input(3, "B", 2), Input(4, "C", 2), Input(5, "D", 2),
        });

        var incoming = arch.Edges.Select(e => e.ToSeq).ToHashSet();
        foreach (var n in arch.Nodes.Where(n => n.LayerNo == 2))
            Assert.Contains(n.SeqNo, incoming);
    }

    [Fact]
    public void 接続線に重複はない()
    {
        var arch = DiagramBuilder.Build("重複確認",
            Enumerable.Range(1, 12).Select(i => Input(i, $"S{i}", i % 4)).ToList());

        var pairs = arch.Edges.Select(e => (e.FromSeq, e.ToSeq)).ToList();
        Assert.Equal(pairs.Count, pairs.Distinct().Count());
    }

    [Theory]
    [InlineData(1.5, 730, 1, 1095)]
    [InlineData(0.000637, 100000, 1, 63.7)]
    [InlineData(10, 1, 3, 30)]
    [InlineData(0, 730, 2, 0)]
    public void 月額は単価と使用量と数量の積になる(double price, double units, double qty, double expected)
    {
        var actual = DiagramBuilder.CalculateMonthlyCost((decimal)price, (decimal)units, (decimal)qty);
        Assert.Equal((decimal)expected, actual);
    }

    [Fact]
    public void 月額は小数第2位で四捨五入される()
    {
        // 0.005 は繰り上げ (AwayFromZero)。銀行家丸めだと 0.00 になる。
        Assert.Equal(0.01m, DiagramBuilder.CalculateMonthlyCost(0.005m, 1m, 1m));
        Assert.Equal(1.24m, DiagramBuilder.CalculateMonthlyCost(0.1235m, 10m, 1m));
    }

    [Fact]
    public void 合計は各ノードの月額の和になる()
    {
        var arch = DiagramBuilder.Build("合計", new[]
        {
            Input(1, "A", 1, price: 10m, units: 730m),
            Input(2, "B", 2, price: 2.5m, units: 100m, qty: 3m),
        });

        Assert.Equal(7300m + 750m, arch.MonthlyTotal);
    }

    [Fact]
    public void グリッド配置では帯がひとつになり接続線を引かない()
    {
        var arch = DiagramBuilder.Build("グリッド", new[]
        {
            Input(1, "A", 0), Input(2, "B", 3), Input(3, "C", 6),
        }, layoutMode: LayoutModes.Grid);

        var band = Assert.Single(DiagramBuilder.GetBands(arch));
        Assert.Equal(DiagramBuilder.GridBandTitle, band.Title);
        Assert.Empty(arch.Edges);

        // すべて同じ行に、左から順に並ぶ。
        Assert.Single(arch.Nodes.Select(n => n.PosY).Distinct());
    }

    [Fact]
    public void グリッド配置でも各ノードの段は保たれる()
    {
        var arch = DiagramBuilder.Build("グリッド", new[]
        {
            Input(1, "A", 0), Input(2, "B", 3), Input(3, "C", 6),
        }, layoutMode: LayoutModes.Grid);

        Assert.Equal(new[] { 0, 3, 6 }, arch.Nodes.OrderBy(n => n.SeqNo).Select(n => n.LayerNo));
    }

    [Fact]
    public void 階層とグリッドを往復しても元の配置に戻る()
    {
        var arch = BuildThreeTier();

        var layeredPositions = arch.Nodes.ToDictionary(n => n.SeqNo, n => (n.PosX, n.PosY));
        var layeredEdges = arch.Edges.Select(e => (e.FromSeq, e.ToSeq)).OrderBy(x => x).ToList();

        arch.LayoutMode = LayoutModes.Grid;
        DiagramBuilder.Layout(arch);
        DiagramBuilder.BuildEdges(arch);
        Assert.Empty(arch.Edges);

        arch.LayoutMode = LayoutModes.Layered;
        DiagramBuilder.Layout(arch);
        DiagramBuilder.BuildEdges(arch);

        Assert.Equal(layeredPositions, arch.Nodes.ToDictionary(n => n.SeqNo, n => (n.PosX, n.PosY)));
        Assert.Equal(layeredEdges, arch.Edges.Select(e => (e.FromSeq, e.ToSeq)).OrderBy(x => x).ToList());
    }

    [Fact]
    public void グリッド配置でもノードは重ならずキャンバスに収まる()
    {
        var arch = DiagramBuilder.Build("グリッド多数",
            Enumerable.Range(1, 17).Select(i => Input(i, $"S{i}", i % 7)).ToList(),
            layoutMode: LayoutModes.Grid);

        foreach (var a in arch.Nodes)
        {
            Assert.True(a.Right <= arch.CanvasWidth);
            Assert.True(a.Bottom <= arch.CanvasHeight);
            foreach (var b in arch.Nodes.Where(x => x.SeqNo != a.SeqNo))
            {
                var overlap = a.PosX < b.Right && b.PosX < a.Right &&
                              a.PosY < b.Bottom && b.PosY < a.Bottom;
                Assert.False(overlap, $"{a.NodeLabel} と {b.NodeLabel} が重なっています。");
            }
        }
    }

    [Fact]
    public void 帯は含まれるノードを覆う()
    {
        var arch = BuildThreeTier();

        foreach (var band in DiagramBuilder.GetBands(arch))
        {
            var nodes = band.IsSidebar
                ? arch.Nodes.Where(n => n.LayerNo > DiagramBuilder.MaxMainLayer).ToList()
                : arch.Nodes.Where(n => n.LayerNo == band.Layer).ToList();

            foreach (var n in nodes)
            {
                Assert.True(n.PosX >= band.X, $"{n.NodeLabel} が帯の左に出ています。");
                Assert.True(n.Right <= band.X + band.Width, $"{n.NodeLabel} が帯の右に出ています。");
                Assert.True(n.PosY >= band.Y, $"{n.NodeLabel} が帯の上に出ています。");
                Assert.True(n.Bottom <= band.Y + band.Height, $"{n.NodeLabel} が帯の下に出ています。");
            }
        }
    }

    [Fact]
    public void 段が5つを超えるノード数のときは折り返す()
    {
        var arch = DiagramBuilder.Build("折り返し",
            Enumerable.Range(1, 8).Select(i => Input(i, $"S{i}", 2)).ToList());

        var rows = arch.Nodes.Select(n => n.PosY).Distinct().Count();
        Assert.Equal(2, rows);
        Assert.Equal(DiagramMetrics.MaxColumns, arch.Nodes.Count(n => n.PosY == arch.Nodes.Min(x => x.PosY)));
    }

    [Fact]
    public void ノードが空でもレイアウトは失敗しない()
    {
        var arch = DiagramBuilder.Build("空", Array.Empty<DiagramInput>());

        Assert.Empty(arch.Nodes);
        Assert.Empty(arch.Edges);
        Assert.True(arch.CanvasWidth > 0 && arch.CanvasHeight > 0);
        Assert.Equal(0m, arch.MonthlyTotal);
    }

    [Fact]
    public void 段の名称は0から6まで定義されている()
    {
        for (var layer = 0; layer <= 6; layer++)
            Assert.False(string.IsNullOrWhiteSpace(DiagramBuilder.LayerTitle(layer)));

        Assert.Contains("7", DiagramBuilder.LayerTitle(7));   // 未定義の段でも名前を返す
    }

    [Fact]
    public void リージョンと通貨が構成に引き継がれる()
    {
        var region = new GcpRegion { RegionId = 1, ArmRegionName = "asia-northeast1", RegionLabel = "東京" };
        var arch = DiagramBuilder.Build("引き継ぎ", new[] { Input(1, "A", 2) }, region, "USD");

        Assert.Equal(1, arch.RegionId);
        Assert.Equal("asia-northeast1", arch.ArmRegionName);
        Assert.Equal("東京", arch.RegionLabel);
        Assert.Equal("USD", arch.CurrencyCode);
    }
}
