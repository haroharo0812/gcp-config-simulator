using GcpConfigSim.Core;
using GcpConfigSim.Core.Models;

namespace GcpConfigSim.App.Forms;

/// <summary>
/// 機能 (4) で取り込んだ公式アイコンの一覧。
/// serviceId を渡した場合は、選んだアイコンをそのサービスへ割り当てられる。
/// </summary>
public sealed class IconBrowserForm : Form
{
    /// <summary>一度に描画するアイコンの上限。全件を同時にラスタライズすると重いので絞る。</summary>
    private const int RenderLimit = 400;

    private readonly SimulatorServices _services;
    private readonly IconPackage _package;
    private readonly int? _serviceId;

    private ComboBox _cboFolder = null!;
    private TextBox _txtKeyword = null!;
    private Label _lblCount = null!;
    private ListView _list = null!;
    private ImageList _images = null!;
    private Button _btnAssign = null!;

    private IReadOnlyList<IconItem> _all = Array.Empty<IconItem>();

    public IconBrowserForm(SimulatorServices services, IconPackage package, int? serviceId = null)
    {
        _services = services;
        _package = package;
        _serviceId = serviceId;
        BuildUi();
    }

    private void BuildUi()
    {
        Text = _serviceId is null
            ? $"公式アイコン一覧 — {_package.VersionTag}"
            : $"アイコンの選択 — {_package.VersionTag}";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(840, 560);
        Size = new Size(1000, 680);
        Font = new Font("Yu Gothic UI", 9F);
        ShowInTaskbar = false;

        var header = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = UiHelpers.PanelColor };

        var lblFolder = new Label { Text = "分類:", Location = new Point(12, 13), Size = new Size(42, 20) };
        _cboFolder = new ComboBox
        {
            Location = new Point(56, 10),
            Size = new Size(220, 24),
            DropDownStyle = ComboBoxStyle.DropDownList,
        };
        _cboFolder.SelectedIndexChanged += (_, _) => ApplyFilter();

        var lblKeyword = new Label { Text = "検索:", Location = new Point(292, 13), Size = new Size(42, 20) };
        _txtKeyword = new TextBox { Location = new Point(336, 10), Size = new Size(220, 24) };
        _txtKeyword.TextChanged += (_, _) => ApplyFilter();

        _lblCount = new Label
        {
            Location = new Point(570, 13),
            Size = new Size(400, 20),
            ForeColor = Color.FromArgb(90, 107, 123),
        };

        header.Controls.AddRange(new Control[] { lblFolder, _cboFolder, lblKeyword, _txtKeyword, _lblCount });

        _images = new ImageList { ImageSize = new Size(48, 48), ColorDepth = ColorDepth.Depth32Bit };
        _list = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.LargeIcon,
            LargeImageList = _images,
            MultiSelect = false,
            HideSelection = false,
            BorderStyle = BorderStyle.None,
        };
        _list.ItemSelectionChanged += (_, _) => UpdateButtons();
        _list.ItemActivate += (_, _) => Assign();

        var footer = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = UiHelpers.PanelColor };

        _btnAssign = new Button
        {
            Text = "このアイコンを割り当てる",
            Size = new Size(190, 32),
            Location = new Point(0, 10),
            Enabled = false,
            Visible = _serviceId is not null,
        };
        _btnAssign.Click += (_, _) => Assign();

        var btnClose = new Button
        {
            Text = "閉じる",
            Size = new Size(110, 32),
            Location = new Point(0, 10),
            DialogResult = DialogResult.Cancel,
        };

        var btnFolder = new Button { Text = "展開先を開く", Size = new Size(120, 32), Location = new Point(14, 10) };
        btnFolder.Click += (_, _) => UiHelpers.OpenFolder(_package.ExtractPath ?? _services.WorkRoot, this);

        footer.Resize += (_, _) =>
        {
            btnClose.Left = footer.Width - 126;
            _btnAssign.Left = btnClose.Left - 202;
        };

        footer.Controls.AddRange(new Control[] { btnFolder, _btnAssign, btnClose });
        CancelButton = btnClose;

        Controls.Add(_list);
        Controls.Add(header);
        Controls.Add(footer);

        Shown += (_, _) => LoadIcons();
    }

    private void LoadIcons()
    {
        Cursor = Cursors.WaitCursor;
        try
        {
            _all = _services.Icons.GetIconHeaders(_package.PackageId);

            var folders = _all.Select(i => i.IconFolder ?? string.Empty)
                              .Distinct(StringComparer.OrdinalIgnoreCase)
                              .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                              .ToList();

            _cboFolder.Items.Clear();
            _cboFolder.Items.Add("(すべての分類)");
            foreach (var f in folders) _cboFolder.Items.Add(f);

            // サービスの既定分類に対応するフォルダーがあれば、そこを初期表示にする。
            _cboFolder.SelectedIndex = 0;
            ApplyFilter();
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private void ApplyFilter()
    {
        var keyword = _txtKeyword.Text.Trim();
        var folder = _cboFolder.SelectedIndex > 0 ? _cboFolder.SelectedItem as string : null;

        IEnumerable<IconItem> q = _all;
        if (folder is not null)
            q = q.Where(i => string.Equals(i.IconFolder, folder, StringComparison.OrdinalIgnoreCase));
        if (keyword.Length > 0)
            q = q.Where(i =>
                i.IconTitle.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                i.IconKey.Contains(keyword, StringComparison.OrdinalIgnoreCase));

        var matched = q.OrderBy(i => i.IconTitle, StringComparer.OrdinalIgnoreCase).ToList();
        var shown = matched.Count > RenderLimit ? matched.Take(RenderLimit).ToList() : matched;

        RenderList(shown);

        _lblCount.Text = $"該当 {matched.Count:N0} 件 / 全 {_all.Count:N0} 件" +
                         (matched.Count > RenderLimit ? $" — 先頭 {RenderLimit:N0} 件のみ表示" : string.Empty);
    }

    private void RenderList(IReadOnlyList<IconItem> items)
    {
        Cursor = Cursors.WaitCursor;
        _list.BeginUpdate();
        try
        {
            _list.Items.Clear();
            foreach (Image img in _images.Images) img.Dispose();
            _images.Images.Clear();

            var svgMap = _services.Icons.GetSvgMap(items.Select(i => i.IconId));

            for (var i = 0; i < items.Count; i++)
            {
                var icon = items[i];
                svgMap.TryGetValue(icon.IconId, out var svg);
                var bmp = UiHelpers.TryRenderSvg(svg, 48) ?? UiHelpers.CreatePlaceholderIcon(icon.IconTitle, 48);
                _images.Images.Add(bmp);

                _list.Items.Add(new ListViewItem(icon.IconTitle, i)
                {
                    Tag = icon,
                    ToolTipText = $"{icon.IconFolder} / {icon.FileName}",
                });
            }
        }
        finally
        {
            _list.EndUpdate();
            Cursor = Cursors.Default;
            UpdateButtons();
        }
    }

    private void UpdateButtons() =>
        _btnAssign.Enabled = _serviceId is not null && _list.SelectedItems.Count > 0;

    private void Assign()
    {
        if (_serviceId is null || _list.SelectedItems.Count == 0) return;
        if (_list.SelectedItems[0].Tag is not IconItem icon) return;

        try
        {
            _services.Services.UpdateServiceIcon(_serviceId.Value, icon.IconId, icon.IconKey);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "アイコンの割り当てに失敗しました",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (Image img in _images.Images) img.Dispose();
            _images.Dispose();
        }
        base.Dispose(disposing);
    }
}
