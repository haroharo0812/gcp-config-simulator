using System.ComponentModel;
using GcpConfigSim.Core;
using GcpConfigSim.Core.Diagram;
using GcpConfigSim.Core.Models;
using GcpConfigSim.Core.Rendering;

namespace GcpConfigSim.App.Forms;

/// <summary>
/// 機能 (5)(6)：自動生成した構成図の確認・調整と、DB / PNG / SVG への保存。
/// </summary>
public sealed class DiagramForm : Form
{
    private readonly SimulatorServices _services;
    private readonly Architecture _arch;
    private readonly BindingList<NodeGridRow> _nodes = new();

    private TextBox _txtName = null!;
    private TextBox _txtDescription = null!;
    private ComboBox _cboLayout = null!;
    private ComboBox _cboZoom = null!;
    private DataGridView _grid = null!;
    private Panel _canvasHost = null!;
    private PictureBox _canvas = null!;
    private Label _lblTotal = null!;
    private Label _lblCanvasInfo = null!;
    private ToolStripStatusLabel _status = null!;

    private bool _dirty;
    private bool _suppressGridEvents;

    /// <summary>描画中の再入を防ぐ。描画はキャンバスのサイズを変えるため、そのままだと Resize と往復する。</summary>
    private bool _rendering;

    /// <summary>「全体表示」で最後に使った倍率。誤差程度の変化では描き直さない。</summary>
    private double _lastScale;

    /// <summary>ウィンドウのリサイズ中に何度も描き直さないためのまとめ待ち。</summary>
    private System.Windows.Forms.Timer? _resizeTimer;

    public DiagramForm(SimulatorServices services, Architecture architecture)
    {
        _services = services;
        _arch = architecture;
        BuildUi();
    }

    /// <summary>保存された構成の ID。未保存なら 0。</summary>
    public int SavedArchitectureId => _arch.ArchitectureId;

    // ---------------------------------------------------------------- UI 構築

    private void BuildUi()
    {
        Text = "構成図";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(1150, 720);
        Size = new Size(1560, 960);
        WindowState = FormWindowState.Maximized;
        Font = new Font("Yu Gothic UI", 9F);
        ShowInTaskbar = false;

        var tool = BuildToolStrip();
        var status = BuildStatusStrip();

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 6,
        };
        split.Panel1.Controls.Add(BuildNodeGrid());
        split.Panel1.Controls.Add(BuildNodeHeader());
        split.Panel1.Controls.Add(BuildTotalPanel());
        split.Panel2.Controls.Add(BuildCanvas());
        split.Panel2.Controls.Add(BuildCanvasHeader());

        Controls.Add(split);
        Controls.Add(tool);
        Controls.Add(status);

        Shown += (_, _) =>
        {
            UiHelpers.SetSplitterRatio(split, 0.44, 380, 400);
            LoadNodes();
            Rerender();
        };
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

        var hostName = new ToolStripControlHost(_txtName = new TextBox { Width = 280, Text = _arch.ArchitectureName });
        _txtName.TextChanged += (_, _) => { _arch.ArchitectureName = _txtName.Text; MarkDirty(); };

        _cboLayout = new ComboBox { Width = 140, DropDownStyle = ComboBoxStyle.DropDownList };
        _cboLayout.Items.AddRange(new object[] { "階層レイアウト", "グリッドレイアウト" });
        _cboLayout.SelectedIndex = _arch.LayoutMode == LayoutModes.Grid ? 1 : 0;
        _cboLayout.SelectedIndexChanged += (_, _) => Relayout();

        _cboZoom = new ComboBox { Width = 110, DropDownStyle = ComboBoxStyle.DropDownList };
        _cboZoom.Items.AddRange(new object[] { "全体表示", "50%", "75%", "100%", "150%", "200%" });
        _cboZoom.SelectedIndex = 0;
        _cboZoom.SelectedIndexChanged += (_, _) => Rerender();

        var btnRelayout = new ToolStripButton("再レイアウト") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        btnRelayout.Click += (_, _) => Relayout();

        var btnSaveDb = new ToolStripButton("(6) 構成を保存") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        btnSaveDb.Click += (_, _) => SaveToDatabase(showMessage: true);

