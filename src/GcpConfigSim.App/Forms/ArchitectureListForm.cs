using System.ComponentModel;
using GcpConfigSim.Core;
using GcpConfigSim.Core.Models;

namespace GcpConfigSim.App.Forms;

/// <summary>機能 (6)：保存済みの構成を一覧し、開く・削除する画面。</summary>
public sealed class ArchitectureListForm : Form
{
    private readonly SimulatorServices _services;
    private readonly BindingList<ArchitectureSummary> _rows = new();

    private DataGridView _grid = null!;
    private Label _lblCount = null!;
    private ListBox _lstExports = null!;

    public ArchitectureListForm(SimulatorServices services)
    {
        _services = services;
        BuildUi();
    }

    private void BuildUi()
    {
        Text = "保存済みの構成";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(980, 560);
        Size = new Size(1120, 660);
        Font = new Font("Yu Gothic UI", 9F);
        ShowInTaskbar = false;

        var header = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = UiHelpers.PanelColor };
        _lblCount = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(10, 0, 0, 0),
            Font = UiHelpers.StrongFont,
        };
        header.Controls.Add(_lblCount);

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 6,
        };
        split.Panel1.Controls.Add(BuildGrid());

        _lstExports = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            IntegralHeight = false,
            Font = new Font("Consolas", 9F),
        };
        _lstExports.DoubleClick += (_, _) =>
        {
            if (_lstExports.SelectedItem is ExportEntry entry) UiHelpers.OpenFolder(entry.Path, this);
        };

        var exportHeader = new Panel { Dock = DockStyle.Top, Height = 28, BackColor = UiHelpers.PanelColor };
        exportHeader.Controls.Add(new Label
        {
            Text = "書き出し履歴 — 行をダブルクリックすると保存先フォルダーを開きます",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(10, 0, 0, 0),
        });

        split.Panel2.Controls.Add(_lstExports);
        split.Panel2.Controls.Add(exportHeader);

        Controls.Add(split);
        Controls.Add(header);
        Controls.Add(BuildFooter());

        Shown += (_, _) =>
        {
            UiHelpers.SetSplitterRatio(split, 0.66, 200, 100);
            LoadData();
        };
    }

    private Control BuildGrid()
    {
        _grid = new DataGridView { Dock = DockStyle.Fill };
        UiHelpers.ApplyGridStyle(_grid);

        _grid.Columns.Add(UiHelpers.TextColumn("colId", "番号", nameof(ArchitectureSummary.ArchitectureId), 60,
            align: DataGridViewContentAlignment.MiddleRight));
        _grid.Columns.Add(UiHelpers.TextColumn("colName", "構成名", nameof(ArchitectureSummary.ArchitectureName), 250));
        _grid.Columns.Add(UiHelpers.TextColumn("colRegion", "リージョン", nameof(ArchitectureSummary.RegionLabel), 170));
        _grid.Columns.Add(UiHelpers.TextColumn("colNodes", "サービス数", nameof(ArchitectureSummary.NodeCount), 90,
            align: DataGridViewContentAlignment.MiddleRight, format: "N0"));
        _grid.Columns.Add(UiHelpers.TextColumn("colEdges", "接続線", nameof(ArchitectureSummary.EdgeCount), 70,
            align: DataGridViewContentAlignment.MiddleRight, format: "N0"));
        _grid.Columns.Add(UiHelpers.TextColumn("colTotal", "月額概算", nameof(ArchitectureSummary.MonthlyTotal), 190,
            align: DataGridViewContentAlignment.MiddleRight));
        _grid.Columns.Add(UiHelpers.TextColumn("colExports", "書き出し", nameof(ArchitectureSummary.ExportCount), 80,
            align: DataGridViewContentAlignment.MiddleRight, format: "N0"));
        _grid.Columns.Add(UiHelpers.TextColumn("colUpdated", "更新日時", nameof(ArchitectureSummary.UpdatedAt), 140,
            format: "yyyy-MM-dd HH:mm"));
        _grid.Columns.Add(UiHelpers.TextColumn("colDesc", "説明", nameof(ArchitectureSummary.Description), 200,
            DataGridViewAutoSizeColumnMode.Fill));

        _grid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _rows.Count) return;
            if (_grid.Columns[e.ColumnIndex].Name != "colTotal") return;
            var row = _rows[e.RowIndex];
            var text = UiHelpers.FormatMoney(row.MonthlyTotal, row.CurrencyCode);
            if (!string.Equals(row.CurrencyCode, row.BaseCurrencyCode, StringComparison.OrdinalIgnoreCase))
                text += $"（{UiHelpers.FormatMoney(row.BaseMonthlyTotal, row.BaseCurrencyCode)}）";
            e.Value = text;
            e.FormattingApplied = true;
        };

        _grid.SelectionChanged += (_, _) => LoadExports();
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) OpenSelected(); };
        _grid.DataSource = _rows;
        return _grid;
    }

    private Control BuildFooter()
    {
        var panel = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = UiHelpers.PanelColor };

        var btnOpen = new Button { Text = "開く", Size = new Size(110, 32), Location = new Point(14, 10) };
        btnOpen.Click += (_, _) => OpenSelected();

        var btnDelete = new Button { Text = "削除", Size = new Size(110, 32), Location = new Point(132, 10) };
        btnDelete.Click += (_, _) => DeleteSelected();

        var btnRefresh = new Button { Text = "再読込", Size = new Size(110, 32), Location = new Point(250, 10) };
        btnRefresh.Click += (_, _) => LoadData();

        var btnClose = new Button
        {
            Text = "閉じる",
            Size = new Size(110, 32),
            Location = new Point(0, 10),
            DialogResult = DialogResult.Cancel,
        };
        panel.Resize += (_, _) => btnClose.Left = panel.Width - 126;

        panel.Controls.AddRange(new Control[] { btnOpen, btnDelete, btnRefresh, btnClose });
        CancelButton = btnClose;
        return panel;
    }

    private void LoadData()
    {
        var data = _services.Architectures.GetSummaries();

        _rows.RaiseListChangedEvents = false;
        _rows.Clear();
        foreach (var d in data) _rows.Add(d);
        _rows.RaiseListChangedEvents = true;
        _rows.ResetBindings();

        _lblCount.Text = data.Count == 0
            ? "保存済みの構成はまだありません。サービス一覧から構成図を作成して保存してください。"
            : $"保存済みの構成: {data.Count:N0} 件 — 行をダブルクリックすると開きます";

        LoadExports();
    }

    private ArchitectureSummary? Current =>
        _grid.CurrentRow is { Index: >= 0 } r && r.Index < _rows.Count ? _rows[r.Index] : null;

    private void LoadExports()
    {
        _lstExports.Items.Clear();
        var current = Current;
        if (current is null) return;

        foreach (var e in _services.Architectures.GetExports(current.ArchitectureId))
            _lstExports.Items.Add(new ExportEntry(e.FilePath,
                $"{e.ExportedAt:yyyy-MM-dd HH:mm}  {e.ExportFormat,-4}  {e.FileSize / 1024.0,8:N0} KB  {e.FilePath}"));
    }

    private void OpenSelected()
    {
        var current = Current;
        if (current is null) return;

        try
        {
            var arch = _services.Architectures.Load(current.ArchitectureId);
            if (arch is null)
            {
                MessageBox.Show(this, "構成が見つかりませんでした。一覧を再読込します。", "構成を開く",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                LoadData();
                return;
            }

            using var form = new DiagramForm(_services, arch);
            form.ShowDialog(this);
            LoadData();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "構成を開けませんでした", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void DeleteSelected()
    {
        var current = Current;
        if (current is null) return;

        var answer = MessageBox.Show(this,
            $"""
            次の構成を削除します。元に戻せません。

            番号  : {current.ArchitectureId}
            構成名: {current.ArchitectureName}

            書き出し済みのファイルは削除されません。
            """,
            "構成の削除", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
        if (answer != DialogResult.OK) return;

        try
        {
            _services.Architectures.Delete(current.ArchitectureId);
            LoadData();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "削除に失敗しました", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private sealed record ExportEntry(string Path, string Display)
    {
        public override string ToString() => Display;
    }
}
