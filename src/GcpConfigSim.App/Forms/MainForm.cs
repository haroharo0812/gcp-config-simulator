using System.ComponentModel;
using GcpConfigSim.Core;
using GcpConfigSim.Core.Data;
using GcpConfigSim.Core.Diagram;
using GcpConfigSim.Core.Models;

namespace GcpConfigSim.App.Forms;

/// <summary>
/// メイン画面。機能 (1) サービス一覧の表示と、(2)〜(6) の各機能への入口を持つ。
/// </summary>
public sealed class MainForm : Form
{
    private readonly SimulatorServices _services;
    private readonly AppConfig _config;

    private readonly BindingList<ServiceGridRow> _rows = new();
    private readonly HashSet<int> _selectedIds = new();

    private ToolStripComboBox _cboRegion = null!;
    private ToolStripComboBox _cboCurrency = null!;
    private ToolStripComboBox _cboCategory = null!;
    private ToolStripTextBox _txtKeyword = null!;
    private ToolStripButton _chkPricedOnly = null!;
    private DataGridView _grid = null!;
    private SplitContainer _split = null!;
    private ListBox _lstSelected = null!;
    private Label _lblTotal = null!;
    private Label _lblSelectedCount = null!;
    private Button _btnBuild = null!;
    private ToolStripStatusLabel _statDb = null!;
    private ToolStripStatusLabel _statIcons = null!;
    private ToolStripStatusLabel _statUpdate = null!;
    private ToolStripStatusLabel _statCount = null!;

    private IReadOnlyList<GcpRegion> _regions = Array.Empty<GcpRegion>();
    private IReadOnlyList<ServiceCategory> _categories = Array.Empty<ServiceCategory>();
    private bool _loading = true;
    private bool _splitApplied;

    public MainForm(SimulatorServices services, AppConfig config)
    {
        _services = services;
        _config = config;
        BuildUi();
    }

    private GcpRegion CurrentRegion =>
        _cboRegion.SelectedItem as GcpRegion ?? _services.DefaultRegion;

    private string CurrentCurrency => _cboCurrency.SelectedItem as string ?? Core.Models.Currencies.Display;

    // ---------------------------------------------------------------- UI 構築

    private void BuildUi()
    {
        Text = "Google Cloud 構築構成シミュレーション システム";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1100, 700);
        Size = new Size(1500, 950);
        Font = new Font("Yu Gothic UI", 9F);

        var menu = BuildMenu();
        var tool = BuildToolStrip();
        var status = BuildStatusStrip();

