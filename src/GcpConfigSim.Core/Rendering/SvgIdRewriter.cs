using System.Text.RegularExpressions;

namespace GcpConfigSim.Core.Rendering;

/// <summary>
/// 1 枚の SVG に複数のアイコン SVG を入れ子にすると、グラデーション等の id が衝突して
/// 描画が崩れる。取り込むアイコンごとに id へ接頭辞を付けて衝突を避ける。
/// </summary>
public static class SvgIdRewriter
{
    private static readonly Regex IdPattern =
        new(@"\bid\s*=\s*""(?<id>[^""]+)""", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>SVG 内のすべての id と、その参照 (url(#id) / href="#id") に接頭辞を付ける。</summary>
    public static string ApplyPrefix(string svg, string prefix)
    {
        if (string.IsNullOrEmpty(svg) || string.IsNullOrEmpty(prefix)) return svg;

        var ids = IdPattern.Matches(svg)
            .Select(m => m.Groups["id"].Value)
            .Where(id => id.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (ids.Length == 0) return svg;

        var result = svg;
        foreach (var id in ids)
        {
            var e = Regex.Escape(id);
            var replacement = prefix + id;

            result = Regex.Replace(result, $@"\bid\s*=\s*""{e}""", $@"id=""{replacement}""");
            result = Regex.Replace(result, $@"url\(\s*#{e}\s*\)", $"url(#{replacement})");
            result = Regex.Replace(result, $@"(?<attr>\bxlink:href|\bhref)\s*=\s*""#{e}""", $@"${{attr}}=""#{replacement}""");
        }
        return result;
    }

    /// <summary>外側の &lt;svg&gt; タグを除いた中身と、viewBox 相当の寸法を取り出す。</summary>
    public static (string Inner, double Width, double Height, string? ViewBox) Deconstruct(string svg)
    {
        var open = Regex.Match(svg, @"<svg\b[^>]*>", RegexOptions.IgnoreCase);
        var close = svg.LastIndexOf("</svg>", StringComparison.OrdinalIgnoreCase);

        if (!open.Success || close < 0)
            return (svg, 18, 18, null);

        var header = open.Value;
        var inner = svg.Substring(open.Index + open.Length, close - (open.Index + open.Length));

        var viewBox = Attr(header, "viewBox");
        var width = ParseLength(Attr(header, "width"));
        var height = ParseLength(Attr(header, "height"));

        if ((width <= 0 || height <= 0) && viewBox is not null)
        {
            var p = viewBox.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length == 4 &&
                double.TryParse(p[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var w) &&
                double.TryParse(p[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h))
            {
                width = w;
                height = h;
            }
        }

        if (width <= 0) width = 18;
        if (height <= 0) height = 18;
        return (inner, width, height, viewBox ?? $"0 0 {width} {height}");
    }

    private static string? Attr(string tag, string name)
    {
        var m = Regex.Match(tag, $@"\b{Regex.Escape(name)}\s*=\s*""(?<v>[^""]*)""", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups["v"].Value : null;
    }

    private static double ParseLength(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return 0;
        var digits = new string(raw.TakeWhile(c => char.IsDigit(c) || c == '.' || c == '-').ToArray());
        return double.TryParse(digits, System.Globalization.NumberStyles.Float,
                               System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
    }
}
