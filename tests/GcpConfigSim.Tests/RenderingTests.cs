using System.Drawing;
using System.Drawing.Imaging;
using System.Xml.Linq;
using GcpConfigSim.Core.Diagram;
using GcpConfigSim.Core.Models;
using GcpConfigSim.Core.Rendering;

namespace GcpConfigSim.Tests;

/// <summary>機能 (5)(6)：構成図の描画と SVG / PNG 書き出し。</summary>
public class RenderingTests
{
    /// <summary>公式アイコンと同じ作りの SVG。defs / グラデーション / id 参照を含む。</summary>
    private const string SampleIcon = """
        <svg xmlns="http://www.w3.org/2000/svg" width="18" height="18" viewBox="0 0 18 18">
          <defs>
            <linearGradient id="grad" x1="0" y1="0" x2="0" y2="1">
              <stop offset="0" stop-color="#5ea0ef"/><stop offset="1" stop-color="#0078d4"/>
            </linearGradient>
          </defs>
          <circle id="dot" cx="9" cy="9" r="8" fill="url(#grad)"/>
          <use xlink:href="#dot" x="0" y="0" xmlns:xlink="http://www.w3.org/1999/xlink"/>
        </svg>
        """;

    private static Architecture BuildArch(int nodeCount = 6, bool withIcons = true)
    {
        var inputs = Enumerable.Range(1, nodeCount).Select(i => new DiagramInput
        {
            ServiceId = i,
            Label = $"サービス {i} の名前が長いときの折り返し確認",
            LayerNo = i % 5,
            CategoryName = "分類",
            IconId = withIcons ? i : null,
            UnitPrice = 1.5m,
            MonthlyUnits = 730m,
            UnitOfMeasure = "1 Hour",
            SkuName = "Standard",
        }).ToList();

        return DiagramBuilder.Build("描画テスト構成", inputs,
            new GcpRegion { RegionId = 1, ArmRegionName = "asia-northeast1", RegionLabel = "東京" });
    }

    private static IIconSource IconsFor(Architecture arch) =>
        new DictionaryIconSource(arch.Nodes.Where(n => n.IconId is not null)
                                           .ToDictionary(n => n.IconId!.Value, _ => SampleIcon));

    [Fact]
    public void 書き出したSVGはXMLとして解析できる()
    {
        var arch = BuildArch();
        var svg = SvgDiagramWriter.Compose(arch, IconsFor(arch));

        var doc = XDocument.Parse(svg);
        Assert.Equal("svg", doc.Root!.Name.LocalName);
        Assert.Equal(arch.CanvasWidth.ToString(), doc.Root.Attribute("width")!.Value);
        Assert.Equal(arch.CanvasHeight.ToString(), doc.Root.Attribute("height")!.Value);
    }

    [Fact]
    public void アイコンは入れ子のSVGとして埋め込まれる()
    {
        var arch = BuildArch();
        var svg = SvgDiagramWriter.Compose(arch, IconsFor(arch));

        XNamespace ns = "http://www.w3.org/2000/svg";
        var nested = XDocument.Parse(svg).Root!.Descendants(ns + "svg").ToList();
        Assert.Equal(arch.Nodes.Count, nested.Count);
    }

