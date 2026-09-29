using GcpConfigSim.Core.Models;

namespace GcpConfigSim.Core.Diagram;

/// <summary>構成図に載せる 1 サービス分の入力。</summary>
public sealed class DiagramInput
{
    public int ServiceId { get; init; }
    public string Label { get; init; } = string.Empty;
    public int LayerNo { get; init; }
    public int CategoryOrder { get; init; }
    public string? CategoryName { get; init; }
    public int? IconId { get; init; }
    public string? IconKey { get; init; }
    public decimal UnitPrice { get; init; }

    /// <summary>基準通貨 (USD) での単価。</summary>
    public decimal BaseUnitPrice { get; init; }

    public string? UnitOfMeasure { get; init; }
    public string? SkuName { get; init; }
    public decimal Quantity { get; init; } = 1m;
    public decimal MonthlyUnits { get; init; } = 1m;
    public string? Note { get; init; }
}

/// <summary>
/// 機能 (5)：選択したサービスから構成図を自動生成する。
/// カテゴリの layer_no を段に対応させ、0〜4 段を縦に積んだ本流、
/// 5 段 (ID・セキュリティ) と 6 段 (運用管理) を右の横断帯に置く。
/// </summary>
public static class DiagramBuilder
{
    /// <summary>本流として縦に積む段。</summary>
    public const int MaxMainLayer = 4;

    public static readonly IReadOnlyDictionary<int, string> LayerTitles = new Dictionary<int, string>
    {
        [0] = "エッジ / コンテンツ配信",
        [1] = "ネットワーク",
        [2] = "コンピューティング / アプリケーション",
        [3] = "データ",
        [4] = "統合 / AI / IoT",
        [5] = "ID・セキュリティ",
        [6] = "運用管理",
    };

    public static string LayerTitle(int layer) =>
        LayerTitles.TryGetValue(layer, out var t) ? t : $"レイヤー {layer}";

    /// <summary>入力から配置済みの構成を作る。</summary>
    public static Architecture Build(
        string name,
        IReadOnlyList<DiagramInput> inputs,
        GcpRegion? region = null,
        string currencyCode = "JPY",
        string layoutMode = LayoutModes.Layered,
        string? description = null,
        string? baseCurrencyCode = null)
    {
        var arch = new Architecture
        {
            ArchitectureName = name,
            Description = description,
            CurrencyCode = currencyCode,
            BaseCurrencyCode = string.IsNullOrWhiteSpace(baseCurrencyCode) ? Currencies.Base : baseCurrencyCode!,
            LayoutMode = layoutMode,
            RegionId = region?.RegionId,
            ArmRegionName = region?.ArmRegionName,
            RegionLabel = region?.RegionLabel,
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now,
        };

        var seq = 0;
        foreach (var i in inputs.OrderBy(x => x.LayerNo).ThenBy(x => x.CategoryOrder).ThenBy(x => x.Label, StringComparer.Ordinal))
        {
            // 配置方式にかかわらず本来の段を保持する。
            // グリッド配置は並べ方を変えるだけで、段の情報は捨てない
            // (捨ててしまうと階層配置へ戻せなくなる)。
            var layer = Math.Clamp(i.LayerNo, 0, 6);
            var cost = CalculateMonthlyCost(i.UnitPrice, i.MonthlyUnits, i.Quantity);
            var baseCost = CalculateMonthlyCost(i.BaseUnitPrice, i.MonthlyUnits, i.Quantity);

            arch.Nodes.Add(new ArchitectureNode
            {
                ServiceId = i.ServiceId,
                NodeLabel = i.Label,
                LayerNo = layer,
                SeqNo = ++seq,
                Quantity = i.Quantity,
                MonthlyUnits = i.MonthlyUnits,
                UnitPrice = i.UnitPrice,
                BaseUnitPrice = i.BaseUnitPrice,
                UnitOfMeasure = i.UnitOfMeasure,
                SkuName = i.SkuName,
                MonthlyCost = cost,
                BaseMonthlyCost = baseCost,
                IconId = i.IconId,
                IconKey = i.IconKey,
                CategoryName = i.CategoryName,
                Note = i.Note,
            });
        }

        Layout(arch);
        BuildEdges(arch);
        arch.MonthlyTotal = arch.Nodes.Sum(n => n.MonthlyCost);
        arch.BaseMonthlyTotal = arch.Nodes.Sum(n => n.BaseMonthlyCost);
        return arch;
    }

