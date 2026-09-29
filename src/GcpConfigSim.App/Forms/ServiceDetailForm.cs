using System.ComponentModel;
using GcpConfigSim.Core;
using GcpConfigSim.Core.Diagram;
using GcpConfigSim.Core.Models;

namespace GcpConfigSim.App.Forms;

/// <summary>
/// 機能 (2)：サービス一覧の行をダブルクリックしたときに出す詳細画面。
/// 機能概要・説明・既定値はその場で編集して保存できる。
/// </summary>
public sealed class ServiceDetailForm : Form
{
    private readonly SimulatorServices _services;
    private readonly int _serviceId;
    private readonly GcpRegion _region;
    private readonly string _currency;

    private GcpServiceItem _service = null!;
    private IReadOnlyList<ServicePrice> _allPrices = Array.Empty<ServicePrice>();
    private readonly BindingList<ServicePrice> _prices = new();

    private PictureBox _pic = null!;
    private Label _lblName = null!;
    private Label _lblMeta = null!;
    private TextBox _txtSummary = null!;
    private TextBox _txtDescription = null!;
    private TextBox _txtDocUrl = null!;
    private LinkLabel _lnkDoc = null!;
    private ComboBox _cboCategory = null!;
    private TextBox _txtSku = null!;
    private TextBox _txtUnit = null!;
    private NumericUpDown _numUnits = null!;
    private CheckBox _chkActive = null!;
    private Label _lblEstimate = null!;
    private DataGridView _grid = null!;
    private TextBox _txtFilter = null!;
    private ComboBox _cboPriceType = null!;
    private Label _lblPriceCount = null!;

    private IReadOnlyList<ServiceCategory> _categories = Array.Empty<ServiceCategory>();

    public ServiceDetailForm(SimulatorServices services, int serviceId, GcpRegion region, string currency)
    {
        _services = services;
        _serviceId = serviceId;
        _region = region;
        _currency = currency;
        BuildUi();
    }

    private void BuildUi()
    {
        Text = "サービス詳細";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(960, 680);
        Size = new Size(1080, 800);
        Font = new Font("Yu Gothic UI", 9F);
        ShowInTaskbar = false;

        var header = BuildHeader();
        var body = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 6,
        };
        body.Panel1.Controls.Add(BuildEditor());
        body.Panel2.Controls.Add(BuildPriceGrid());
        body.Panel2.Controls.Add(BuildPriceHeader());

        var footer = BuildFooter();

        Controls.Add(body);
        Controls.Add(header);
        Controls.Add(footer);

