using System.Globalization;
using System.Text;

namespace GcpConfigSim.Core.Rendering;

/// <summary>
/// ノードのラベルを枠内に収めるための簡易折り返し。
/// 全角は 1.0 文字幅、半角は 0.55 文字幅として概算する
/// (SVG 出力側ではフォントメトリクスを使えないため、両方の描画で同じ規則に揃える)。
/// </summary>
public static class TextLayout
{
    public const double FullWidthRatio = 1.0;
    public const double HalfWidthRatio = 0.55;

    public static double MeasureEm(string text)
    {
        double w = 0;
        foreach (var ch in text) w += IsFullWidth(ch) ? FullWidthRatio : HalfWidthRatio;
        return w;
    }

    public static bool IsFullWidth(char ch)
    {
        if (ch < 0x2E80) return false;
        return ch is (>= '⺀' and <= '〾')      // CJK 部首・記号
                  or (>= 'ぁ' and <= '㏿')      // かな・互換
                  or (>= '㐀' and <= '䶿')
                  or (>= '一' and <= '鿿')      // CJK 統合漢字
                  or (>= '豈' and <= '﫿')
                  or (>= '＀' and <= '｠')      // 全角英数・記号
                  or (>= '￠' and <= '￦');
    }

    /// <summary>
    /// 文字列を指定ピクセル幅で折り返す。maxLines を超える分は末尾行に省略記号を付けて切り詰める。
    /// </summary>
    public static IReadOnlyList<string> Wrap(string? text, double maxWidthPx, double fontSizePx, int maxLines = 2)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<string>();
        if (fontSizePx <= 0) fontSizePx = 12;

        var maxEm = maxWidthPx / fontSizePx;
        if (maxEm <= 0) return new[] { text };

        var lines = new List<string>();
        var current = new StringBuilder();
        double currentEm = 0;

        foreach (var token in Tokenize(text))
        {
            var tokenEm = MeasureEm(token);

            if (currentEm > 0 && currentEm + tokenEm > maxEm)
            {
                lines.Add(current.ToString().TrimEnd());
                current.Clear();
                currentEm = 0;
                if (token == " ") continue;
            }

            // 1 トークンだけで幅を超える場合は文字単位で割る。
            if (tokenEm > maxEm)
            {
                foreach (var ch in token)
                {
                    var chEm = IsFullWidth(ch) ? FullWidthRatio : HalfWidthRatio;
                    if (currentEm + chEm > maxEm && currentEm > 0)
                    {
                        lines.Add(current.ToString().TrimEnd());
                        current.Clear();
                        currentEm = 0;
                    }
                    current.Append(ch);
                    currentEm += chEm;
                }
                continue;
            }

            current.Append(token);
            currentEm += tokenEm;
        }

        if (current.Length > 0) lines.Add(current.ToString().TrimEnd());
        if (lines.Count == 0) return Array.Empty<string>();

        if (lines.Count > maxLines)
        {
            var kept = lines.Take(maxLines).ToList();
            kept[^1] = Ellipsize(kept[^1], maxEm);
            return kept;
        }
        return lines;
    }

    private static string Ellipsize(string line, double maxEm)
    {
        const string ellipsis = "…";
        var limit = maxEm - MeasureEm(ellipsis);
        if (limit <= 0) return ellipsis;

        double w = 0;
        var sb = new StringBuilder();
        foreach (var ch in line)
        {
            var chEm = IsFullWidth(ch) ? FullWidthRatio : HalfWidthRatio;
            if (w + chEm > limit) break;
            sb.Append(ch);
            w += chEm;
        }
        return sb.ToString().TrimEnd() + ellipsis;
    }

    /// <summary>半角語はまとめて、全角文字は 1 文字ずつ返す。日本語は任意の位置で折り返せる。</summary>
    private static IEnumerable<string> Tokenize(string text)
    {
        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            if (IsFullWidth(ch))
            {
                if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); }
                yield return ch.ToString();
            }
            else if (ch is ' ' or '\t')
            {
                if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); }
                yield return " ";
            }
            else
            {
                sb.Append(ch);
                // 記号の直後は折り返せるようにする。
                if (ch is '/' or '-' or '_' or '.' or ',' or ')' or ']')
                {
                    yield return sb.ToString();
                    sb.Clear();
                }
            }
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    /// <summary>金額の表示文字列。通貨により記号と小数桁を変える。</summary>
    public static string FormatMoney(decimal value, string currencyCode)
    {
        var (symbol, digits) = currencyCode.ToUpperInvariant() switch
        {
            "JPY" => ("¥", 0),
            "USD" => ("$", 2),
            "EUR" => ("€", 2),
            _ => (currencyCode + " ", 2),
        };
        return symbol + value.ToString("N" + digits, CultureInfo.InvariantCulture);
    }
}
