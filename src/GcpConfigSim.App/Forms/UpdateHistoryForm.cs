using System.ComponentModel;
using GcpConfigSim.Core;
using GcpConfigSim.Core.Models;

namespace GcpConfigSim.App.Forms;

/// <summary>機能 (3)(4) の実行履歴を確認する画面。</summary>
public sealed class UpdateHistoryForm : Form
{
    private readonly SimulatorServices _services;
    private readonly BindingList<UpdateLogEntry> _rows = new();

    private DataGridView _grid = null!;
    private TextBox _txtMessage = null!;
    private Label _lblCount = null!;

    public UpdateHistoryForm(SimulatorServices services)
    {
        _services = services;
        BuildUi();
    }

    private void BuildUi()
    {
        Text = "更新履歴";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(900, 520);
        Size = new Size(1020, 620);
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

        _txtMessage = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None,
            Font = new Font("Consolas", 9.5F),
            BackColor = Color.White,
        };
        split.Panel2.Controls.Add(_txtMessage);

        var footer = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = UiHelpers.PanelColor };
        var btnRefresh = new Button { Text = "再読込", Size = new Size(110, 32), Location = new Point(14, 10) };
        btnRefresh.Click += (_, _) => LoadData();
        var btnClose = new Button
        {
            Text = "閉じる",
            Size = new Size(110, 32),
            Location = new Point(0, 10),
            DialogResult = DialogResult.Cancel,
        };
        footer.Resize += (_, _) => btnClose.Left = footer.Width - 126;
        footer.Controls.AddRange(new Control[] { btnRefresh, btnClose });
        CancelButton = btnClose;

        Controls.Add(split);
        Controls.Add(header);
        Controls.Add(footer);

        Shown += (_, _) =>
        {
            UiHelpers.SetSplitterRatio(split, 0.62, 180, 90);
            LoadData();
        };
    }

    private Control BuildGrid()
    {
        _grid = new DataGridView { Dock = DockStyle.Fill };
        UiHelpers.ApplyGridStyle(_grid);

        _grid.Columns.Add(UiHelpers.TextColumn("colId", "番号", nameof(UpdateLogEntry.LogId), 60,
            align: DataGridViewContentAlignment.MiddleRight));
        _grid.Columns.Add(UiHelpers.TextColumn("colType", "種別", nameof(UpdateLogEntry.UpdateType), 100));
        _grid.Columns.Add(UiHelpers.TextColumn("colStatus", "状態", nameof(UpdateLogEntry.Status), 90));
        _grid.Columns.Add(UiHelpers.TextColumn("colStart", "開始", nameof(UpdateLogEntry.StartedAt), 150,
            format: "yyyy-MM-dd HH:mm:ss"));
        _grid.Columns.Add(UiHelpers.TextColumn("colEnd", "終了", nameof(UpdateLogEntry.FinishedAt), 150,
            format: "yyyy-MM-dd HH:mm:ss"));
        _grid.Columns.Add(UiHelpers.TextColumn("colAdd", "追加", nameof(UpdateLogEntry.AddedCount), 70,
            align: DataGridViewContentAlignment.MiddleRight, format: "N0"));
        _grid.Columns.Add(UiHelpers.TextColumn("colUpd", "更新", nameof(UpdateLogEntry.UpdatedCount), 70,
            align: DataGridViewContentAlignment.MiddleRight, format: "N0"));
        _grid.Columns.Add(UiHelpers.TextColumn("colSkip", "対象外", nameof(UpdateLogEntry.SkippedCount), 70,
            align: DataGridViewContentAlignment.MiddleRight, format: "N0"));
        _grid.Columns.Add(UiHelpers.TextColumn("colMsg", "内容", nameof(UpdateLogEntry.Message), 200,
            DataGridViewAutoSizeColumnMode.Fill));

        _grid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _rows.Count) return;
            var row = _rows[e.RowIndex];
            var name = _grid.Columns[e.ColumnIndex].Name;

            if (name == "colType")
            {
                e.Value = row.UpdateType switch
                {
                    UpdateTypes.Price => "(3) 価格・サービス",
                    UpdateTypes.ServiceCatalog => "(3) サービス",
                    UpdateTypes.Icon => "(4) アイコン",
                    _ => row.UpdateType,
                };
                e.FormattingApplied = true;
            }
            else if (name == "colStatus")
            {
                e.Value = row.Status switch
                {
                    UpdateStatuses.Success => "成功",
                    UpdateStatuses.Partial => "一部成功",
                    UpdateStatuses.Failed => "失敗",
                    UpdateStatuses.Canceled => "中断",
                    _ => row.Status,
                };
                e.FormattingApplied = true;
                e.CellStyle.ForeColor = row.Status switch
                {
                    UpdateStatuses.Failed => Color.FromArgb(178, 34, 34),
                    UpdateStatuses.Canceled => Color.FromArgb(150, 110, 20),
                    _ => e.CellStyle.ForeColor,
                };
            }
            else if (name == "colMsg")
            {
                e.Value = row.Message?.Replace(Environment.NewLine, " / ");
                e.FormattingApplied = true;
            }
        };

        _grid.SelectionChanged += (_, _) =>
        {
            if (_grid.CurrentRow is { Index: >= 0 } r && r.Index < _rows.Count)
            {
                var row = _rows[r.Index];
                _txtMessage.Text = string.Join(Environment.NewLine, new[]
                {
                    $"種別  : {row.UpdateType}",
                    $"状態  : {row.Status}",
                    $"開始  : {row.StartedAt:yyyy-MM-dd HH:mm:ss}",
                    $"終了  : {(row.FinishedAt is null ? "-" : row.FinishedAt.Value.ToString("yyyy-MM-dd HH:mm:ss"))}",
                    $"所要  : {(row.Duration is null ? "-" : row.Duration.Value.TotalSeconds.ToString("N1") + " 秒")}",
                    $"件数  : 追加 {row.AddedCount:N0} / 更新 {row.UpdatedCount:N0} / 対象外 {row.SkippedCount:N0}",
                    string.Empty,
                    row.Message ?? string.Empty,
                });
            }
            else
            {
                _txtMessage.Text = string.Empty;
            }
        };

        _grid.DataSource = _rows;
        return _grid;
    }

    private void LoadData()
    {
        var data = _services.Logs.GetRecent(200);

        _rows.RaiseListChangedEvents = false;
        _rows.Clear();
        foreach (var d in data) _rows.Add(d);
        _rows.RaiseListChangedEvents = true;
        _rows.ResetBindings();

        _lblCount.Text = data.Count == 0
            ? "更新履歴はまだありません。"
            : $"更新履歴: {data.Count:N0} 件（新しい順、最大 200 件）";
    }
}