    /// <summary>月額 = 単価 × 月間使用量 × 数量。小数第 2 位で四捨五入する。</summary>
    public static decimal CalculateMonthlyCost(decimal unitPrice, decimal monthlyUnits, decimal quantity) =>
        decimal.Round(unitPrice * monthlyUnits * quantity, 2, MidpointRounding.AwayFromZero);

    /// <summary>グリッド配置での帯の名前。</summary>
    public const string GridBandTitle = "サービス一覧";

    /// <summary>既存ノードの座標を計算し直し、キャンバスサイズを決める。</summary>
    public static void Layout(Architecture arch)
    {
        if (arch.LayoutMode == LayoutModes.Grid)
        {
            LayoutGrid(arch);
            return;
        }

        var m = DiagramMetrics.CanvasMargin;
        var mainLayers = Enumerable.Range(0, MaxMainLayer + 1)
            .Select(l => (Layer: l, Nodes: arch.Nodes.Where(n => n.LayerNo == l).OrderBy(n => n.SeqNo).ToList()))
            .Where(x => x.Nodes.Count > 0)
            .ToList();

        var sideNodes = arch.Nodes.Where(n => n.LayerNo > MaxMainLayer).OrderBy(n => n.LayerNo).ThenBy(n => n.SeqNo).ToList();

        // 本流の幅は、最も列数が多い段に合わせる。
        var maxCols = mainLayers.Count == 0
            ? 1
            : mainLayers.Max(x => Math.Min(x.Nodes.Count, DiagramMetrics.MaxColumns));
        maxCols = Math.Max(1, maxCols);

        var mainWidth = maxCols * DiagramMetrics.NodeWidth
                      + (maxCols - 1) * DiagramMetrics.NodeGapX
                      + DiagramMetrics.BandPadding * 2;

        var y = m + DiagramMetrics.TitleHeight;

        foreach (var (layer, nodes) in mainLayers)
        {
            var bandTop = y;
            var contentTop = bandTop + DiagramMetrics.BandLabelHeight + DiagramMetrics.BandPadding;
            var rows = Chunk(nodes, DiagramMetrics.MaxColumns);

            var rowY = contentTop;
            foreach (var row in rows)
            {
                var rowWidth = row.Count * DiagramMetrics.NodeWidth + (row.Count - 1) * DiagramMetrics.NodeGapX;
                var startX = m + (mainWidth - rowWidth) / 2;

                for (var c = 0; c < row.Count; c++)
                {
                    row[c].PosX = startX + c * (DiagramMetrics.NodeWidth + DiagramMetrics.NodeGapX);
                    row[c].PosY = rowY;
                    row[c].Width = DiagramMetrics.NodeWidth;
                    row[c].Height = DiagramMetrics.NodeHeight;
                }
                rowY += DiagramMetrics.NodeHeight + DiagramMetrics.NodeGapY;
            }

            var bandHeight = rowY - DiagramMetrics.NodeGapY - bandTop + DiagramMetrics.BandPadding;
            y = bandTop + bandHeight + DiagramMetrics.BandGap;

            // 段の描画情報はノード側から復元できるので、ここでは保持しない。
            _ = layer;
        }

        var mainBottom = mainLayers.Count == 0 ? y : y - DiagramMetrics.BandGap;

        // 右側の横断帯。
        var sideX = m + mainWidth + DiagramMetrics.SidebarGap
                  + (DiagramMetrics.SidebarWidth - DiagramMetrics.NodeWidth) / 2;
        var sideY = m + DiagramMetrics.TitleHeight + DiagramMetrics.BandLabelHeight + DiagramMetrics.BandPadding;
        var lastSideLayer = -1;

        foreach (var n in sideNodes)
        {
            if (lastSideLayer >= 0 && n.LayerNo != lastSideLayer)
                sideY += DiagramMetrics.BandLabelHeight;   // 段が変わるところに小見出しを入れる
            lastSideLayer = n.LayerNo;

            n.PosX = sideX;
            n.PosY = sideY;
            n.Width = DiagramMetrics.NodeWidth;
            n.Height = DiagramMetrics.NodeHeight;
            sideY += DiagramMetrics.NodeHeight + DiagramMetrics.NodeGapY;
        }

        var sideBottom = sideNodes.Count == 0
            ? 0
            : sideY - DiagramMetrics.NodeGapY + DiagramMetrics.BandPadding;

        var width = m + mainWidth
                  + (sideNodes.Count > 0 ? DiagramMetrics.SidebarGap + DiagramMetrics.SidebarWidth : 0)
                  + m;
        var height = Math.Max(mainBottom, sideBottom) + DiagramMetrics.LegendHeight + m;

        arch.CanvasWidth = Math.Max(width, 760);
        arch.CanvasHeight = Math.Max(height, 480);
    }