        _split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 6,
        };

        _split.Panel1.Controls.Add(BuildServiceGrid());
        _split.Panel1.Controls.Add(BuildListHeader());
        _split.Panel2.Controls.Add(BuildSelectionPanel());

        Controls.Add(_split);
        Controls.Add(tool);
        Controls.Add(menu);
        Controls.Add(status);
        MainMenuStrip = menu;

        Shown += OnShown;
    }

    private MenuStrip BuildMenu()
    {
        var menu = new MenuStrip { Dock = DockStyle.Top };

        var file = new ToolStripMenuItem("ファイル(&F)");
        file.DropDownItems.Add(new ToolStripMenuItem("接続設定(&C)...", null, (_, _) => ShowConnectionInfo()));
        file.DropDownItems.Add(new ToolStripMenuItem("Cloud Billing API キーの設定(&K)...", null,
            (_, _) => ShowApiKeySetting()));
        file.DropDownItems.Add(new ToolStripMenuItem("作業フォルダーを開く(&W)", null,
            (_, _) => UiHelpers.OpenFolder(_services.WorkRoot, this)));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("終了(&X)", null, (_, _) => Close()));

        var data = new ToolStripMenuItem("データ(&D)");
        data.DropDownItems.Add(new ToolStripMenuItem("最新の利用料に更新(&U)...", null,
            async (_, _) => await RunCatalogUpdateAsync()));
        data.DropDownItems.Add(new ToolStripMenuItem("最新の公式アイコンを取得(&I)...", null,
            async (_, _) => await RunIconDownloadAsync()));
        data.DropDownItems.Add(new ToolStripSeparator());
        data.DropDownItems.Add(new ToolStripMenuItem("アイコン一覧を表示(&B)...", null, (_, _) => ShowIconBrowser()));
        data.DropDownItems.Add(new ToolStripMenuItem("更新履歴(&H)...", null, (_, _) => ShowUpdateHistory()));
        data.DropDownItems.Add(new ToolStripSeparator());
        data.DropDownItems.Add(new ToolStripMenuItem("一覧を再読込(&R)", null, (_, _) => ReloadCatalog()));

        var arch = new ToolStripMenuItem("構成(&A)");
        arch.DropDownItems.Add(new ToolStripMenuItem("選択したサービスで構成図を作成(&N)...", null,
            (_, _) => BuildDiagramFromSelection()));
        arch.DropDownItems.Add(new ToolStripMenuItem("保存済みの構成を開く(&O)...", null, (_, _) => ShowArchitectureList()));

        var help = new ToolStripMenuItem("ヘルプ(&H)");
        help.DropDownItems.Add(new ToolStripMenuItem("バージョン情報(&A)...", null, (_, _) => ShowAbout()));

        menu.Items.AddRange(new ToolStripItem[] { file, data, arch, help });
        return menu;
    }

    private ToolStrip BuildToolStrip()
    {
        var tool = new ToolStrip
        {
            Dock = DockStyle.Top,
            GripStyle = ToolStripGripStyle.Hidden,
            RenderMode = ToolStripRenderMode.System,
            Padding = new Padding(6, 4, 6, 4),
        };

        _cboRegion = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
        _cboRegion.SelectedIndexChanged += (_, _) => { if (!_loading) ReloadCatalog(); };

        _cboCurrency = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 80 };
        _cboCurrency.Items.AddRange(Core.Models.Currencies.Supported.Cast<object>().ToArray());
        _cboCurrency.SelectedIndexChanged += (_, _) => { if (!_loading) ReloadCatalog(); };

        _cboCategory = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190 };
        _cboCategory.SelectedIndexChanged += (_, _) => { if (!_loading) ReloadCatalog(); };

        _txtKeyword = new ToolStripTextBox { Width = 220 };
        _txtKeyword.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            ReloadCatalog();
        };

        _chkPricedOnly = new ToolStripButton("価格ありのみ")
        {
            CheckOnClick = true,
            DisplayStyle = ToolStripItemDisplayStyle.Text,
        };
        _chkPricedOnly.CheckedChanged += (_, _) => { if (!_loading) ReloadCatalog(); };

        var btnSearch = new ToolStripButton("検索") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        btnSearch.Click += (_, _) => ReloadCatalog();

        var btnClear = new ToolStripButton("条件クリア") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        btnClear.Click += (_, _) =>
        {
            _loading = true;
            _txtKeyword.Text = string.Empty;
            _cboCategory.SelectedIndex = 0;
            _chkPricedOnly.Checked = false;
            _loading = false;
            ReloadCatalog();
        };

        var btnUpdate = new ToolStripButton("(3) 最新情報に更新") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        btnUpdate.Click += async (_, _) => await RunCatalogUpdateAsync();

        var btnIcons = new ToolStripButton("(4) 公式アイコン取得") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        btnIcons.Click += async (_, _) => await RunIconDownloadAsync();

        var btnDiagram = new ToolStripButton("(5) 構成図を作成") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        btnDiagram.Click += (_, _) => BuildDiagramFromSelection();

        var btnSaved = new ToolStripButton("保存済み構成") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        btnSaved.Click += (_, _) => ShowArchitectureList();

        tool.Items.AddRange(new ToolStripItem[]
        {
            new ToolStripLabel("リージョン:"), _cboRegion,
            new ToolStripLabel("通貨:"), _cboCurrency,
            new ToolStripSeparator(),
            new ToolStripLabel("分類:"), _cboCategory,
            new ToolStripLabel("検索:"), _txtKeyword, btnSearch, _chkPricedOnly, btnClear,
            new ToolStripSeparator(),
            btnUpdate, btnIcons, btnDiagram, btnSaved,
        });
        return tool;
    }

    private Control BuildListHeader()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = UiHelpers.PanelColor };
        var label = new Label
        {
            Text = "(1) サービス一覧 — 行をダブルクリックすると詳細を表示します (2)",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(10, 0, 0, 0),
            Font = UiHelpers.StrongFont,
            ForeColor = Color.FromArgb(27, 42, 56),
        };
        panel.Controls.Add(label);
        return panel;
    }

    private Control BuildServiceGrid()
    {
        _grid = new DataGridView { Dock = DockStyle.Fill };
        UiHelpers.ApplyGridStyle(_grid, readOnly: false);

        var chk = UiHelpers.CheckColumn("colSelected", "選択", nameof(ServiceGridRow.Selected), 58);
        _grid.Columns.Add(chk);
        _grid.Columns.Add(UiHelpers.TextColumn("colName", "サービス名", nameof(ServiceGridRow.ServiceName), 210));
        _grid.Columns.Add(UiHelpers.TextColumn("colCategory", "分類", nameof(ServiceGridRow.CategoryName), 150));
        _grid.Columns.Add(UiHelpers.TextColumn("colSummary", "機能概要", nameof(ServiceGridRow.Summary), 300,
            DataGridViewAutoSizeColumnMode.Fill));
        _grid.Columns.Add(UiHelpers.TextColumn("colSku", "代表 SKU", nameof(ServiceGridRow.SkuName), 130));
        _grid.Columns.Add(UiHelpers.TextColumn("colPrice", "利用料 (単価)", nameof(ServiceGridRow.UnitPrice), 110,
            align: DataGridViewContentAlignment.MiddleRight));
        _grid.Columns.Add(UiHelpers.TextColumn("colUnit", "単位", nameof(ServiceGridRow.UnitOfMeasure), 110));
        _grid.Columns.Add(UiHelpers.TextColumn("colMonthly", "月額概算", nameof(ServiceGridRow.MonthlyCost), 110,
            align: DataGridViewContentAlignment.MiddleRight));
        _grid.Columns.Add(UiHelpers.TextColumn("colBasePrice", "利用料 (USD)", nameof(ServiceGridRow.BasePrice), 110,
            align: DataGridViewContentAlignment.MiddleRight));
        _grid.Columns.Add(UiHelpers.TextColumn("colBaseMonthly", "月額概算 (USD)", nameof(ServiceGridRow.BaseMonthlyCost), 120,
            align: DataGridViewContentAlignment.MiddleRight));
        _grid.Columns.Add(UiHelpers.TextColumn("colPriceCount", "価格件数", nameof(ServiceGridRow.PriceCount), 80,
            align: DataGridViewContentAlignment.MiddleRight, format: "N0"));
        _grid.Columns.Add(UiHelpers.TextColumn("colIcon", "アイコン", nameof(ServiceGridRow.IconState), 70,
            align: DataGridViewContentAlignment.MiddleCenter));

        foreach (DataGridViewColumn c in _grid.Columns)
            c.ReadOnly = c.Name != "colSelected";

        _grid.CellFormatting += OnGridCellFormatting;
        _grid.CellDoubleClick += OnGridCellDoubleClick;
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell)
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += OnGridCellValueChanged;
        _grid.DataError += (_, e) => e.ThrowException = false;

        _grid.DataSource = _rows;
        return _grid;
    }

    private Control BuildSelectionPanel()
    {
        var root = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };

        var header = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = UiHelpers.PanelColor };
        _lblSelectedCount = new Label
        {
            Text = "構成図に含めるサービス: 0 件",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(10, 0, 0, 0),
            Font = UiHelpers.StrongFont,
        };
        header.Controls.Add(_lblSelectedCount);

        _lstSelected = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            IntegralHeight = false,
            ItemHeight = 20,
        };

        var footer = new Panel { Dock = DockStyle.Bottom, Height = 54, BackColor = UiHelpers.PanelColor };

        _lblTotal = new Label
        {
            Text = "月額概算合計: -",
            Dock = DockStyle.Fill,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(10, 0, 0, 0),
            Font = new Font("Yu Gothic UI", 11F, FontStyle.Bold),
            ForeColor = UiHelpers.AccentColor,
        };

        _btnBuild = new Button
        {
            Text = "(5) この構成で構成図を作成",
            Dock = DockStyle.Right,
            Width = 220,
            Height = 34,
            Enabled = false,
        };
        _btnBuild.Click += (_, _) => BuildDiagramFromSelection();

        var btnClearSel = new Button { Text = "選択をすべて解除", Dock = DockStyle.Right, Width = 140, Height = 34 };
        btnClearSel.Click += (_, _) => ClearSelection();

        var spacer = new Panel { Dock = DockStyle.Right, Width = 8, BackColor = UiHelpers.PanelColor };

        // Dock = Right は後から追加したものほど右端に寄る。
        // 主操作の [構成図を作成] を右端に置きたいので最後に追加し、
        // Dock = Fill のラベルはそれらより後に追加して残り幅を占めさせる。
        footer.Controls.Add(btnClearSel);
        footer.Controls.Add(spacer);
        footer.Controls.Add(_btnBuild);
        footer.Controls.Add(_lblTotal);

        root.Controls.Add(_lstSelected);
        root.Controls.Add(header);
        root.Controls.Add(footer);
        return root;
    }

    private StatusStrip BuildStatusStrip()
    {
        var status = new StatusStrip { Dock = DockStyle.Bottom };
        _statDb = new ToolStripStatusLabel("DB: -") { Spring = false };
        _statCount = new ToolStripStatusLabel("表示: -");
        _statIcons = new ToolStripStatusLabel("アイコン: -");
        _statUpdate = new ToolStripStatusLabel("最終更新: -") { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        status.Items.AddRange(new ToolStripItem[] { _statDb, _statCount, _statIcons, _statUpdate });
        return status;
    }

    // ---------------------------------------------------------------- 初期化

    private void OnShown(object? sender, EventArgs e)
    {
        ApplySplitRatio();
        try
        {
            LoadMasters();
            ReloadCatalog();
            RefreshStatus();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "初期化に失敗しました", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>SplitContainer の分割位置は生成直後に指定しても効かないため、表示後に割合で決める。</summary>
    private void ApplySplitRatio()
    {
        if (_splitApplied) return;
        UiHelpers.SetSplitterRatio(_split, 0.74, 260, 150);
        _splitApplied = true;
    }

    private void LoadMasters()
    {
        _loading = true;

        _regions = _services.Master.GetRegions();
        _cboRegion.Items.Clear();
        foreach (var r in _regions) _cboRegion.Items.Add(r);
        var defaultRegion = _regions.FirstOrDefault(r =>
            string.Equals(r.ArmRegionName, _config.DefaultRegion, StringComparison.OrdinalIgnoreCase)) ?? _regions[0];
        _cboRegion.SelectedItem = defaultRegion;

        // 選べる通貨はプラットフォームごとに違う (AWS の公開価格は USD のみ)。
        // 設定値が候補に無いときは、既定通貨 → 先頭の候補の順に落とす。
        _cboCurrency.SelectedItem =
            _cboCurrency.Items.Contains(_config.DefaultCurrency) ? _config.DefaultCurrency
            : _cboCurrency.Items.Contains(Core.Models.Currencies.Display) ? Core.Models.Currencies.Display
            : _cboCurrency.Items[0];

        _categories = _services.Master.GetCategories();
        _cboCategory.Items.Clear();
        _cboCategory.Items.Add("(すべての分類)");
        foreach (var c in _categories) _cboCategory.Items.Add(c);
        _cboCategory.SelectedIndex = 0;

        _loading = false;
    }

    private void ReloadCatalog()
    {
        if (_regions.Count == 0) return;

        Cursor = Cursors.WaitCursor;
        try
        {
            var query = new ServiceQuery
            {
                RegionId = CurrentRegion.RegionId,
                CurrencyCode = CurrentCurrency,
                CategoryId = (_cboCategory.SelectedItem as ServiceCategory)?.CategoryId,
                Keyword = _txtKeyword.Text,
                PricedOnly = _chkPricedOnly.Checked,
            };

            var data = _services.Services.GetCatalog(query);

            _rows.RaiseListChangedEvents = false;
            _rows.Clear();
            foreach (var r in data)
            {
                var row = new ServiceGridRow(r) { Selected = _selectedIds.Contains(r.Service.ServiceId) };
                row.PropertyChanged += OnRowPropertyChanged;
                _rows.Add(row);
            }
            _rows.RaiseListChangedEvents = true;
            _rows.ResetBindings();

            // 表示通貨が基準通貨と同じときは併記しても意味がないので隠す。
            var showBase = data.Count == 0 || data[0].ShowBaseCurrency;
            _grid.Columns["colBasePrice"]!.Visible = showBase;
            _grid.Columns["colBaseMonthly"]!.Visible = showBase;

            _statCount.Text = $"表示: {data.Count:N0} 件 / 価格あり {data.Count(x => x.RepresentativePrice is not null):N0} 件";
            UpdateSelectionPanel();
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private void RefreshStatus()
    {
        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(_services.Factory.ConnectionString);
        _statDb.Text = $"DB: {builder.DataSource} / {builder.InitialCatalog}";

        var pkg = _services.Icons.GetCurrentPackage();
        _statIcons.Text = pkg is null
            ? "アイコン: 未取得 — [データ] > [最新の公式アイコンを取得] を実行してください"
            : $"アイコン: {pkg.VersionTag} ({pkg.IconCount:N0} 件)";

        var lastPrice = _services.Logs.GetLastSuccess(UpdateTypes.Price);
        _statUpdate.Text = lastPrice is not null
            ? $"最終更新: {lastPrice:yyyy-MM-dd HH:mm}"
            : _services.HasBillingApiKey
                ? "最終更新: 未実行 — [データ] > [最新の利用料に更新] を実行してください"
                // Google Cloud だけは料金 API に API キーが要る。未設定なら先にそこへ誘導する。
                : "最終更新: 未実行 — 利用料の取得には [ファイル] > [Cloud Billing API キーの設定] が必要です";
    }

    // ---------------------------------------------------------------- 一覧の操作

    private void OnGridCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _rows.Count) return;
        var row = _rows[e.RowIndex];
        var name = _grid.Columns[e.ColumnIndex].Name;

        switch (name)
        {
            case "colPrice":
                e.Value = row.UnitPrice is null ? "-" : FormatUnitPrice(row.UnitPrice.Value);
                e.FormattingApplied = true;
                break;
            case "colMonthly":
                e.Value = UiHelpers.FormatMoney(row.MonthlyCost, CurrentCurrency);
                e.FormattingApplied = true;
                break;
            case "colBasePrice":
                e.Value = row.BasePrice is null ? "-" : FormatUnitPrice(row.BasePrice.Value);
                e.FormattingApplied = true;
                e.CellStyle.ForeColor = Color.FromArgb(105, 121, 138);
                break;
            case "colBaseMonthly":
                e.Value = UiHelpers.FormatMoney(row.BaseMonthlyCost, row.BaseCurrencyCode);
                e.FormattingApplied = true;
                e.CellStyle.ForeColor = Color.FromArgb(105, 121, 138);
                break;
            case "colUnit":
                e.Value = row.UnitOfMeasure ?? "-";
                e.FormattingApplied = true;
                break;
            case "colSku":
                e.Value = row.SkuName ?? "-";
                e.FormattingApplied = true;
                break;
            case "colSummary":
                if (string.IsNullOrWhiteSpace(row.Service.Summary))
                    e.CellStyle.ForeColor = Color.FromArgb(150, 150, 150);
                break;
        }
    }

    /// <summary>単価は 1 円未満になることが多いので、桁に応じて小数桁を変える。</summary>
    /// <summary>
    /// 単価の表示。
    /// リクエスト 1 件 0.0000002 のような極端に小さい単価があるため、
    /// 小さいほど桁を増やして「0.000000」と潰れないようにする。
    /// </summary>
    internal static string FormatUnitPrice(decimal value) => value switch
    {
        0 => "0",
        < 0.000001m => value.ToString("N10"),
        < 0.0001m => value.ToString("N8"),
        < 0.01m => value.ToString("N6"),
        < 1m => value.ToString("N4"),
        _ => value.ToString("N2"),
    };

    private void OnGridCellValueChanged(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _rows.Count) return;
        if (_grid.Columns[e.ColumnIndex].Name != "colSelected") return;
        UpdateSelectionPanel();
    }

    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not ServiceGridRow row || e.PropertyName != nameof(ServiceGridRow.Selected)) return;
        if (row.Selected) _selectedIds.Add(row.ServiceId);
        else _selectedIds.Remove(row.ServiceId);
    }

    private void OnGridCellDoubleClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _rows.Count) return;
        if (_grid.Columns[e.ColumnIndex].Name == "colSelected") return;
        ShowServiceDetail(_rows[e.RowIndex]);
    }

    private void ShowServiceDetail(ServiceGridRow row)
    {
        using var form = new ServiceDetailForm(_services, row.Service.ServiceId, CurrentRegion, CurrentCurrency);
        if (form.ShowDialog(this) == DialogResult.OK) ReloadCatalog();
    }

    private void UpdateSelectionPanel()
    {
        var selected = _rows.Where(r => r.Selected).ToList();

        // 一覧の絞り込みで消えている選択もあるため、件数は保持している ID で数える。
        _lblSelectedCount.Text = $"構成図に含めるサービス: {_selectedIds.Count} 件" +
                                 (_selectedIds.Count != selected.Count ? "（うち現在の一覧に表示中: " + selected.Count + " 件）" : string.Empty);

        _lstSelected.BeginUpdate();
        _lstSelected.Items.Clear();
        decimal total = 0;
        decimal baseTotal = 0;
        var unknown = 0;
        var showBase = selected.Count > 0 && selected[0].ShowBaseCurrency;
        var baseCurrency = selected.Count > 0 ? selected[0].BaseCurrencyCode : Core.Models.Currencies.Base;

        foreach (var r in selected.OrderBy(r => r.Service.LayerNo).ThenBy(r => r.ServiceName, StringComparer.Ordinal))
        {
            var cost = r.MonthlyCost;
            if (cost is null) unknown++;
            else total += cost.Value;
            baseTotal += r.BaseMonthlyCost ?? 0m;

            var amount = UiHelpers.FormatMoney(cost, CurrentCurrency);
            if (showBase) amount += $"（{UiHelpers.FormatMoney(r.BaseMonthlyCost, baseCurrency)}）";

            _lstSelected.Items.Add(
                $"[{DiagramBuilder.LayerTitle(r.Service.LayerNo)}] {r.ServiceName}" +
                $"　{(r.SkuName is null ? string.Empty : r.SkuName + " / ")}" +
                $"月額 {amount}");
        }
        _lstSelected.EndUpdate();

        var totalText = UiHelpers.FormatMoney(total, CurrentCurrency);
        if (showBase) totalText += $"（{UiHelpers.FormatMoney(baseTotal, baseCurrency)}）";

        _lblTotal.Text = selected.Count == 0
            ? "月額概算合計: -"
            : $"月額概算合計: {totalText}" +
              (unknown > 0 ? $"（価格未取得 {unknown} 件を除く）" : string.Empty);

        _btnBuild.Enabled = selected.Count > 0;
    }

    private void ClearSelection()
    {
        _selectedIds.Clear();
        foreach (var r in _rows) r.Selected = false;
        _rows.ResetBindings();
        UpdateSelectionPanel();
    }

    // ---------------------------------------------------------------- 機能 (3)(4)

    private async Task RunCatalogUpdateAsync()
    {
        var region = CurrentRegion;
        var currency = CurrentCurrency;

        // Google Cloud の料金 API は API キーを要求する。未設定ならここで案内する。
        if (!EnsureApiKey()) return;

        var confirm = MessageBox.Show(this,
            $"""
            Cloud Billing Catalog API から最新の利用料を取得します。

            リージョン: {region.RegionLabel} [{region.ArmRegionName}]
            通貨      : {currency}

            課金サービスごとに SKU を辿るため、回線状況により数分かかります。
            実行しますか?
            """,
            "(3) 最新の利用料に更新", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (confirm != DialogResult.OK) return;

        using var dialog = new UpdateProgressForm("(3) 最新の利用料に更新");
        var task = dialog.RunAsync(async (progress, ct) =>
        {
            using var client = _services.CreatePriceClient();
            if (!await client.PingAsync(ct))
                throw new InvalidOperationException(
                    "Cloud Billing API に到達できませんでした。API キーの有効性、Cloud Billing API の"
                    + "有効化状態、ネットワーク接続とプロキシ設定を確認してください。");

            var updater = _services.CreateCatalogUpdater();
            var result = await updater.UpdateAsync(
                region, currency, client, progress, _services.MaxSkusPerService, ct);
            return result.BuildMessage();
        });

        dialog.ShowDialog(this);
        await ReportResultAsync(task, "(3) サービス情報の更新");

        ReloadCatalog();
        RefreshStatus();
    }

    private async Task RunIconDownloadAsync()
    {
        using var dialog = new UpdateProgressForm("(4) 最新の公式アイコンを取得");
        var task = dialog.RunAsync(async (progress, ct) =>
        {
            using var client = _services.CreateIconClient();
            var installer = _services.CreateIconInstaller();
            var result = await installer.InstallLatestAsync(client, _services.WorkRoot, progress, ct);
            return result.BuildMessage();
        });

        dialog.ShowDialog(this);
        await ReportResultAsync(task, "(4) 公式アイコンの取得");

        _services.IconSource.Clear();
        ReloadCatalog();
        RefreshStatus();
    }

    private async Task ReportResultAsync(Task<string> task, string title)
    {
        try
        {
            var message = await task;
            MessageBox.Show(this, message, title + " — 完了", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (OperationCanceledException)
        {
            MessageBox.Show(this, "処理を中断しました。", title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, title + " — 失敗", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------- 機能 (5)(6)

    private void BuildDiagramFromSelection()
    {
        var arch = ComposeArchitectureFromSelection();
        if (arch is null)
        {
            MessageBox.Show(this,
                "構成図に含めるサービスが選択されていません。一覧の [選択] 列にチェックを付けてください。",
                "(5) 構成図の作成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var form = new DiagramForm(_services, arch);
        form.ShowDialog(this);
    }

    /// <summary>選択中のサービスから構成を組み立てる。選択が無ければ null。</summary>
    private Architecture? ComposeArchitectureFromSelection()
    {
        var selected = _rows.Where(r => r.Selected).ToList();
        if (selected.Count == 0) return null;

        var inputs = selected.Select(r => new DiagramInput
        {
            ServiceId = r.Service.ServiceId,
            Label = r.ServiceName,
            LayerNo = r.Service.LayerNo,
            CategoryOrder = r.Service.CategoryOrder,
            CategoryName = r.Service.CategoryName,
            IconId = r.Service.IconId,
            IconKey = r.Service.IconKey,
            UnitPrice = r.UnitPrice ?? 0m,
            BaseUnitPrice = r.BasePrice ?? 0m,
            UnitOfMeasure = r.UnitOfMeasure,
            SkuName = r.SkuName ?? r.Service.DefaultSku,
            Quantity = 1m,
            MonthlyUnits = r.Service.DefaultMonthlyUnits,
        }).ToList();

        var name = $"{CurrentRegion.RegionLabel} 構成 {DateTime.Now:yyyyMMdd-HHmm}";
        return DiagramBuilder.Build(name, inputs, CurrentRegion, CurrentCurrency,
            description: $"サービス一覧から {inputs.Count} 件を選択して自動生成しました。",
            baseCurrencyCode: Core.Models.Currencies.Base);
    }

    private void ShowArchitectureList()
    {
        using var form = new ArchitectureListForm(_services);
        form.ShowDialog(this);
    }

    // ---------------------------------------------------------------- その他の画面

    private void ShowUpdateHistory()
    {
        using var form = new UpdateHistoryForm(_services);
        form.ShowDialog(this);
    }

    private void ShowIconBrowser()
    {
        var pkg = _services.Icons.GetCurrentPackage();
        if (pkg is null)
        {
            MessageBox.Show(this,
                "公式アイコンがまだ取得されていません。[データ] > [最新の公式アイコンを取得] を先に実行してください。",
                "アイコン一覧", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var form = new IconBrowserForm(_services, pkg);
        form.ShowDialog(this);
    }

    private void ShowConnectionInfo()
    {
        var text = $"""
            接続文字列 : {_services.Factory.ConnectionString}
            設定ファイル: {AppConfig.ConfigPath}
            作業フォルダー: {_services.WorkRoot}
            Cloud Billing API キー: {(_services.HasBillingApiKey ? "設定済み" : "未設定")}

            接続先を変更する場合は appsettings.json を編集し、アプリを再起動してください。
            API キーは [ファイル] > [Cloud Billing API キーの設定] から登録します。
            """;
        MessageBox.Show(this, text, "接続設定", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>API キーの設定画面を開く。</summary>
    private void ShowApiKeySetting()
    {
        using var dialog = new ApiKeyForm(_services);
        dialog.ShowDialog(this);
        RefreshStatus();
    }

    /// <summary>
    /// 機能 (3) の前にキーの有無を確かめる。
    /// 未設定なら設定画面へ誘導し、登録されたらそのまま続行できるようにする。
    /// </summary>
    private bool EnsureApiKey()
    {
        _services.ReloadSettings();
        if (_services.HasBillingApiKey) return true;

        var answer = MessageBox.Show(this,
            """
            Cloud Billing API の API キーが設定されていません。

            Google Cloud には認証なしで使える料金 API が無いため、(3) の更新には
            無料の API キーが必要です。いま設定しますか?

            キーが無くても、(1) 一覧 / (2) 詳細 / (5) 構成図の作成 / (6) 保存 は
            同梱の初期データで動作します。
            """,
            "(3) 最新の利用料に更新", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
        if (answer != DialogResult.OK) return false;

        using var dialog = new ApiKeyForm(_services);
        dialog.ShowDialog(this);
        RefreshStatus();

        _services.ReloadSettings();
        return _services.HasBillingApiKey;
    }

    // ---------------------------------------------------------------- 画面検証用の入口
    // tools/GcpConfigSim.UiSmoke から画面を自動操作して画像を残すために公開している。

    internal void AutomationSetKeyword(string keyword)
    {
        _txtKeyword.Text = keyword;
        ReloadCatalog();
    }

    /// <summary>service_code を指定して一覧の [選択] を付ける。戻り値は実際に選べた件数。</summary>
    internal int AutomationSelect(IEnumerable<string> serviceCodes)
    {
        var set = new HashSet<string>(serviceCodes, StringComparer.OrdinalIgnoreCase);
        var hit = 0;
        foreach (var row in _rows.Where(r => set.Contains(r.Service.ServiceCode)))
        {
            row.Selected = true;
            hit++;
        }
        _rows.ResetBindings();
        UpdateSelectionPanel();
        return hit;
    }

    internal Architecture? AutomationComposeArchitecture() => ComposeArchitectureFromSelection();

    internal int AutomationRowCount => _rows.Count;

    internal int AutomationFindServiceId(string serviceCode) =>
        _rows.FirstOrDefault(r => string.Equals(r.Service.ServiceCode, serviceCode, StringComparison.OrdinalIgnoreCase))
             ?.Service.ServiceId ?? 0;

    internal GcpRegion AutomationRegion => CurrentRegion;

    internal string AutomationCurrency => CurrentCurrency;

    private void ShowAbout()
    {
        var text = """
            Google Cloud 構築構成シミュレーション システム

            (1) サービス名・機能概要・利用料の一覧表示
            (2) 行のダブルクリックで詳細表示
            (3) 最新の利用料への更新 (Cloud Billing Catalog API)
            (4) 公式アイコンのダウンロード (Google Cloud アイコン)
            (5) 選択した構成からの構成図の自動生成
            (6) 構成図の保存 (DB / PNG / SVG / EMF)

            利用料は Cloud Billing Catalog API の公開値を用いた概算であり、
            実際の請求額 (確約利用割引・継続利用割引・段階料金) とは異なります。
            (3) の更新には利用者自身の API キーが必要です。
            """;
        MessageBox.Show(this, text, "バージョン情報", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
