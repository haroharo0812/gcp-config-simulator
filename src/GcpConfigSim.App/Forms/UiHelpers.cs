using System.Drawing.Drawing2D;
using GcpConfigSim.Core.Rendering;

namespace GcpConfigSim.App.Forms;

/// <summary>画面共通の小物。</summary>
internal static class UiHelpers
{
    public static readonly Font HeaderFont = new("Yu Gothic UI", 13F, FontStyle.Bold);
    public static readonly Font StrongFont = new("Yu Gothic UI", 9.5F, FontStyle.Bold);
    public static readonly Color AccentColor = Color.FromArgb(0, 120, 212);
    public static readonly Color PanelColor = Color.FromArgb(246, 249, 252);

    /// <summary>表の見た目を統一する。</summary>
    public static void ApplyGridStyle(DataGridView grid, bool readOnly = true)
    {
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.AutoGenerateColumns = false;
        grid.BackgroundColor = Color.White;
        grid.BorderStyle = BorderStyle.None;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersHeight = 30;
        grid.EnableHeadersVisualStyles = false;
        grid.MultiSelect = false;
        grid.ReadOnly = readOnly;
        grid.RowHeadersVisible = false;
        grid.RowTemplate.Height = 26;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;

        grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(238, 243, 249);
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(27, 42, 56);
        grid.ColumnHeadersDefaultCellStyle.Font = StrongFont;
        grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
        grid.DefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
        grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(214, 232, 248);
        grid.DefaultCellStyle.SelectionForeColor = Color.Black;
        grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(250, 252, 254);
    }

    public static DataGridViewTextBoxColumn TextColumn(
        string name, string header, string dataProperty, int width,
        DataGridViewAutoSizeColumnMode mode = DataGridViewAutoSizeColumnMode.None,
        string? format = null, DataGridViewContentAlignment align = DataGridViewContentAlignment.MiddleLeft)
    {
        var col = new DataGridViewTextBoxColumn
        {
            Name = name,
            HeaderText = header,
            DataPropertyName = dataProperty,
            Width = width,
            AutoSizeMode = mode,
            SortMode = DataGridViewColumnSortMode.Automatic,
        };
        col.DefaultCellStyle.Alignment = align;
        if (format is not null) col.DefaultCellStyle.Format = format;
        return col;
    }

    public static DataGridViewCheckBoxColumn CheckColumn(string name, string header, string dataProperty, int width)
        => new()
        {
            Name = name,
            HeaderText = header,
            DataPropertyName = dataProperty,
            Width = width,
            AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
            Resizable = DataGridViewTriState.False,
        };

    /// <summary>
    /// SplitContainer の最小パネルサイズと分割位置をまとめて設定する。
    ///
    /// Panel1MinSize / Panel2MinSize への代入は内部で SplitterDistance を検証し直すため、
    /// コントロールがまだ既定サイズ (150x100) のうちに設定すると例外になる。
    /// SplitterDistance も同様に、表示が確定するまでは有効範囲が決まらない。
    /// そこで、実サイズが得られるまで適用を遅らせ、収まるようになった時点で一度だけ設定する。
    /// </summary>
    public static void SetSplitterRatio(SplitContainer split, double ratio, int panel1Min = 0, int panel2Min = 0)
    {
        void Apply(object? sender, EventArgs e)
        {
            if (!TryApply(split, ratio, panel1Min, panel2Min)) return;
            split.SizeChanged -= Apply;
        }

        if (TryApply(split, ratio, panel1Min, panel2Min)) return;
        split.SizeChanged += Apply;
    }

    private static bool TryApply(SplitContainer split, double ratio, int panel1Min, int panel2Min)
    {
        var total = split.Orientation == Orientation.Horizontal ? split.Height : split.Width;
        var min = panel1Min > 0 ? panel1Min : split.Panel1MinSize;
        var max = total - (panel2Min > 0 ? panel2Min : split.Panel2MinSize) - split.SplitterWidth;
        if (max <= min) return false;

        var target = Math.Clamp((int)Math.Round(total * ratio), min, max);

        // 先に分割位置を新しい最小値の範囲へ移してから、最小値そのものを広げる。
        split.SplitterDistance = target;
        if (panel1Min > 0) split.Panel1MinSize = panel1Min;
        if (panel2Min > 0) split.Panel2MinSize = panel2Min;
        split.SplitterDistance = target;
        return true;
    }

    /// <summary>SVG をそのサイズのビットマップに起こす。失敗しても画面を落とさない。</summary>
    public static Bitmap? TryRenderSvg(string? svg, int size)
    {
        if (string.IsNullOrWhiteSpace(svg)) return null;
        try
        {
            return DiagramRenderer.RasterizeSvg(svg!, size, size);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>アイコンが無いときの代替図形。</summary>
    public static Bitmap CreatePlaceholderIcon(string label, int size)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        using var fill = new SolidBrush(Color.FromArgb(230, 238, 247));
        using var pen = new Pen(Color.FromArgb(183, 198, 214));
        g.FillEllipse(fill, 1, 1, size - 3, size - 3);
        g.DrawEllipse(pen, 1, 1, size - 3, size - 3);

        var text = string.IsNullOrEmpty(label) ? "?" : label[..1];
        using var font = new Font("Yu Gothic UI", size * 0.42F, FontStyle.Bold);
        using var brush = new SolidBrush(Color.FromArgb(60, 90, 120));
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, font, brush, new RectangleF(0, 0, size, size), sf);
        return bmp;
    }

    public static void OpenUrl(string? url, IWin32Window? owner = null)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            MessageBox.Show(owner, $"開けない URL です: {url}", "リンク", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.ToString())
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, $"ブラウザーを起動できませんでした: {ex.Message}",
                "リンク", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    public static void OpenFolder(string path, IWin32Window? owner = null)
    {
        try
        {
            var target = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(target) || !Directory.Exists(target)) return;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, $"フォルダーを開けませんでした: {ex.Message}",
                "フォルダー", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    public static string FormatMoney(decimal? value, string currency) =>
        value is null ? "-" : TextLayout.FormatMoney(value.Value, currency);
}
