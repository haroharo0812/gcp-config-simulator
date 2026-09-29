using GcpConfigSim.Core.Rendering;

namespace GcpConfigSim.Tests;

/// <summary>SVG の id 付け替えと、ラベル折り返し・金額表記。</summary>
public class SvgIdRewriterTests
{
    [Fact]
    public void idと参照の両方に接頭辞が付く()
    {
        const string svg = """<g><linearGradient id="a"/><rect fill="url(#a)"/></g>""";

        var result = SvgIdRewriter.ApplyPrefix(svg, "n1_");

        Assert.Contains(@"id=""n1_a""", result);
        Assert.Contains("url(#n1_a)", result);
    }

    [Fact]
    public void href参照にも接頭辞が付く()
    {
        const string svg = """<g><path id="p"/><use xlink:href="#p"/><use href="#p"/></g>""";

        var result = SvgIdRewriter.ApplyPrefix(svg, "n2_");

        Assert.Contains(@"xlink:href=""#n2_p""", result);
        Assert.Contains(@"href=""#n2_p""", result);
        Assert.DoesNotContain(@"""#p""", result);
    }

    [Fact]
    public void 前方一致するidを取り違えない()
    {
        // "a" の置換が "ab" の参照を壊さないこと。
        const string svg = """<g><linearGradient id="a"/><linearGradient id="ab"/><rect fill="url(#ab)"/><circle fill="url(#a)"/></g>""";

        var result = SvgIdRewriter.ApplyPrefix(svg, "x_");

        Assert.Contains("url(#x_ab)", result);
        Assert.Contains("url(#x_a)", result);
        Assert.DoesNotContain("url(#x_ab)b", result);
    }

    [Fact]
    public void idが無ければそのまま返す()
    {
        const string svg = "<g><rect fill=\"#fff\"/></g>";
        Assert.Equal(svg, SvgIdRewriter.ApplyPrefix(svg, "n_"));
    }

    [Fact]
    public void 外側のsvgタグを外して中身と寸法を取り出す()
    {
        const string svg = """<svg xmlns="http://www.w3.org/2000/svg" width="18" height="18" viewBox="0 0 18 18"><circle/></svg>""";

        var (inner, w, h, viewBox) = SvgIdRewriter.Deconstruct(svg);

        Assert.Equal("<circle/>", inner);
        Assert.Equal(18, w);
        Assert.Equal(18, h);
        Assert.Equal("0 0 18 18", viewBox);
    }

    [Fact]
    public void widthが無くてもviewBoxから寸法を求める()
    {
        const string svg = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 32"><rect/></svg>""";

        var (_, w, h, _) = SvgIdRewriter.Deconstruct(svg);

        Assert.Equal(24, w);
        Assert.Equal(32, h);
    }

    [Fact]
    public void 単位付きのwidthも読み取れる()
    {
        const string svg = """<svg width="18px" height="18px"><rect/></svg>""";

        var (_, w, h, _) = SvgIdRewriter.Deconstruct(svg);

        Assert.Equal(18, w);
        Assert.Equal(18, h);
    }

    [Fact]
    public void svgタグでない入力は既定の寸法で返す()
    {
        var (inner, w, h, _) = SvgIdRewriter.Deconstruct("これはSVGではない");

        Assert.Equal("これはSVGではない", inner);
        Assert.Equal(18, w);
        Assert.Equal(18, h);
    }
}

/// <summary>ラベル折り返しと金額表記。</summary>
public class TextLayoutTests
{
    [Fact]
    public void 全角は半角より広く数える()
    {
        Assert.True(TextLayout.MeasureEm("あああ") > TextLayout.MeasureEm("aaa"));
        Assert.Equal(3.0, TextLayout.MeasureEm("あいう"), 3);
    }

    [Theory]
    [InlineData('あ', true)]
    [InlineData('漢', true)]
    [InlineData('Ａ', true)]
    [InlineData('A', false)]
    [InlineData('1', false)]
    [InlineData('/', false)]
    public void 全角判定(char ch, bool expected) => Assert.Equal(expected, TextLayout.IsFullWidth(ch));

    [Fact]
    public void 幅に収まる文字列は折り返さない()
    {
        var lines = TextLayout.Wrap("Cloud Run", 200, 12);
        Assert.Single(lines);
        Assert.Equal("Cloud Run", lines[0]);
    }

    [Fact]
    public void 長い文字列は指定幅で折り返す()
    {
        var lines = TextLayout.Wrap("Google Kubernetes Engine クラスター", 90, 12, maxLines: 4);

        Assert.True(lines.Count > 1);
        Assert.All(lines, l => Assert.True(TextLayout.MeasureEm(l) * 12 <= 90 + 12,
            $"行が幅を超えています: {l}"));
    }

    [Fact]
    public void 日本語は任意の位置で折り返せる()
    {
        var lines = TextLayout.Wrap("これは日本語のとても長いサービス名です", 60, 12, maxLines: 5);
        Assert.True(lines.Count >= 3);
    }

    [Fact]
    public void 行数の上限を超える分は省略記号で切る()
    {
        var lines = TextLayout.Wrap("これは非常に長い日本語のサービス名であり二行には収まりません", 60, 12, maxLines: 2);

        Assert.Equal(2, lines.Count);
        Assert.EndsWith("…", lines[1]);
    }

    [Fact]
    public void 空文字は空の結果になる()
    {
        Assert.Empty(TextLayout.Wrap(null, 100, 12));
        Assert.Empty(TextLayout.Wrap("   ", 100, 12));
    }

    [Fact]
    public void 一語が幅を超える場合は文字単位で割る()
    {
        var lines = TextLayout.Wrap("Supercalifragilisticexpialidocious", 40, 12, maxLines: 6);
        Assert.True(lines.Count > 1);
    }

    [Theory]
    [InlineData(1234.0, "JPY", "¥1,234")]
    [InlineData(1234.5, "JPY", "¥1,235")]
    [InlineData(0.0, "JPY", "¥0")]
    [InlineData(1234.56, "USD", "$1,234.56")]
    [InlineData(0.07, "USD", "$0.07")]
    [InlineData(1234.56, "EUR", "€1,234.56")]
    [InlineData(1234.56, "GBP", "GBP 1,234.56")]
    public void 金額表記は通貨で記号と桁が変わる(double value, string currency, string expected) =>
        Assert.Equal(expected, TextLayout.FormatMoney((decimal)value, currency));

    [Fact]
    public void 円は小数を持たず他の通貨は小数2桁になる()
    {
        // Google Cloud の定価は USD 建てで単価が小さいため、USD 側は小数を落とさない。
        Assert.Equal("¥160", TextLayout.FormatMoney(159.5m, "JPY"));
        Assert.Equal("$1.00", TextLayout.FormatMoney(1m, "USD"));
    }
}