    /// <summary>
    /// グリッド配置。段を無視して 1 つの帯に等幅で並べる。
    /// 各ノードの段 (LayerNo) は変えないので、階層配置へ戻せる。
    /// </summary>
    private static void LayoutGrid(Architecture arch)
    {
        var m = DiagramMetrics.CanvasMargin;
        var nodes = arch.Nodes.OrderBy(n => n.LayerNo).ThenBy(n => n.SeqNo).ToList();

        if (nodes.Count == 0)
        {
            arch.CanvasWidth = 760;
            arch.CanvasHeight = 480;
            return;
        }

        var cols = Math.Min(nodes.Count, DiagramMetrics.MaxColumns);
        var bandWidth = cols * DiagramMetrics.NodeWidth
                      + (cols - 1) * DiagramMetrics.NodeGapX
                      + DiagramMetrics.BandPadding * 2;

        var top = m + DiagramMetrics.TitleHeight;
        var rowY = top + DiagramMetrics.BandLabelHeight + DiagramMetrics.BandPadding;

        for (var i = 0; i < nodes.Count; i += cols)
        {
            var row = nodes.GetRange(i, Math.Min(cols, nodes.Count - i));
            var rowWidth = row.Count * DiagramMetrics.NodeWidth + (row.Count - 1) * DiagramMetrics.NodeGapX;
            var startX = m + (bandWidth - rowWidth) / 2;

            for (var c = 0; c < row.Count; c++)
            {
                row[c].PosX = startX + c * (DiagramMetrics.NodeWidth + DiagramMetrics.NodeGapX);
                row[c].PosY = rowY;
                row[c].Width = DiagramMetrics.NodeWidth;
                row[c].Height = DiagramMetrics.NodeHeight;
            }
            rowY += DiagramMetrics.NodeHeight + DiagramMetrics.NodeGapY;
        }

        var bottom = rowY - DiagramMetrics.NodeGapY + DiagramMetrics.BandPadding;

        arch.CanvasWidth = Math.Max(m + bandWidth + m, 760);
        arch.CanvasHeight = Math.Max(bottom + DiagramMetrics.LegendHeight + m, 480);
    }

    /// <summary>
    /// 隣り合う本流の段どうしを結ぶ。上の各ノードは横位置が最も近い下のノードへ、
    /// 入力線が付かなかった下のノードは最も近い上のノードから引く。
    /// グリッド配置では段をまたぐ流れを表さないので線は引かない。
    /// </summary>
    public static void BuildEdges(Architecture arch)
    {
        arch.Edges.Clear();
        if (arch.LayoutMode == LayoutModes.Grid) return;

        var bands = Enumerable.Range(0, MaxMainLayer + 1)
            .Select(l => arch.Nodes.Where(n => n.LayerNo == l).OrderBy(n => n.PosX).ToList())
            .Where(b => b.Count > 0)
            .ToList();

        for (var i = 0; i + 1 < bands.Count; i++)
        {
            var upper = bands[i];
            var lower = bands[i + 1];
            var pairs = new HashSet<(int, int)>();

            foreach (var u in upper)
            {
                var target = lower.OrderBy(l => Math.Abs(l.CenterX - u.CenterX)).ThenBy(l => l.SeqNo).First();
                pairs.Add((u.SeqNo, target.SeqNo));
            }

            var connected = pairs.Select(p => p.Item2).ToHashSet();
            foreach (var l in lower.Where(l => !connected.Contains(l.SeqNo)))
            {
                var source = upper.OrderBy(u => Math.Abs(u.CenterX - l.CenterX)).ThenBy(u => u.SeqNo).First();
                pairs.Add((source.SeqNo, l.SeqNo));
            }

            foreach (var (from, to) in pairs.OrderBy(p => p.Item1).ThenBy(p => p.Item2))
            {
                arch.Edges.Add(new ArchitectureEdge
                {
                    FromSeq = from,
                    ToSeq = to,
                    EdgeStyle = EdgeStyles.Solid,
                });
            }
        }
    }

