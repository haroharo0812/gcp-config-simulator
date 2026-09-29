using GcpConfigSim.Core;

namespace GcpConfigSim.App.Forms;

/// <summary>
/// Cloud Billing API の API キーを入力する画面。
///
/// Azure / AWS は認証なしで公開料金を取得できるが、Google Cloud には
/// 認証不要の料金 API が無い。機能 (3) だけは利用者自身の API キーが必要になるため、
/// 取得手順を画面に書いたうえでキーを預かる。
/// キーは m_app_setting に保存し、画面上は伏せ字で扱う。
/// </summary>
public sealed class ApiKeyForm : Form
{
    private readonly SimulatorServices _services;
    private readonly TextBox _txtKey = new();
    private readonly CheckBox _chkShow = new();
    private readonly Label _lblState = new();

    public ApiKeyForm(SimulatorServices services)
    {
        _services = services;

        Text = "Cloud Billing API キーの設定";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(700, 430);
        Font = new Font("Yu Gothic UI", 9F);

        var guide = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = SystemColors.Window,
            Dock = DockStyle.Top,
            Height = 250,
            Text = string.Join(Environment.NewLine, new[]
            {
                "Google Cloud には、認証なしで使える料金 API がありません。",
                "機能 (3)「最新の利用料に更新」を使うには、Cloud Billing API の",
                "API キーが必要です。キーの作成と利用は無料です。",
                "",
                "【取得手順】",
                "  1. Google Cloud コンソール (console.cloud.google.com) にサインインし、",
                "     プロジェクトを選ぶ (無ければ新規作成する)",
                "  2. [API とサービス] > [ライブラリ] で「Cloud Billing API」を検索し、",
                "     [有効にする] を押す",
                "  3. [API とサービス] > [認証情報] > [認証情報を作成] > [API キー]",
                "     を選び、表示されたキーをコピーする",
                "  4. [キーを制限] で「API の制限」に Cloud Billing API だけを指定する",
                "     (漏えい時の影響を抑えるため、必ず設定することを推奨する)",
                "  5. 下の欄に貼り付けて [保存して接続確認] を押す",
                "",
                "【キーが無い場合】",
                "  (1) 一覧表示 / (2) 詳細表示 / (5) 構成図の自動作成 / (6) 保存 は、",
                "  同梱の初期データで動作します。(3) の実行のみができません。",
                "",
                "【保存先】",
                "  入力したキーは接続先データベースの m_app_setting テーブルに",
                "  平文で保存されます。共用の DB では取り扱いに注意してください。",
            }),
        };

        var keyPanel = new Panel { Dock = DockStyle.Top, Height = 120, Padding = new Padding(0, 12, 0, 0) };

        var lbl = new Label { Text = "API キー", AutoSize = true, Location = new Point(0, 18) };
        _txtKey.Location = new Point(80, 15);
        _txtKey.Width = 560;
        _txtKey.UseSystemPasswordChar = true;
        _txtKey.Text = _services.BillingApiKey;

        _chkShow.Text = "入力内容を表示する";
        _chkShow.AutoSize = true;
        _chkShow.Location = new Point(80, 45);
        _chkShow.CheckedChanged += (_, _) => _txtKey.UseSystemPasswordChar = !_chkShow.Checked;

        _lblState.AutoSize = false;
        _lblState.Location = new Point(80, 72);
        _lblState.Size = new Size(560, 40);
        _lblState.Text = _services.HasBillingApiKey ? "現在: 設定済み" : "現在: 未設定";

        keyPanel.Controls.AddRange(new Control[] { lbl, _txtKey, _chkShow, _lblState });

        var buttons = new Panel { Dock = DockStyle.Bottom, Height = 46 };

        var btnTest = new Button { Text = "保存して接続確認(&T)", Width = 170, Height = 30 };
        btnTest.Location = new Point(220, 8);
        btnTest.Click += async (_, _) => await SaveAndTestAsync();

        var btnClear = new Button { Text = "キーを消去(&D)", Width = 130, Height = 30 };
        btnClear.Location = new Point(400, 8);
        btnClear.Click += (_, _) => ClearKey();

        var btnClose = new Button { Text = "閉じる(&C)", Width = 110, Height = 30, DialogResult = DialogResult.Cancel };
        btnClose.Location = new Point(540, 8);

        buttons.Controls.AddRange(new Control[] { btnTest, btnClear, btnClose });

        var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16) };
        host.Controls.Add(keyPanel);
        host.Controls.Add(guide);

        Controls.Add(host);
        Controls.Add(buttons);
        CancelButton = btnClose;
    }

    /// <summary>保存後にキーが設定されたか。呼び出し側が更新処理を続けるかの判断に使う。</summary>
    public bool KeyIsSet => _services.HasBillingApiKey;

    private async Task SaveAndTestAsync()
    {
        var key = _txtKey.Text.Trim();
        if (key.Length == 0)
        {
            MessageBox.Show(this, "API キーを入力してください。", "Cloud Billing API キーの設定",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _services.SaveBillingApiKey(key);
        _lblState.Text = "現在: 設定済み — 接続を確認しています...";

        try
        {
            UseWaitCursor = true;
            using var client = _services.CreatePriceClient();
            var ok = await client.PingAsync();

            _lblState.Text = ok
                ? "現在: 設定済み — Cloud Billing API へ接続できました。"
                : "現在: 設定済み — ただし Cloud Billing API へ接続できませんでした。";

            if (ok)
            {
                MessageBox.Show(this,
                    "API キーを保存し、Cloud Billing API への接続を確認しました。" + Environment.NewLine +
                    "[データ] > [最新の利用料に更新] を実行できます。",
                    "Cloud Billing API キーの設定", MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.OK;
                Close();
            }
            else
            {
                MessageBox.Show(this,
                    "キーは保存しましたが、Cloud Billing API へ接続できませんでした。" + Environment.NewLine +
                    "・Cloud Billing API が有効化されているか" + Environment.NewLine +
                    "・キーの制限に Cloud Billing API が含まれているか" + Environment.NewLine +
                    "・社内プロキシで googleapis.com への通信が遮断されていないか" + Environment.NewLine +
                    "を確認してください。",
                    "Cloud Billing API キーの設定", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally
        {
            UseWaitCursor = false;
        }
    }

    private void ClearKey()
    {
        if (MessageBox.Show(this, "保存済みの API キーを消去します。よろしいですか?",
                "Cloud Billing API キーの設定", MessageBoxButtons.OKCancel, MessageBoxIcon.Question)
            != DialogResult.OK) return;

        _services.SaveBillingApiKey(string.Empty);
        _txtKey.Clear();
        _lblState.Text = "現在: 未設定";
    }
}