        Shown += (_, _) =>
        {
            UiHelpers.SetSplitterRatio(body, 0.52, 240, 200);
            LoadData();
        };
    }

    private Control BuildHeader()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = UiHelpers.PanelColor };

        _pic = new PictureBox
        {
            Location = new Point(14, 12),
            Size = new Size(52, 52),
            SizeMode = PictureBoxSizeMode.Zoom,
        };

        _lblName = new Label
        {
            Location = new Point(78, 14),
            Size = new Size(780, 28),
            Font = UiHelpers.HeaderFont,
            ForeColor = Color.FromArgb(27, 42, 56),
            AutoEllipsis = true,
        };

        _lblMeta = new Label
        {
            Location = new Point(80, 44),
            Size = new Size(860, 22),
            ForeColor = Color.FromArgb(90, 107, 123),
            AutoEllipsis = true,
        };

        panel.Controls.AddRange(new Control[] { _pic, _lblName, _lblMeta });
        return panel;
    }

    private Control BuildEditor()
    {
        var root = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 10, 14, 6), AutoScroll = true };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 7,
            AutoSize = false,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));

        _txtSummary = new TextBox { Dock = DockStyle.Fill, MaxLength = 400 };
        _txtDescription = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
        };
        _txtDocUrl = new TextBox { Dock = DockStyle.Fill, MaxLength = 400 };
        _lnkDoc = new LinkLabel
        {
            Text = "公式ドキュメントを開く",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _lnkDoc.LinkClicked += (_, _) => UiHelpers.OpenUrl(_txtDocUrl.Text, this);

        _cboCategory = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        _txtSku = new TextBox { Dock = DockStyle.Fill, MaxLength = 200 };
        _txtUnit = new TextBox { Dock = DockStyle.Fill, MaxLength = 60 };
        _numUnits = new NumericUpDown
        {
            Dock = DockStyle.Fill,
            DecimalPlaces = 4,
            Minimum = 0,
            Maximum = 100_000_000,
            Increment = 1,
            ThousandsSeparator = true,
        };
        _numUnits.ValueChanged += (_, _) => UpdateEstimate();

        _chkActive = new CheckBox { Text = "一覧に表示する", Dock = DockStyle.Fill };

        _lblEstimate = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = UiHelpers.StrongFont,
            ForeColor = UiHelpers.AccentColor,
        };

        layout.Controls.Add(MakeLabel("機能概要"), 0, 0);
        layout.Controls.Add(_txtSummary, 1, 0);
        layout.SetColumnSpan(_txtSummary, 3);

        layout.Controls.Add(MakeLabel("詳細説明"), 0, 1);
        layout.Controls.Add(_txtDescription, 1, 1);
        layout.SetColumnSpan(_txtDescription, 3);

        layout.Controls.Add(MakeLabel("ドキュメント"), 0, 2);
        layout.Controls.Add(_txtDocUrl, 1, 2);
        layout.Controls.Add(_lnkDoc, 2, 2);
        layout.SetColumnSpan(_lnkDoc, 2);

        layout.Controls.Add(MakeLabel("分類"), 0, 3);
        layout.Controls.Add(_cboCategory, 1, 3);
        layout.Controls.Add(MakeLabel("既定 SKU"), 2, 3);
        layout.Controls.Add(_txtSku, 3, 3);

        layout.Controls.Add(MakeLabel("課金単位"), 0, 4);
        layout.Controls.Add(_txtUnit, 1, 4);
        layout.Controls.Add(MakeLabel("月間使用量"), 2, 4);
        layout.Controls.Add(_numUnits, 3, 4);

        layout.Controls.Add(MakeLabel("表示"), 0, 5);
        layout.Controls.Add(_chkActive, 1, 5);
        layout.Controls.Add(MakeLabel("月額概算"), 2, 5);
        layout.Controls.Add(_lblEstimate, 3, 5);

        root.Controls.Add(layout);
        return root;
    }

    private Control BuildPriceHeader()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 38, BackColor = UiHelpers.PanelColor };

        var label = new Label
        {
            Text = "利用料 (メーター別)",
            Location = new Point(12, 9),
            Size = new Size(150, 22),
            Font = UiHelpers.StrongFont,
        };

        _txtFilter = new TextBox { Location = new Point(168, 7), Size = new Size(200, 24) };
        _txtFilter.TextChanged += (_, _) => ApplyPriceFilter();

        _cboPriceType = new ComboBox
        {
            Location = new Point(376, 7),
            Size = new Size(170, 24),
            DropDownStyle = ComboBoxStyle.DropDownList,
        };
        _cboPriceType.SelectedIndexChanged += (_, _) => ApplyPriceFilter();

        _lblPriceCount = new Label
        {
            Location = new Point(560, 9),
            Size = new Size(380, 22),
            ForeColor = Color.FromArgb(90, 107, 123),
        };

        panel.Controls.AddRange(new Control[] { label, _txtFilter, _cboPriceType, _lblPriceCount });
        return panel;
    }

    private Control BuildPriceGrid()
    {
        _grid = new DataGridView { Dock = DockStyle.Fill };
        UiHelpers.ApplyGridStyle(_grid);

        _grid.Columns.Add(UiHelpers.TextColumn("colMeter", "メーター名", nameof(ServicePrice.MeterName), 230));
        _grid.Columns.Add(UiHelpers.TextColumn("colSku", "SKU", nameof(ServicePrice.SkuName), 170));
        _grid.Columns.Add(UiHelpers.TextColumn("colProduct", "製品名", nameof(ServicePrice.ProductName), 250,
            DataGridViewAutoSizeColumnMode.Fill));
        _grid.Columns.Add(UiHelpers.TextColumn("colType", "課金種別", nameof(ServicePrice.PriceType), 120));
        _grid.Columns.Add(UiHelpers.TextColumn("colTerm", "予約期間", nameof(ServicePrice.ReservationTerm), 80));
        _grid.Columns.Add(UiHelpers.TextColumn("colPrice", "単価", nameof(ServicePrice.RetailPrice), 110,
            align: DataGridViewContentAlignment.MiddleRight));
        _grid.Columns.Add(UiHelpers.TextColumn("colUnit", "単位", nameof(ServicePrice.UnitOfMeasure), 120));
        _grid.Columns.Add(UiHelpers.TextColumn("colFrom", "適用開始", nameof(ServicePrice.EffectiveStart), 100,
            format: "yyyy-MM-dd"));

        _grid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _prices.Count) return;
            if (_grid.Columns[e.ColumnIndex].Name != "colPrice") return;
            e.Value = MainForm.FormatUnitPrice(_prices[e.RowIndex].RetailPrice);
            e.FormattingApplied = true;
        };

        // 行をダブルクリックしたら、その SKU を既定値として取り込む。
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _prices.Count) return;
            var p = _prices[e.RowIndex];
            _txtSku.Text = p.SkuName;
            _txtUnit.Text = p.UnitOfMeasure ?? string.Empty;
            UpdateEstimate();
        };

        _grid.DataSource = _prices;
        return _grid;
    }

    private Control BuildFooter()
    {
        var panel = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = UiHelpers.PanelColor };

        var btnSave = new Button { Text = "保存", Size = new Size(110, 32), Location = new Point(0, 10) };
        btnSave.Click += (_, _) => Save();

        var btnIcon = new Button { Text = "アイコンを変更...", Size = new Size(140, 32), Location = new Point(0, 10) };
        btnIcon.Click += (_, _) => ChangeIcon();

        var btnClose = new Button
        {
            Text = "閉じる",
            Size = new Size(110, 32),
            Location = new Point(0, 10),
            DialogResult = DialogResult.Cancel,
        };

        panel.Resize += (_, _) =>
        {
            btnClose.Left = panel.Width - 126;
            btnSave.Left = btnClose.Left - 122;
            btnIcon.Left = 14;
        };

        panel.Controls.AddRange(new Control[] { btnIcon, btnSave, btnClose });
        CancelButton = btnClose;
        return panel;
    }

    private static Label MakeLabel(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        Font = UiHelpers.StrongFont,
    };

    // ---------------------------------------------------------------- データ

    private void LoadData()
    {
        _service = _services.Services.GetById(_serviceId)
                   ?? throw new InvalidOperationException($"サービス (service_id={_serviceId}) が見つかりません。");

        _categories = _services.Master.GetCategories(activeOnly: false);
        _cboCategory.Items.Clear();
        foreach (var c in _categories) _cboCategory.Items.Add(c);
        _cboCategory.SelectedItem = _categories.FirstOrDefault(c => c.CategoryId == _service.CategoryId);

        Text = $"サービス詳細 — {_service.DisplayName}";
        _lblName.Text = _service.DisplayName;
        _lblMeta.Text = string.Join("　/　", new[]
        {
            $"分類: {_service.CategoryName}",
            $"配置段: {DiagramBuilder.LayerTitle(_service.LayerNo)}",
            $"API 名: {_service.ServiceName}",
            $"提供カテゴリ: {_service.ServiceFamily ?? "-"}",
            $"コード: {_service.ServiceCode}",
            _service.IsSeed ? "登録: 初期データ" : "登録: 自動取り込み",
        });

        _txtSummary.Text = _service.Summary ?? string.Empty;
        _txtDescription.Text = _service.Description ?? string.Empty;
        _txtDocUrl.Text = _service.DocUrl ?? string.Empty;
        _txtSku.Text = _service.DefaultSku ?? string.Empty;
        _txtUnit.Text = _service.DefaultUnit ?? string.Empty;
        _numUnits.Value = Math.Clamp(_service.DefaultMonthlyUnits, _numUnits.Minimum, _numUnits.Maximum);
        _chkActive.Checked = _service.IsActive;

        LoadIcon();
        LoadPrices();
        UpdateEstimate();
    }

    private void LoadIcon()
    {
        _pic.Image?.Dispose();
        var svg = _service.IconId is int id ? _services.IconSource.GetSvg(id) : null;
        _pic.Image = UiHelpers.TryRenderSvg(svg, 104) ?? UiHelpers.CreatePlaceholderIcon(_service.DisplayName, 104);
    }

    private void LoadPrices()
    {
        _allPrices = _services.Services.GetPrices(_serviceId, _region.RegionId, _currency);

        var types = _allPrices.Select(p => p.PriceType).Distinct().OrderBy(t => t, StringComparer.Ordinal).ToList();
        _cboPriceType.Items.Clear();
        _cboPriceType.Items.Add("(すべての課金種別)");
        foreach (var t in types) _cboPriceType.Items.Add(t);
        _cboPriceType.SelectedIndex = 0;

        ApplyPriceFilter();
    }

    private void ApplyPriceFilter()
    {
        var keyword = _txtFilter.Text.Trim();
        var type = _cboPriceType.SelectedIndex > 0 ? _cboPriceType.SelectedItem as string : null;

        IEnumerable<ServicePrice> q = _allPrices;
        if (type is not null) q = q.Where(p => p.PriceType == type);
        if (keyword.Length > 0)
        {
            q = q.Where(p =>
                Contains(p.MeterName, keyword) || Contains(p.SkuName, keyword) ||
                Contains(p.ProductName, keyword) || Contains(p.ArmSkuName, keyword) ||
                Contains(p.UnitOfMeasure, keyword));
        }

        // 無償枠のメーター (単価 0) が大量にあるため、課金されるものを先に見せる。
        // 表示件数を抑えて描画を軽くする。
        const int limit = 2000;
        var list = q.OrderBy(p => p.PriceType, StringComparer.Ordinal)
                    .ThenBy(p => p.RetailPrice > 0 ? 0 : 1)
                    .ThenBy(p => p.RetailPrice)
                    .ThenBy(p => p.SkuName, StringComparer.Ordinal)
                    .ToList();
        var shown = list.Count > limit ? list.Take(limit).ToList() : list;

        _prices.RaiseListChangedEvents = false;
        _prices.Clear();
        foreach (var p in shown) _prices.Add(p);
        _prices.RaiseListChangedEvents = true;
        _prices.ResetBindings();

        _lblPriceCount.Text = $"{_region.RegionLabel} / {_currency} — " +
            $"該当 {list.Count:N0} 件 (全 {_allPrices.Count:N0} 件)" +
            (list.Count > limit ? $" — 先頭 {limit:N0} 件のみ表示" : string.Empty);
    }

    private static bool Contains(string? source, string keyword) =>
        source is not null && source.Contains(keyword, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 一覧の「月額概算」と同じ規則で代表メーターを選び、入力中の使用量で概算する。
    /// 課金単位の一致 → SKU の一致 → Spot/低優先度でない → 単価が 0 でない → 最安 の順。
    /// </summary>
    private void UpdateEstimate()
    {
        var sku = _txtSku.Text.Trim();
        var unit = _txtUnit.Text.Trim();

        var price = _allPrices
            .Where(p => p.PriceType == PriceTypes.OnDemand && p.ReservationTerm.Length == 0)
            .OrderBy(p => unit.Length > 0 && string.Equals(p.UnitOfMeasure, unit, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(p => sku.Length > 0 && string.Equals(p.SkuName, sku, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(p => IsDiscountedSku(p.SkuName) ? 1 : 0)
            .ThenBy(p => p.RetailPrice > 0 ? 0 : 1)
            .ThenBy(p => p.RetailPrice)
            .FirstOrDefault();

        if (price is null)
        {
            _lblEstimate.Text = "価格未取得";
            return;
        }

        var monthly = DiagramBuilder.CalculateMonthlyCost(price.RetailPrice, _numUnits.Value, 1m);
        var exact = unit.Length == 0 ||
                    string.Equals(price.UnitOfMeasure, unit, StringComparison.OrdinalIgnoreCase);

        _lblEstimate.Text = $"{UiHelpers.FormatMoney(monthly, _currency)}" +
                            $"（{price.SkuName} / 単価 {MainForm.FormatUnitPrice(price.RetailPrice)} / {price.UnitOfMeasure}）" +
                            (exact ? string.Empty : " ※課金単位が既定と異なります");
    }

    /// <summary>Spot や低優先度のメーターは割引後の価格なので、代表値には使わない。</summary>
    private static bool IsDiscountedSku(string? skuName) =>
        skuName is not null &&
        (skuName.Contains("Spot", StringComparison.OrdinalIgnoreCase) ||
         skuName.Contains("Low Priority", StringComparison.OrdinalIgnoreCase));

    // ---------------------------------------------------------------- 操作

    private void Save()
    {
        var url = _txtDocUrl.Text.Trim();
        if (url.Length > 0 && !Uri.TryCreate(url, UriKind.Absolute, out _))
        {
            MessageBox.Show(this, "ドキュメント URL の形式が正しくありません。", "入力エラー",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _txtDocUrl.Focus();
            return;
        }

        try
        {
            _services.Services.UpdateEditableFields(
                _serviceId,
                NullIfEmpty(_txtSummary.Text),
                NullIfEmpty(_txtDescription.Text),
                NullIfEmpty(url),
                NullIfEmpty(_txtSku.Text),
                NullIfEmpty(_txtUnit.Text),
                _numUnits.Value,
                (_cboCategory.SelectedItem as ServiceCategory)?.CategoryId,
                _chkActive.Checked);

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "保存に失敗しました", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ChangeIcon()
    {
        var pkg = _services.Icons.GetCurrentPackage();
        if (pkg is null)
        {
            MessageBox.Show(this,
                "公式アイコンがまだ取得されていません。メイン画面の [(4) 公式アイコン取得] を先に実行してください。",
                "アイコンの変更", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var form = new IconBrowserForm(_services, pkg, _serviceId);
        if (form.ShowDialog(this) != DialogResult.OK) return;

        _service = _services.Services.GetById(_serviceId) ?? _service;
        _services.IconSource.Clear();
        LoadIcon();
    }

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    protected override void Dispose(bool disposing)
    {
        if (disposing) _pic?.Image?.Dispose();
        base.Dispose(disposing);
    }
}