    /// <summary>構成図の段の枠を描くための情報。レンダラーが使う。</summary>
    public static IReadOnlyList<DiagramBand> GetBands(Architecture arch)
    {
        var bands = new List<DiagramBand>();
        var m = DiagramMetrics.CanvasMargin;

        if (arch.LayoutMode == LayoutModes.Grid)
        {
            if (arch.Nodes.Count == 0) return bands;

            var cols = Math.Min(arch.Nodes.Count, DiagramMetrics.MaxColumns);
            var width = cols * DiagramMetrics.NodeWidth
                      + (cols - 1) * DiagramMetrics.NodeGapX
                      + DiagramMetrics.BandPadding * 2;
            var y = arch.Nodes.Min(n => n.PosY) - DiagramMetrics.BandPadding - DiagramMetrics.BandLabelHeight;
            var bottom = arch.Nodes.Max(n => n.Bottom) + DiagramMetrics.BandPadding;

            bands.Add(new DiagramBand(0, GridBandTitle, m, y, width, bottom - y, IsSidebar: false));
            return bands;
        }

        var mainLayers = Enumerable.Range(0, MaxMainLayer + 1)
            .Select(l => (Layer: l, Nodes: arch.Nodes.Where(n => n.LayerNo == l).ToList()))
            .Where(x => x.Nodes.Count > 0);

        var maxCols = arch.Nodes.Count == 0
            ? 1
            : Enumerable.Range(0, MaxMainLayer + 1)
                        .Select(l => arch.Nodes.Count(n => n.LayerNo == l))
                        .DefaultIfEmpty(1)
                        .Max();
        maxCols = Math.Max(1, Math.Min(maxCols, DiagramMetrics.MaxColumns));
        var mainWidth = maxCols * DiagramMetrics.NodeWidth
                      + (maxCols - 1) * DiagramMetrics.NodeGapX
                      + DiagramMetrics.BandPadding * 2;

        foreach (var (layer, nodes) in mainLayers)
        {
            var top = nodes.Min(n => n.PosY) - DiagramMetrics.BandPadding - DiagramMetrics.BandLabelHeight;
            var bottom = nodes.Max(n => n.Bottom) + DiagramMetrics.BandPadding;
            bands.Add(new DiagramBand(layer, LayerTitle(layer), m, top, mainWidth, bottom - top, IsSidebar: false));
        }

        var side = arch.Nodes.Where(n => n.LayerNo > MaxMainLayer).ToList();
        if (side.Count > 0)
        {
            var left = m + mainWidth + DiagramMetrics.SidebarGap;
            var top = side.Min(n => n.PosY) - DiagramMetrics.BandPadding - DiagramMetrics.BandLabelHeight;
            var bottom = side.Max(n => n.Bottom) + DiagramMetrics.BandPadding;
            bands.Add(new DiagramBand(99, "横断的サービス", left, top, DiagramMetrics.SidebarWidth, bottom - top, IsSidebar: true));
        }

        return bands;
    }

    private static List<List<T>> Chunk<T>(List<T> source, int size)
    {
        var result = new List<List<T>>();
        for (var i = 0; i < source.Count; i += size)
            result.Add(source.GetRange(i, Math.Min(size, source.Count - i)));
        return result;
    }
}

/// <summary>構成図の段 (帯) の矩形。</summary>
public sealed record DiagramBand(int Layer, string Title, int X, int Y, int Width, int Height, bool IsSidebar);
