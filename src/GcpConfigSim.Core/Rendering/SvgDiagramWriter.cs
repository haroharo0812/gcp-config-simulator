using System.Globalization;
using System.Security;
using System.Text;
using GcpConfigSim.Core.Diagram;
using GcpConfigSim.Core.Models;

namespace GcpConfigSim.Core.Rendering;

/// <summary>
/// 構成図を 1 枚の SVG として書き出す。公式アイコンの SVG は入れ子の &lt;svg&gt; として
/// そのまま埋め込むので、拡大しても劣化しない。
/// </summary>
public static class SvgDiagramWriter
{
    public static string Compose(Architecture arch, IIconSource icons)
    {
        var sb = new StringBuilder(64 * 1024);
        var w = arch.CanvasWidth;
        var h = arch.CanvasHeight;

        sb.Append(CultureInfo.InvariantCulture,
            $"""
            <?xml version="1.0" encoding="UTF-8" standalone="no"?>
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"
                 width="{w}" height="{h}" viewBox="0 0 {w} {h}" font-family="{DiagramTheme.FontFamily}">

            """);

        sb.Append(CultureInfo.InvariantCulture,
            $"""
              <defs>
                <marker id="acsArrow" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
                  <path d="M 0 0 L 10 5 L 0 10 z" fill="{DiagramTheme.EdgeStroke}"/>
                </marker>
              </defs>
              <rect x="0" y="0" width="{w}" height="{h}" fill="{DiagramTheme.Background}"/>

            """);

        AppendHeader(sb, arch);
        AppendBands(sb, arch);
        AppendEdges(sb, arch);
        AppendNodes(sb, arch, icons);
        AppendLegend(sb, arch);

        sb.AppendLine("</svg>");
        return sb.ToString();
    }

    private static void AppendHeader(StringBuilder sb, Architecture arch)
    {
        var x = DiagramMetrics.CanvasMargin;
        var y = DiagramMetrics.CanvasMargin;

        sb.Append(CultureInfo.InvariantCulture,
            $"""
              <g>
                <rect x="{x}" y="{y + 2}" width="5" height="26" rx="2.5" fill="{DiagramTheme.AccentBar}"/>
                <text x="{x + 14}" y="{y + 22}" font-size="{F(DiagramTheme.TitleFontSize)}" font-weight="600" fill="{DiagramTheme.TitleColor}">{Esc(arch.ArchitectureName)}</text>
                <text x="{x + 14}" y="{y + 44}" font-size="{F(DiagramTheme.SubTitleFontSize)}" fill="{DiagramTheme.SubTitleColor}">{Esc(BuildSubtitle(arch))}</text>
              </g>

            """);
    }

    internal static string BuildSubtitle(Architecture arch)
    {
        var parts = new List<string>
        {
            $"リージョン: {arch.RegionLabel ?? arch.ArmRegionName ?? "未指定"}",
            $"サービス数: {arch.Nodes.Count}",
            $"月額概算: {BuildTotalText(arch)}",
        };
        return string.Join("　/　", parts);
    }

