using GcpConfigSim.Core.GcpApi;

namespace GcpConfigSim.App.Forms;

/// <summary>
/// 機能 (3)(4) の実行中に出す進捗ダイアログ。処理そのものは呼び出し側から渡す。
/// 中断ボタンで CancellationToken を発火させる。
/// </summary>
public sealed class UpdateProgressForm : Form
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Label _lblPhase;
    private readonly Label _lblDetail;
    private readonly ProgressBar _bar;
    private readonly ListBox _log;
    private readonly Button _btnCancel;

    private Task<string>? _task;
    private string? _lastPhase;

    public UpdateProgressForm(string title)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ControlBox = false;
        ClientSize = new Size(620, 340);
        Font = new Font("Yu Gothic UI", 9F);

        _lblPhase = new Label
        {
            Text = "準備しています...",
            Location = new Point(16, 16),
            Size = new Size(588, 22),
            Font = new Font("Yu Gothic UI", 10.5F, FontStyle.Bold),
        };

        _lblDetail = new Label
        {
            Text = string.Empty,
            Location = new Point(16, 42),
            Size = new Size(588, 20),
            ForeColor = Color.FromArgb(90, 107, 123),
            AutoEllipsis = true,
        };

        _bar = new ProgressBar
        {
            Location = new Point(16, 68),
            Size = new Size(588, 18),
            Style = ProgressBarStyle.Marquee,
            MarqueeAnimationSpeed = 30,
        };

        _log = new ListBox
        {
            Location = new Point(16, 98),
            Size = new Size(588, 190),
            IntegralHeight = false,
            Font = new Font("Consolas", 9F),
        };

        _btnCancel = new Button
        {
            Text = "中断",
            Location = new Point(504, 298),
            Size = new Size(100, 30),
        };
        _btnCancel.Click += (_, _) =>
        {
            _btnCancel.Enabled = false;
            _btnCancel.Text = "中断中...";
            _cts.Cancel();
        };

        Controls.AddRange(new Control[] { _lblPhase, _lblDetail, _bar, _log, _btnCancel });
        Shown += OnShown;
    }

    /// <summary>処理を登録する。ShowDialog を呼ぶと実行され、終了時に自動で閉じる。</summary>
    public Task<string> RunAsync(Func<IProgress<UpdateProgress>, CancellationToken, Task<string>> action)
    {
        var progress = new Progress<UpdateProgress>(Report);
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        Shown += async (_, _) =>
        {
            try
            {
                var result = await action(progress, _cts.Token);
                tcs.TrySetResult(result);
            }
            catch (OperationCanceledException)
            {
                tcs.TrySetCanceled(_cts.Token);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
            finally
            {
                if (IsHandleCreated && !IsDisposed) BeginInvoke(Close);
            }
        };

        _task = tcs.Task;
        return _task;
    }

    /// <summary>画面検証ツールから [中断] を押した状態を作る。</summary>
    internal void AutomationCancel()
    {
        _btnCancel.PerformClick();
    }

    private void OnShown(object? sender, EventArgs e) => _btnCancel.Focus();

    private void Report(UpdateProgress p)
    {
        if (IsDisposed) return;

        _lblPhase.Text = p.Phase;
        _lblDetail.Text = p.Detail ?? string.Empty;

        if (p.Total > 0)
        {
            if (_bar.Style != ProgressBarStyle.Continuous)
            {
                _bar.Style = ProgressBarStyle.Continuous;
                _bar.Maximum = 100;
            }
            _bar.Value = Math.Clamp(p.Percent, 0, 100);
        }
        else if (_bar.Style != ProgressBarStyle.Marquee)
        {
            _bar.Style = ProgressBarStyle.Marquee;
        }

        // 同じ工程の細かい進捗でログが埋まらないよう、工程が変わったときと節目だけ残す。
        var line = $"{DateTime.Now:HH:mm:ss}  [{p.Phase}] {p.Detail}";
        if (_lastPhase != p.Phase)
        {
            _lastPhase = p.Phase;
            AppendLog(line);
        }
        else if (p.Total > 0 && p.Current % Math.Max(1, p.Total / 10) == 0)
        {
            AppendLog(line);
        }
        else if (p.Total <= 0 && p.Current % 5 == 0)
        {
            AppendLog(line);
        }
    }

    private void AppendLog(string line)
    {
        _log.Items.Add(line);
        _log.TopIndex = _log.Items.Count - 1;
        if (_log.Items.Count > 500) _log.Items.RemoveAt(0);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // 処理中に閉じられないようにする。中断ボタン経由でのみ終了させる。
        if (_task is { IsCompleted: false } && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _cts.Dispose();
        base.Dispose(disposing);
    }
}
