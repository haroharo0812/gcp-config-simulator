using System.Drawing;
using System.Drawing.Imaging;
using GcpConfigSim.Core.Models;
using Svg;

namespace GcpConfigSim.Core.Rendering;

/// <summary>
/// 構成図をビットマップに描く。SVG を 1 本作ってからラスタライズするため、
/// 画面プレビュー・PNG 保存・SVG 保存の 3 つで見た目が一致する。
/// </summary>
public static class DiagramRenderer
{
    /// <summary>画面表示や PNG 保存に使う倍率の上限。大きすぎる画像でメモリを食い潰さないための歯止め。</summary>
    public const int MaxPixels = 40_000_000;

    public static Bitmap RenderToBitmap(Architecture arch, IIconSource icons, double scale = 1.0)
    {
        var svg = SvgDiagramWriter.Compose(arch, icons);
        return RasterizeSvg(svg, arch.CanvasWidth, arch.CanvasHeight, scale);
    }

    public static Bitmap RasterizeSvg(string svgText, int baseWidth, int baseHeight, double scale = 1.0)
    {
        if (scale <= 0) scale = 1.0;

        var w = (int)Math.Round(baseWidth * scale);
        var h = (int)Math.Round(baseHeight * scale);
        if (w < 1) w = 1;
        if (h < 1) h = 1;

        // 上限を超える倍率は自動的に下げる。
        if ((long)w * h > MaxPixels)
        {
            var factor = Math.Sqrt(MaxPixels / ((double)w * h));
            w = Math.Max(1, (int)(w * factor));
            h = Math.Max(1, (int)(h * factor));
        }

        var doc = SvgDocument.FromSvg<SvgDocument>(svgText);
        doc.Width = new SvgUnit(SvgUnitType.Pixel, w);
        doc.Height = new SvgUnit(SvgUnitType.Pixel, h);
        return doc.Draw(w, h);
    }

    /// <summary>画面の標準解像度。PNG の物理サイズを決めるときの基準にする。</summary>
    public const float BaseDpi = 96f;

    /// <summary>
    /// PNG として保存する。戻り値は書き出したバイト数。
    ///
    /// 倍率に合わせて解像度 (DPI) も上げておく。これをしないと、Word や Excel に貼ったときに
    /// 96 dpi とみなされ、2 倍で描いた図が 2 倍の大きさで入ってしまう。
    /// 解像度を入れておけば、EMF / SVG と同じ物理サイズで貼り付く。
    /// </summary>
    public static long SavePng(Architecture arch, IIconSource icons, string path, double scale = 2.0)
    {
        EnsureDirectory(path);
        using var bmp = RenderToBitmap(arch, icons, scale);

        // 上限で倍率が下げられることがあるので、実際の画素数から解像度を求め直す。
        var effectiveScale = arch.CanvasWidth > 0 ? (float)bmp.Width / arch.CanvasWidth : (float)scale;
        bmp.SetResolution(BaseDpi * effectiveScale, BaseDpi * effectiveScale);

        bmp.Save(path, ImageFormat.Png);
        return new FileInfo(path).Length;
    }

    /// <summary>SVG として保存する。戻り値は書き出したバイト数。</summary>
    public static long SaveSvg(Architecture arch, IIconSource icons, string path)
    {
        EnsureDirectory(path);
        var svg = SvgDiagramWriter.Compose(arch, icons);
        File.WriteAllText(path, svg, new System.Text.UTF8Encoding(false));
        return new FileInfo(path).Length;
    }

    /// <summary>
    /// EMF (拡張メタファイル) として保存する。戻り値は書き出したバイト数。
    ///
    /// Word や Excel に貼ったときに図形として扱われ、拡大・印刷しても劣化しない。
    /// PNG のようにビットマップ化せず、SVG の描画命令をそのままメタファイルへ記録する。
    /// </summary>
    public static long SaveEmf(Architecture arch, IIconSource icons, string path)
    {
        EnsureDirectory(path);
        var svg = SvgDiagramWriter.Compose(arch, icons);

        // Metafile はファイルを開いたまま保持するので、破棄して書き込みを確定させてから大きさを測る。
        using (var metafile = DrawToMetafile(svg, arch.CanvasWidth, arch.CanvasHeight, path))
        {
        }

        return new FileInfo(path).Length;
    }

    /// <summary>
    /// EMF をメモリ上に作る。クリップボードへ載せるときに使う。
    /// 呼び出し側が <see cref="Metafile"/> の後始末を行う。
    /// </summary>
    public static Metafile CreateMetafile(Architecture arch, IIconSource icons)
    {
        var svg = SvgDiagramWriter.Compose(arch, icons);
        return DrawToMetafile(svg, arch.CanvasWidth, arch.CanvasHeight, path: null);
    }

    /// <summary>
    /// SVG をメタファイルへ描く。path を渡せばファイルへ、null ならメモリ上に作る。
    /// </summary>
    private static Metafile DrawToMetafile(string svgText, int width, int height, string? path)
    {
        var doc = SvgDocument.FromSvg<SvgDocument>(svgText);
        doc.Width = new SvgUnit(SvgUnitType.Pixel, width);
        doc.Height = new SvgUnit(SvgUnitType.Pixel, height);

        // メタファイルの座標系を決めるために、画面と同じ解像度の参照 DC が要る。
        using var reference = new Bitmap(1, 1);
        using var referenceGraphics = Graphics.FromImage(reference);

        var hdc = referenceGraphics.GetHdc();
        try
        {
            var frame = new Rectangle(0, 0, width, height);
            var metafile = path is null
                ? new Metafile(hdc, frame, MetafileFrameUnit.Pixel, EmfType.EmfPlusDual, DiagramDescription)
                : new Metafile(path, hdc, frame, MetafileFrameUnit.Pixel, EmfType.EmfPlusDual, DiagramDescription);

            using (var g = Graphics.FromImage(metafile))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;

                // 背景を塗っておかないと、貼り付け先の色が透けて文字が読みにくくなる。
                using var background = new SolidBrush(Color.White);
                g.FillRectangle(background, 0, 0, width, height);

                doc.Draw(g);
            }

            return metafile;
        }
        finally
        {
            referenceGraphics.ReleaseHdc(hdc);
        }
    }

    private const string DiagramDescription = "Google Cloud Configuration Diagram";

    private static void EnsureDirectory(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
    }
}