        var btnPng = new ToolStripButton("PNG で保存") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        btnPng.Click += (_, _) => Export("PNG");

        var btnSvg = new ToolStripButton("SVG で保存") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        btnSvg.Click += (_, _) => Export("SVG");

        var btnEmf = new ToolStripButton("EMF で保存") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        btnEmf.ToolTipText = "Word / Excel に図形として貼れる形式で保存します。";
        btnEmf.Click += (_, _) => Export("EMF");

        var btnCopy = new ToolStripButton("図をコピー") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        btnCopy.ToolTipText = "クリップボードへ載せます。Word / Excel へそのまま貼り付けられます。";
        btnCopy.Click += (_, _) => CopyToClipboard();

        var btnExports = new ToolStripButton("保存履歴") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        btnExports.Click += (_, _) => ShowExportHistory();

        tool.Items.AddRange(new ToolStripItem[]
        {
            new ToolStripLabel("構成名:"), hostName,
            new ToolStripLabel("配置:"), new ToolStripControlHost(_cboLayout), btnRelayout,
            new ToolStripSeparator(),
            new ToolStripLabel("表示倍率:"), new ToolStripControlHost(_cboZoom),
            new ToolStripSeparator(),
            btnSaveDb, btnCopy, btnPng, btnSvg, btnEmf, btnExports,
        });
        return tool;
    }

    private StatusStrip BuildStatusStrip()
    {
        var status = new StatusStrip { Dock = DockStyle.Bottom };
        _status = new ToolStripStatusLabel("準備中") { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        status.Items.Add(_status);
        return status;
    }

    private Control BuildNodeHeader()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 62, BackColor = UiHelpers.PanelColor };

        var label = new Label
        {
            Text = "構成に含まれるサービス — SKU・単価・使用量・数量を直接編集できます",
            Location = new Point(10, 6),
            Size = new Size(540, 20),
            Font = UiHelpers.StrongFont,
        };

        var lblDesc = new Label { Text = "説明:", Location = new Point(10, 33), Size = new Size(40, 20) };
        _txtDescription = new TextBox
        {
            Location = new Point(52, 30),
            Size = new Size(460, 24),
            Text = _arch.Description ?? string.Empty,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
        };
        _txtDescription.TextChanged += (_, _) => { _arch.Description = _txtDescription.Text; MarkDirty(); };

        panel.Controls.AddRange(new Control[] { label, lblDesc, _txtDescription });
        panel.Resize += (_, _) => _txtDescription.Width = Math.Max(200, panel.Width - 66);
        return panel;
    }

    private Control BuildNodeGrid()
    {
        _grid = new DataGridView { Dock = DockStyle.Fill };
        UiHelpers.ApplyGridStyle(_grid, readOnly: false);

        _grid.Columns.Add(UiHelpers.TextColumn("colLayer", "段", nameof(NodeGridRow.LayerName), 140));
        _grid.Columns.Add(UiHelpers.TextColumn("colLabel", "表示名", nameof(NodeGridRow.NodeLabel), 190));
        _grid.Columns.Add(UiHelpers.TextColumn("colSku", "SKU", nameof(NodeGridRow.SkuName), 130));
        _grid.Columns.Add(UiHelpers.TextColumn("colPrice", "単価", nameof(NodeGridRow.UnitPrice), 100,
            align: DataGridViewContentAlignment.MiddleRight));
        _grid.Columns.Add(UiHelpers.TextColumn("colUnit", "単位", nameof(NodeGridRow.UnitOfMeasure), 110));
        _grid.Columns.Add(UiHelpers.TextColumn("colUnits", "月間使用量", nameof(NodeGridRow.MonthlyUnits), 100,
            align: DataGridViewContentAlignment.MiddleRight, format: "N4"));
        _grid.Columns.Add(UiHelpers.TextColumn("colQty", "数量", nameof(NodeGridRow.Quantity), 70,
            align: DataGridViewContentAlignment.MiddleRight, format: "N0"));
        _grid.Columns.Add(UiHelpers.TextColumn("colCost", "月額", nameof(NodeGridRow.MonthlyCost), 120,
            align: DataGridViewContentAlignment.MiddleRight));
        _grid.Columns.Add(UiHelpers.TextColumn("colBaseCost", "月額 (USD)", nameof(NodeGridRow.BaseMonthlyCost), 110,
            align: DataGridViewContentAlignment.MiddleRight));
        _grid.Columns.Add(UiHelpers.TextColumn("colNote", "備考", nameof(NodeGridRow.Note), 150,
            DataGridViewAutoSizeColumnMode.Fill));

        foreach (DataGridViewColumn c in _grid.Columns)
            c.ReadOnly = c.Name is "colLayer" or "colUnit" or "colCost" or "colBaseCost";

        _grid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _nodes.Count) return;
            var name = _grid.Columns[e.ColumnIndex].Name;
            if (name == "colPrice")
            {
                e.Value = MainForm.FormatUnitPrice(_nodes[e.RowIndex].UnitPrice);
                e.FormattingApplied = true;
            }
            else if (name == "colCost")
            {
                e.Value = UiHelpers.FormatMoney(_nodes[e.RowIndex].MonthlyCost, _arch.CurrencyCode);
                e.FormattingApplied = true;
            }
            else if (name == "colBaseCost")
            {
                e.Value = UiHelpers.FormatMoney(_nodes[e.RowIndex].BaseMonthlyCost, _arch.BaseCurrencyCode);
                e.FormattingApplied = true;
                e.CellStyle.ForeColor = Color.FromArgb(105, 121, 138);
            }
        };

        _grid.CellValueChanged += (_, e) =>
        {
            if (_suppressGridEvents || e.RowIndex < 0 || e.RowIndex >= _nodes.Count) return;
            _nodes[e.RowIndex].Recalculate();
            RefreshTotals();
            MarkDirty();
            Rerender();
        };

        _grid.DataError += (_, e) =>
        {
            e.ThrowException = false;
            e.Cancel = true;
            _status.Text = "入力値の形式が正しくありません。数値の列には数値を入力してください。";
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("この行を構成から外す", null, (_, _) => RemoveSelectedNode());
        menu.Items.Add("この行を上の段へ移動", null, (_, _) => MoveSelectedNode(-1));
        menu.Items.Add("この行を下の段へ移動", null, (_, _) => MoveSelectedNode(1));
        _grid.ContextMenuStrip = menu;

        _grid.DataSource = _nodes;
        return _grid;
    }

    private Control BuildTotalPanel()
    {
        var panel = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = UiHelpers.PanelColor };
        _lblTotal = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(10, 0, 0, 0),
            Font = new Font("Yu Gothic UI", 11F, FontStyle.Bold),
            ForeColor = UiHelpers.AccentColor,
        };
        panel.Controls.Add(_lblTotal);
        return panel;
    }

    private Control BuildCanvasHeader()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = UiHelpers.PanelColor };
        _lblCanvasInfo = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(10, 0, 0, 0),
            Font = UiHelpers.StrongFont,
        };
        panel.Controls.Add(_lblCanvasInfo);
        return panel;
    }

    private Control BuildCanvas()
    {
        _canvasHost = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.FromArgb(232, 236, 241) };

        // AutoSize にするとスクロールバーの出入りでホストの内寸が変わり、
        // 「全体表示」の再描画と往復してしまうため、サイズは描画側から明示的に決める。
        _canvas = new PictureBox
        {
            SizeMode = PictureBoxSizeMode.Normal,
            BackColor = Color.White,
            Location = new Point(12, 12),
            Size = new Size(200, 200),
        };
        _canvasHost.Controls.Add(_canvas);

        _resizeTimer = new System.Windows.Forms.Timer { Interval = 250 };
        _resizeTimer.Tick += (_, _) =>
        {
            _resizeTimer!.Stop();
            if (_cboZoom.SelectedIndex == 0) Rerender();
        };
        _canvasHost.Resize += (_, _) =>
        {
            if (_rendering || _cboZoom.SelectedIndex != 0) return;
            _resizeTimer!.Stop();
            _resizeTimer.Start();
        };
        return _canvasHost;
    }

    // ---------------------------------------------------------------- 状態

    private void LoadNodes()
    {
        _suppressGridEvents = true;
        _nodes.RaiseListChangedEvents = false;
        _nodes.Clear();
        foreach (var n in _arch.Nodes.OrderBy(n => n.LayerNo).ThenBy(n => n.SeqNo))
            _nodes.Add(new NodeGridRow(n));
        _nodes.RaiseListChangedEvents = true;
        _nodes.ResetBindings();
        _suppressGridEvents = false;

        _grid.Columns["colBaseCost"]!.Visible = _arch.ShowBaseCurrency;
        RefreshTotals();
    }

    private void RefreshTotals()
    {
        _arch.MonthlyTotal = _arch.Nodes.Sum(n => n.MonthlyCost);
        _arch.BaseMonthlyTotal = _arch.Nodes.Sum(n => n.BaseMonthlyCost);
        var unpriced = _arch.Nodes.Count(n => n.UnitPrice == 0m);

        var total = UiHelpers.FormatMoney(_arch.MonthlyTotal, _arch.CurrencyCode);
        if (_arch.ShowBaseCurrency)
            total += $"（{UiHelpers.FormatMoney(_arch.BaseMonthlyTotal, _arch.BaseCurrencyCode)}）";

        _lblTotal.Text = $"月額概算合計: {total}" +
                         $"（{_arch.Nodes.Count} サービス）" +
                         (unpriced > 0 ? $" — 単価未取得 {unpriced} 件" : string.Empty);
    }

    private void MarkDirty()
    {
        _dirty = true;
        Text = $"構成図 — {_arch.ArchitectureName} *";
    }

    private void ClearDirty()
    {
        _dirty = false;
        Text = $"構成図 — {_arch.ArchitectureName}";
    }

    // ---------------------------------------------------------------- 描画

    private void Relayout()
    {
        // 段の情報はどちらの配置でも保持されるので、いつでも切り替え直せる。
        _arch.LayoutMode = _cboLayout.SelectedIndex == 1 ? LayoutModes.Grid : LayoutModes.Layered;

        DiagramBuilder.Layout(_arch);
        DiagramBuilder.BuildEdges(_arch);
        LoadNodes();
        MarkDirty();
        Rerender();
    }

    private void Rerender()
    {
        if (_arch.Nodes.Count == 0)
        {
            _canvas.Image?.Dispose();
            _canvas.Image = null;
            _lblCanvasInfo.Text = "構成にサービスがありません。";
            return;
        }

        if (_rendering) return;

        var requested = ResolveScale();

        // 「全体表示」ではスクロールバーの出入りで倍率が僅かに揺れる。
        // 1% 未満の差は描き直さず、振動を止める。
        if (_cboZoom.SelectedIndex == 0 && _canvas.Image is not null &&
            Math.Abs(requested - _lastScale) < 0.01) return;

        _rendering = true;
        Cursor = Cursors.WaitCursor;
        try
        {
            _services.IconSource.Preload(_arch.Nodes.Where(n => n.IconId is not null).Select(n => n.IconId!.Value));

            var scale = requested;
            _lastScale = scale;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var bmp = DiagramRenderer.RenderToBitmap(_arch, _services.IconSource, scale);
            sw.Stop();

            _canvas.Image?.Dispose();
            _canvas.Image = bmp;
            _canvas.Size = bmp.Size;

            _lblCanvasInfo.Text =
                $"構成図 — {_arch.CanvasWidth} x {_arch.CanvasHeight} px / 表示倍率 {scale * 100:N0}% / " +
                $"ノード {_arch.Nodes.Count} 件・接続線 {_arch.Edges.Count} 本";
            _status.Text = $"描画 {sw.ElapsedMilliseconds} ms / アイコン未割当 {_arch.Nodes.Count(n => n.IconId is null)} 件";
        }
        catch (Exception ex)
        {
            _status.Text = $"描画に失敗しました: {ex.Message}";
            MessageBox.Show(this, ex.Message, "構成図の描画に失敗しました",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = Cursors.Default;
            _rendering = false;
        }
    }

    private double ResolveScale()
    {
        if (_cboZoom.SelectedIndex > 0)
        {
            var text = (_cboZoom.SelectedItem as string ?? "100%").TrimEnd('%');
            return double.TryParse(text, out var pct) ? pct / 100.0 : 1.0;
        }

        // 「全体表示」はキャンバス領域に収まる倍率を選ぶ。
        var availW = Math.Max(200, _canvasHost.ClientSize.Width - 40);
        var availH = Math.Max(200, _canvasHost.ClientSize.Height - 40);
        var scale = Math.Min(availW / (double)_arch.CanvasWidth, availH / (double)_arch.CanvasHeight);
        return Math.Clamp(scale, 0.15, 2.0);
    }

    // ---------------------------------------------------------------- 行の操作

    private void RemoveSelectedNode()
    {
        if (_grid.CurrentRow is null || _grid.CurrentRow.Index >= _nodes.Count) return;
        var row = _nodes[_grid.CurrentRow.Index];

        if (_arch.Nodes.Count <= 1)
        {
            MessageBox.Show(this, "構成にはサービスが 1 件以上必要です。", "構成の編集",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _arch.Nodes.Remove(row.Node);
        DiagramBuilder.Layout(_arch);
        DiagramBuilder.BuildEdges(_arch);
        LoadNodes();
        MarkDirty();
        Rerender();
    }

    private void MoveSelectedNode(int delta)
    {
        if (_grid.CurrentRow is null || _grid.CurrentRow.Index >= _nodes.Count) return;
        var node = _nodes[_grid.CurrentRow.Index].Node;

        var newLayer = Math.Clamp(node.LayerNo + delta, 0, 6);
        if (newLayer == node.LayerNo) return;

        node.LayerNo = newLayer;
        DiagramBuilder.Layout(_arch);
        DiagramBuilder.BuildEdges(_arch);
        LoadNodes();
        MarkDirty();
        Rerender();
    }

    // ---------------------------------------------------------------- 保存

    private bool SaveToDatabase(bool showMessage)
    {
        var name = _txtName.Text.Trim();
        if (name.Length == 0)
        {
            MessageBox.Show(this, "構成名を入力してください。", "構成の保存",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _txtName.Focus();
            return false;
        }

        if (_services.Architectures.NameExists(name, _arch.ArchitectureId))
        {
            var answer = MessageBox.Show(this,
                $"同じ名前の構成が既に保存されています。{Environment.NewLine}別の構成として保存しますか?",
                "構成の保存", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return false;
        }

        try
        {
            _arch.ArchitectureName = name;
            _arch.Description = _txtDescription.Text;
            _arch.UpdatedAt = DateTime.Now;
            _arch.CreatedBy = Environment.UserName;
            RefreshTotals();

            var id = _services.Architectures.Save(_arch);
            ClearDirty();
            _status.Text = $"構成を保存しました (architecture_id = {id})";

            if (showMessage)
            {
                MessageBox.Show(this,
                    $"""
                    構成を保存しました。

                    構成名  : {_arch.ArchitectureName}
                    管理番号: {id}
                    サービス: {_arch.Nodes.Count} 件
                    月額概算: {UiHelpers.FormatMoney(_arch.MonthlyTotal, _arch.CurrencyCode)}{(_arch.ShowBaseCurrency ? $" / {UiHelpers.FormatMoney(_arch.BaseMonthlyTotal, _arch.BaseCurrencyCode)}" : string.Empty)}
                    """,
                    "(6) 構成の保存", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "構成の保存に失敗しました",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private void Export(string format)
    {
        if (_arch.ArchitectureId == 0 || _dirty)
        {
            var answer = MessageBox.Show(this,
                "書き出す前に構成をデータベースへ保存します。よろしいですか?",
                $"{format} で保存", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (answer != DialogResult.OK) return;
            if (!SaveToDatabase(showMessage: false)) return;
        }

        Directory.CreateDirectory(_services.ExportRoot);
        var safeName = MakeSafeFileName(_arch.ArchitectureName);

        using var dialog = new SaveFileDialog
        {
            Title = $"構成図を {format} で保存",
            InitialDirectory = _services.ExportRoot,
            FileName = $"{safeName}_{DateTime.Now:yyyyMMdd_HHmmss}.{format.ToLowerInvariant()}",
            Filter = format switch
            {
                "PNG" => "PNG 画像 (*.png)|*.png",
                "SVG" => "SVG 画像 (*.svg)|*.svg",
                "EMF" => "拡張メタファイル (*.emf)|*.emf",
                _ => "すべてのファイル (*.*)|*.*",
            },
            OverwritePrompt = true,
            AddExtension = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        Cursor = Cursors.WaitCursor;
        try
        {
            var size = WriteDiagramFile(format, dialog.FileName);

            _services.Architectures.AddExport(_arch.ArchitectureId, format, dialog.FileName, size);
            _status.Text = $"{format} を保存しました: {dialog.FileName} ({size / 1024.0:N0} KB)";

            var answer = MessageBox.Show(this,
                $"""
                {format} を保存しました。

                {dialog.FileName}
                サイズ: {size / 1024.0:N0} KB
                {FormatHint(format)}

                保存先のフォルダーを開きますか?
                """,
                $"{format} で保存", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (answer == DialogResult.Yes) UiHelpers.OpenFolder(dialog.FileName, this);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, $"{format} の保存に失敗しました",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    /// <summary>
    /// 指定した形式で構成図をファイルへ書き出す。戻り値は書き出したバイト数。
    /// 画面の [〜で保存] と画面検証ツールの両方がここを通るので、形式の分岐は 1 か所で済む。
    /// </summary>
    private long WriteDiagramFile(string format, string path)
    {
        _services.IconSource.Preload(_arch.Nodes.Where(n => n.IconId is not null).Select(n => n.IconId!.Value));

        return format switch
        {
            "PNG" => DiagramRenderer.SavePng(_arch, _services.IconSource, path, scale: 2.0),
            "SVG" => DiagramRenderer.SaveSvg(_arch, _services.IconSource, path),
            "EMF" => DiagramRenderer.SaveEmf(_arch, _services.IconSource, path),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "未対応の形式です。"),
        };
    }

    /// <summary>書き出した形式の使い分けを一言で添える。</summary>
    private static string FormatHint(string format) => format switch
    {
        "EMF" => "Word / Excel に図形として貼れます。拡大・印刷しても劣化しません。",
        "SVG" => "ブラウザーや図ツールで開けます。Word / Excel にも挿入できます。",
        "PNG" => "どのアプリにも貼れます。2 倍解像度で書き出しています。",
        _ => string.Empty,
    };

    /// <summary>構成図をクリップボードへ載せる。</summary>
    private void CopyToClipboard()
    {
        if (_arch.Nodes.Count == 0)
        {
            MessageBox.Show(this, "構成にサービスがありません。", "図をコピー",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Cursor = Cursors.WaitCursor;
        try
        {
            _services.IconSource.Preload(_arch.Nodes.Where(n => n.IconId is not null).Select(n => n.IconId!.Value));
            DiagramClipboard.Copy(_arch, _services.IconSource, this);

            _status.Text = "構成図をクリップボードへコピーしました。Word / Excel に貼り付けられます。";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "コピーに失敗しました",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private void ShowExportHistory()
    {
        if (_arch.ArchitectureId == 0)
        {
            MessageBox.Show(this, "この構成はまだ保存されていません。", "保存履歴",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var exports = _services.Architectures.GetExports(_arch.ArchitectureId);
        if (exports.Count == 0)
        {
            MessageBox.Show(this, "書き出し履歴はまだありません。", "保存履歴",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var text = string.Join(Environment.NewLine, exports.Select(e =>
            $"{e.ExportedAt:yyyy-MM-dd HH:mm}  {e.ExportFormat,-4}  {e.FileSize / 1024.0,8:N0} KB  {e.FilePath}"));
        MessageBox.Show(this, text, $"保存履歴 — {_arch.ArchitectureName}",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    // ---------------------------------------------------------------- 画面検証用の入口
    // tools/GcpConfigSim.UiSmoke から、保存と書き出しの経路を実際に通すために公開している。

    internal bool AutomationSaveToDatabase() => SaveToDatabase(showMessage: false);

    /// <summary>ファイル選択ダイアログを出さずに書き出す。戻り値は書き出したバイト数。</summary>
    internal long AutomationExport(string format, string path)
    {
        var size = WriteDiagramFile(format, path);

        if (_arch.ArchitectureId > 0)
            _services.Architectures.AddExport(_arch.ArchitectureId, format, path, size);
        return size;
    }

    internal void AutomationCopyToClipboard() => CopyToClipboard();

    internal void AutomationRelayout(bool grid)
    {
        _cboLayout.SelectedIndex = grid ? 1 : 0;
    }

    internal void AutomationSetZoom(int index) => _cboZoom.SelectedIndex = index;

    internal int AutomationNodeCount => _arch.Nodes.Count;

    internal decimal AutomationMonthlyTotal => _arch.MonthlyTotal;

    internal bool AutomationHasImage => _canvas.Image is not null;

    internal static string MakeSafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return cleaned.Length == 0 ? "architecture" : cleaned;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_dirty && e.CloseReason == CloseReason.UserClosing)
        {
            var answer = MessageBox.Show(this,
                "変更が保存されていません。保存して閉じますか?",
                "構成図", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);

            if (answer == DialogResult.Cancel) { e.Cancel = true; return; }
            if (answer == DialogResult.Yes && !SaveToDatabase(showMessage: false)) { e.Cancel = true; return; }
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _resizeTimer?.Stop();
            _resizeTimer?.Dispose();
            _canvas?.Image?.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>構成図のノードを表で編集するための行。</summary>
public sealed class NodeGridRow : INotifyPropertyChanged
{
    public NodeGridRow(ArchitectureNode node) => Node = node;

    public ArchitectureNode Node { get; }

    public string LayerName => DiagramBuilder.LayerTitle(Node.LayerNo);

    public string NodeLabel
    {
        get => Node.NodeLabel;
        set { Node.NodeLabel = value ?? string.Empty; Raise(); }
    }

    public string? SkuName
    {
        get => Node.SkuName;
        set { Node.SkuName = value; Raise(); }
    }

    public decimal UnitPrice
    {
        get => Node.UnitPrice;
        set
        {
            // 表示通貨の単価を手で変えたら、基準通貨側も同じ比率で合わせる。
            // 比率が取れない (元が 0) ときは基準通貨の単価を伏せる。
            Node.BaseUnitPrice = Node.UnitPrice > 0m
                ? decimal.Round(Node.BaseUnitPrice * (value / Node.UnitPrice), 6, MidpointRounding.AwayFromZero)
                : 0m;
            Node.UnitPrice = value;
            Recalculate();
        }
    }

    public string? UnitOfMeasure => Node.UnitOfMeasure;

    public decimal MonthlyUnits
    {
        get => Node.MonthlyUnits;
        set { Node.MonthlyUnits = value; Recalculate(); }
    }

    public decimal Quantity
    {
        get => Node.Quantity;
        set { Node.Quantity = value <= 0 ? 1m : value; Recalculate(); }
    }

    public decimal MonthlyCost => Node.MonthlyCost;

    public decimal BaseMonthlyCost => Node.BaseMonthlyCost;

    public string? Note
    {
        get => Node.Note;
        set { Node.Note = value; Raise(); }
    }

    /// <summary>単価・使用量・数量のいずれかが変わったら月額を計算し直す。</summary>
    public void Recalculate()
    {
        Node.MonthlyCost = DiagramBuilder.CalculateMonthlyCost(Node.UnitPrice, Node.MonthlyUnits, Node.Quantity);
        Node.BaseMonthlyCost = DiagramBuilder.CalculateMonthlyCost(Node.BaseUnitPrice, Node.MonthlyUnits, Node.Quantity);
        Raise(nameof(MonthlyCost));
        Raise(nameof(BaseMonthlyCost));
        Raise();
    }

    private void Raise(string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name ?? string.Empty));

    public event PropertyChangedEventHandler? PropertyChanged;
}