    private static void AppendBands(StringBuilder sb, Architecture arch)
    {
        foreach (var band in DiagramBuilder.GetBands(arch))
        {
            var fill = band.IsSidebar ? DiagramTheme.SidebarFill : DiagramTheme.BandFillFor(band.Layer);
            var stroke = band.IsSidebar ? DiagramTheme.SidebarStroke : DiagramTheme.BandStrokeFor(band.Layer);
            var label = band.IsSidebar ? DiagramTheme.SidebarLabel : DiagramTheme.BandLabel;

            sb.Append(CultureInfo.InvariantCulture,
                $"""
                  <g>
                    <rect x="{band.X}" y="{band.Y}" width="{band.Width}" height="{band.Height}" rx="10"
                          fill="{fill}" stroke="{stroke}" stroke-width="1"/>
                    <text x="{band.X + DiagramMetrics.BandPadding}" y="{band.Y + 20}" font-size="{F(DiagramTheme.BandFontSize)}"
                          font-weight="600" fill="{label}">{Esc(band.Title)}</text>
                  </g>

                """);
        }

        // 横断帯の中で段が変わるところに小見出しを入れる。
        foreach (var (layer, node) in FirstNodePerSidebarLayer(arch))
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"""
                  <text x="{node.PosX}" y="{node.PosY - 8}" font-size="{F(DiagramTheme.NodeSubFontSize)}"
                        font-weight="600" fill="{DiagramTheme.SidebarLabel}">{Esc(DiagramBuilder.LayerTitle(layer))}</text>

                """);
        }
    }

    /// <summary>
    /// 月額合計の表示。Google Cloud の定価は USD 建てなので、円などで表示しているときは
    /// 基準通貨での金額を括弧で併記する。
    /// </summary>
    internal static string BuildTotalText(Architecture arch)
    {
        var total = TextLayout.FormatMoney(arch.MonthlyTotal, arch.CurrencyCode);
        return arch.ShowBaseCurrency
            ? $"{total}（{TextLayout.FormatMoney(arch.BaseMonthlyTotal, arch.BaseCurrencyCode)}）"
            : total;
    }

    internal static IEnumerable<(int Layer, ArchitectureNode Node)> FirstNodePerSidebarLayer(Architecture arch) =>
        arch.Nodes.Where(n => n.LayerNo > DiagramBuilder.MaxMainLayer)
                  .GroupBy(n => n.LayerNo)
                  .OrderBy(g => g.Key)
                  .Select(g => (g.Key, g.OrderBy(n => n.PosY).First()));

    private static void AppendEdges(StringBuilder sb, Architecture arch)
    {
        var bySeq = arch.Nodes.ToDictionary(n => n.SeqNo);

        foreach (var e in arch.Edges)
        {
            if (!bySeq.TryGetValue(e.FromSeq, out var from) || !bySeq.TryGetValue(e.ToSeq, out var to)) continue;

            var path = BuildEdgePath(from, to);
            var dash = e.EdgeStyle == EdgeStyles.Dashed ? @" stroke-dasharray=""6 4""" : string.Empty;

            sb.Append(CultureInfo.InvariantCulture,
                $"""
                  <path d="{path}" fill="none" stroke="{DiagramTheme.EdgeStroke}" stroke-width="1.6"{dash} marker-end="url(#acsArrow)"/>

                """);
        }
    }

    /// <summary>上のノードの下端から下のノードの上端へ、直角に折れる経路を作る。</summary>
    internal static string BuildEdgePath(ArchitectureNode from, ArchitectureNode to)
    {
        var x1 = from.CenterX;
        var y1 = from.Bottom;
        var x2 = to.CenterX;
        var y2 = to.PosY;
        var mid = y1 + (y2 - y1) / 2;

        return x1 == x2
            ? $"M {x1} {y1} L {x2} {y2 - 2}"
            : $"M {x1} {y1} L {x1} {mid} L {x2} {mid} L {x2} {y2 - 2}";
    }

    private static void AppendNodes(StringBuilder sb, Architecture arch, IIconSource icons)
    {
        var index = 0;
        foreach (var n in arch.Nodes.OrderBy(n => n.SeqNo))
        {
            index++;
            sb.Append(CultureInfo.InvariantCulture,
                $"""
                  <g>
                    <rect x="{n.PosX}" y="{n.PosY}" width="{n.Width}" height="{n.Height}" rx="8"
                          fill="{DiagramTheme.NodeFill}" stroke="{DiagramTheme.NodeStroke}" stroke-width="1.2"/>

                """);

            var iconX = n.PosX + 12;
            var iconY = n.PosY + 12;
            AppendIcon(sb, icons, n, iconX, iconY, DiagramMetrics.IconSize, index);

            var textX = iconX + DiagramMetrics.IconSize + 10;
            var textWidth = n.Right - 12 - textX;

            var lines = TextLayout.Wrap(n.NodeLabel, textWidth, DiagramTheme.NodeFontSize, maxLines: 3);
            var ty = (double)n.PosY + 26;
            foreach (var line in lines)
            {
                sb.Append(CultureInfo.InvariantCulture,
                    $"""    <text x="{textX}" y="{F(ty)}" font-size="{F(DiagramTheme.NodeFontSize)}" font-weight="600" fill="{DiagramTheme.NodeLabel}">{Esc(line)}</text>{'\n'}""");
                ty += DiagramTheme.NodeFontSize + 3;
            }

            var sub = BuildNodeSubLabel(n);
            if (sub is not null)
            {
                sb.Append(CultureInfo.InvariantCulture,
                    $"""    <text x="{n.PosX + 12}" y="{n.PosY + n.Height - 26}" font-size="{F(DiagramTheme.NodeSubFontSize)}" fill="{DiagramTheme.NodeSubLabel}">{Esc(sub)}</text>{'\n'}""");
            }

            var cost = $"月額 {TextLayout.FormatMoney(n.MonthlyCost, arch.CurrencyCode)}";
            sb.Append(CultureInfo.InvariantCulture,
                $"""    <text x="{n.PosX + 12}" y="{n.PosY + n.Height - 10}" font-size="{F(DiagramTheme.CostFontSize)}" font-weight="600" fill="{DiagramTheme.NodeCost}">{Esc(cost)}</text>{'\n'}""");

            // Google Cloud の定価は USD 建てなので、円などで表示しているときは右端に併記する。
            if (arch.ShowBaseCurrency)
            {
                var baseCost = TextLayout.FormatMoney(n.BaseMonthlyCost, arch.BaseCurrencyCode);
                sb.Append(CultureInfo.InvariantCulture,
                    $"""    <text x="{n.Right - 12}" y="{n.PosY + n.Height - 10}" font-size="{F(DiagramTheme.NodeSubFontSize)}" text-anchor="end" fill="{DiagramTheme.NodeSubLabel}">{Esc(baseCost)}</text>{'\n'}""");
            }

            sb.AppendLine("  </g>");
        }
    }

    /// <summary>ノード下部の補足行。SKU と数量を出す。</summary>
    internal static string? BuildNodeSubLabel(ArchitectureNode n)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(n.SkuName)) parts.Add(n.SkuName!);
        if (n.Quantity != 1m) parts.Add($"×{Trim(n.Quantity)}");
        if (!string.IsNullOrWhiteSpace(n.UnitOfMeasure)) parts.Add($"{Trim(n.MonthlyUnits)} {n.UnitOfMeasure}");
        return parts.Count == 0 ? null : string.Join(" / ", parts);
    }

    private static void AppendIcon(StringBuilder sb, IIconSource icons, ArchitectureNode n,
                                   int x, int y, int size, int index)
    {
        var svg = n.IconId is int id ? icons.GetSvg(id) : null;

        if (string.IsNullOrWhiteSpace(svg))
        {
            // アイコン未取得のときは頭文字の丸で代替する。
            var initial = string.IsNullOrEmpty(n.NodeLabel) ? "?" : n.NodeLabel[..1];
            sb.Append(CultureInfo.InvariantCulture,
                $"""
                    <circle cx="{x + size / 2}" cy="{y + size / 2}" r="{size / 2}" fill="#E6EEF7" stroke="#B7C6D6"/>
                    <text x="{x + size / 2}" y="{y + size / 2 + 5}" font-size="15" text-anchor="middle" fill="#3C5A78">{Esc(initial)}</text>

                """);
            return;
        }

        var (inner, iw, ih, viewBox) = SvgIdRewriter.Deconstruct(svg!);
        var prefixed = SvgIdRewriter.ApplyPrefix(inner, $"n{index}_");
        var vb = viewBox ?? $"0 0 {F(iw)} {F(ih)}";

        sb.Append(CultureInfo.InvariantCulture,
            $"""
                <svg x="{x}" y="{y}" width="{size}" height="{size}" viewBox="{vb}" overflow="visible">{prefixed}</svg>

            """);
    }

    private static void AppendLegend(StringBuilder sb, Architecture arch)
    {
        var x = DiagramMetrics.CanvasMargin;
        var y = arch.CanvasHeight - DiagramMetrics.CanvasMargin - 14;

        var currency = arch.ShowBaseCurrency
            ? $"{arch.CurrencyCode}（括弧内は {arch.BaseCurrencyCode} 建ての定価）"
            : arch.CurrencyCode;

        var text = $"作成: {arch.UpdatedAt:yyyy-MM-dd HH:mm} / 通貨: {currency} / " +
                   "月額は Cloud Billing Catalog API の単価 × 既定使用量 × 数量による概算です。実際の請求額とは異なります。";

        sb.Append(CultureInfo.InvariantCulture,
            $"""
              <text x="{x}" y="{y}" font-size="{F(DiagramTheme.LegendFontSize)}" fill="{DiagramTheme.LegendText}">{Esc(text)}</text>

            """);
    }

    private static string Trim(decimal d) =>
        d == decimal.Truncate(d)
            ? decimal.Truncate(d).ToString(CultureInfo.InvariantCulture)
            : d.ToString("0.####", CultureInfo.InvariantCulture);

    private static string F(double d) => d.ToString("0.##", CultureInfo.InvariantCulture);

    internal static string Esc(string? s) => s is null ? string.Empty : SecurityElement.Escape(s) ?? string.Empty;
}