    [Fact]
    public void 埋め込んだアイコンのidは衝突しない()
    {
        var arch = BuildArch();
        var svg = SvgDiagramWriter.Compose(arch, IconsFor(arch));

        var ids = System.Text.RegularExpressions.Regex.Matches(svg, @"\bid=""([^""]+)""")
            .Select(m => m.Groups[1].Value)
            .ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void アイコンが無いノードは代替の丸で描かれる()
    {
        var arch = BuildArch(withIcons: false);
        var svg = SvgDiagramWriter.Compose(arch, DictionaryIconSource.Empty);

        XNamespace ns = "http://www.w3.org/2000/svg";
        var root = XDocument.Parse(svg).Root!;
        Assert.Equal(arch.Nodes.Count, root.Descendants(ns + "circle").Count());
    }

    [Fact]
    public void 構成名や説明のエスケープが必要な文字は壊れない()
    {
        var arch = BuildArch(2);
        arch.ArchitectureName = "A&B <本番> \"第1期\"";
        var svg = SvgDiagramWriter.Compose(arch, IconsFor(arch));

        var doc = XDocument.Parse(svg);   // 解析できれば妥当にエスケープされている
        Assert.Contains("A&B <本番>", doc.Descendants().Select(e => e.Value).ToList()[0..]
            .Concat(doc.Descendants().Select(e => e.Value)).Aggregate(string.Empty, (a, b) => a + b));
    }

    [Fact]
    public void 接続線は上のノードの下端から下のノードの上端へ引かれる()
    {
        var from = new ArchitectureNode { PosX = 0, PosY = 0, Width = 100, Height = 50 };
        var to = new ArchitectureNode { PosX = 200, PosY = 200, Width = 100, Height = 50 };

        var path = SvgDiagramWriter.BuildEdgePath(from, to);

        Assert.StartsWith("M 50 50", path);      // 上のノードの下端中央
        Assert.EndsWith("250 198", path);        // 下のノードの上端中央 (矢印分 2px 手前)
    }

    [Fact]
    public void 真下にあるノードへは直線で引かれる()
    {
        var from = new ArchitectureNode { PosX = 0, PosY = 0, Width = 100, Height = 50 };
        var to = new ArchitectureNode { PosX = 0, PosY = 200, Width = 100, Height = 50 };

        var path = SvgDiagramWriter.BuildEdgePath(from, to);

        Assert.Equal("M 50 50 L 50 198", path);
    }

    [Fact]
    public void PNGとして描画できる()
    {
        var arch = BuildArch();
        using var bmp = DiagramRenderer.RenderToBitmap(arch, IconsFor(arch));

        Assert.Equal(arch.CanvasWidth, bmp.Width);
        Assert.Equal(arch.CanvasHeight, bmp.Height);
    }

    [Fact]
    public void 倍率を上げると解像度も上がる()
    {
        var arch = BuildArch(3);
        using var bmp = DiagramRenderer.RenderToBitmap(arch, IconsFor(arch), scale: 2.0);

        Assert.Equal(arch.CanvasWidth * 2, bmp.Width);
        Assert.Equal(arch.CanvasHeight * 2, bmp.Height);
    }

    [Fact]
    public void 極端な倍率でも画素数の上限を超えない()
    {
        var arch = BuildArch(3);
        using var bmp = DiagramRenderer.RenderToBitmap(arch, IconsFor(arch), scale: 500.0);

        Assert.True((long)bmp.Width * bmp.Height <= DiagramRenderer.MaxPixels);
    }

    [Fact]
    public void PNGとSVGをファイルに保存できる()
    {
        var arch = BuildArch();
        var icons = IconsFor(arch);
        var dir = Path.Combine(Path.GetTempPath(), "acs-test-" + Guid.NewGuid().ToString("N"));

        try
        {
            var png = Path.Combine(dir, "sub", "diagram.png");
            var svg = Path.Combine(dir, "sub", "diagram.svg");

            var pngSize = DiagramRenderer.SavePng(arch, icons, png, scale: 1.5);
            var svgSize = DiagramRenderer.SaveSvg(arch, icons, svg);

            Assert.True(File.Exists(png));
            Assert.True(File.Exists(svg));
            Assert.Equal(new FileInfo(png).Length, pngSize);
            Assert.Equal(new FileInfo(svg).Length, svgSize);
            Assert.True(pngSize > 1000);

            // BOM なしで書くこと (Word や図ツールが BOM 付き SVG を嫌う)
            var head = File.ReadAllBytes(svg).Take(3).ToArray();
            Assert.NotEqual(new byte[] { 0xEF, 0xBB, 0xBF }, head);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void PNGは倍率に応じた解像度を持つ()
    {
        var arch = BuildArch();
        var dir = Path.Combine(Path.GetTempPath(), "acs-dpi-" + Guid.NewGuid().ToString("N"));

        try
        {
            var path = Path.Combine(dir, "diagram.png");
            DiagramRenderer.SavePng(arch, IconsFor(arch), path, scale: 2.0);

            using var image = Image.FromFile(path);

            // 2 倍で描いたので 192 dpi。Word / Excel はこれを見て物理サイズを決める。
            Assert.Equal(DiagramRenderer.BaseDpi * 2, image.HorizontalResolution, 1);
            Assert.Equal(DiagramRenderer.BaseDpi * 2, image.VerticalResolution, 1);

            // 解像度を考慮した物理サイズが、構成図の寸法と一致すること。
            var widthPt = image.Width / image.HorizontalResolution * 72f;
            var expectedPt = arch.CanvasWidth / DiagramRenderer.BaseDpi * 72f;
            Assert.Equal(expectedPt, widthPt, 1);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void 等倍のPNGは96dpiになる()
    {
        var arch = BuildArch(3);
        var dir = Path.Combine(Path.GetTempPath(), "acs-dpi-" + Guid.NewGuid().ToString("N"));

        try
        {
            var path = Path.Combine(dir, "diagram.png");
            DiagramRenderer.SavePng(arch, IconsFor(arch), path, scale: 1.0);

            using var image = Image.FromFile(path);
            Assert.Equal(DiagramRenderer.BaseDpi, image.HorizontalResolution, 1);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void EMFとして保存できる()
    {
        var arch = BuildArch();
        var icons = IconsFor(arch);
        var dir = Path.Combine(Path.GetTempPath(), "acs-emf-" + Guid.NewGuid().ToString("N"));

        try
        {
            var path = Path.Combine(dir, "diagram.emf");
            var size = DiagramRenderer.SaveEmf(arch, icons, path);

            Assert.True(File.Exists(path));
            Assert.Equal(new FileInfo(path).Length, size);
            Assert.True(size > 5_000, $"EMF が小さすぎます: {size} バイト");

            var bytes = File.ReadAllBytes(path);

            // EMF ヘッダー: 先頭が EMR_HEADER(1)、オフセット 40 に署名 " EMF"。
            Assert.Equal(1u, BitConverter.ToUInt32(bytes, 0));
            Assert.Equal(" EMF", System.Text.Encoding.ASCII.GetString(bytes, 40, 4));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void EMFは構成図と同じ寸法になる()
    {
        var arch = BuildArch();
        var dir = Path.Combine(Path.GetTempPath(), "acs-emf-" + Guid.NewGuid().ToString("N"));

        try
        {
            var path = Path.Combine(dir, "diagram.emf");
            DiagramRenderer.SaveEmf(arch, IconsFor(arch), path);

            using var image = Image.FromFile(path);

            // 端数の丸めがあるので 2px の差は許容する。
            Assert.InRange(image.Width, arch.CanvasWidth - 2, arch.CanvasWidth + 2);
            Assert.InRange(image.Height, arch.CanvasHeight - 2, arch.CanvasHeight + 2);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void EMFはビットマップではなくベクターとして記録される()
    {
        var arch = BuildArch();
        var dir = Path.Combine(Path.GetTempPath(), "acs-emf-" + Guid.NewGuid().ToString("N"));

        try
        {
            var path = Path.Combine(dir, "diagram.emf");
            var emfSize = DiagramRenderer.SaveEmf(arch, IconsFor(arch), path);

            using var image = Image.FromFile(path);
            var header = ((Metafile)image).GetMetafileHeader();

            Assert.True(header.IsEmfPlus() || header.IsEmfPlusDual(),
                "EMF+ として記録されていません。");

            // 全面をビットマップ化していれば、画素数に比例した大きさになるはず。
            var asBitmapBytes = (long)arch.CanvasWidth * arch.CanvasHeight * 4;
            Assert.True(emfSize < asBitmapBytes / 4,
                $"EMF がビットマップ並みの大きさです: {emfSize} バイト");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void メモリ上のEMFを作れる()
    {
        var arch = BuildArch();
        using var metafile = DiagramRenderer.CreateMetafile(arch, IconsFor(arch));

        Assert.InRange(metafile.Width, arch.CanvasWidth - 2, arch.CanvasWidth + 2);
        Assert.InRange(metafile.Height, arch.CanvasHeight - 2, arch.CanvasHeight + 2);
    }

    [Fact]
    public void 副題にリージョンとサービス数と月額が入る()
    {
        var arch = BuildArch(4);
        var subtitle = SvgDiagramWriter.BuildSubtitle(arch);

        Assert.Contains("東京", subtitle);
        Assert.Contains("4", subtitle);
        Assert.Contains("¥", subtitle);
    }

    [Fact]
    public void ノードの補足行にSKUと数量が出る()
    {
        var node = new ArchitectureNode
        {
            SkuName = "P1v3",
            Quantity = 3m,
            MonthlyUnits = 730m,
            UnitOfMeasure = "1 Hour",
        };

        var sub = SvgDiagramWriter.BuildNodeSubLabel(node);

        Assert.NotNull(sub);
        Assert.Contains("P1v3", sub);
        Assert.Contains("×3", sub);
        Assert.Contains("730 1 Hour", sub);
    }

    [Fact]
    public void 情報が無いノードの補足行はnullになる()
    {
        var node = new ArchitectureNode { SkuName = null, Quantity = 1m, UnitOfMeasure = null };
        Assert.Null(SvgDiagramWriter.BuildNodeSubLabel(node));
    }
}
