using System.Drawing.Imaging;
using GcpConfigSim.App;
using GcpConfigSim.App.Forms;
using GcpConfigSim.Core;
using GcpConfigSim.Core.Models;

namespace GcpConfigSim.UiSmoke;

/// <summary>
/// 画面の自動確認。各フォームを実際に表示して操作し、スクリーンショットを残す。
/// 使い方: GcpConfigSim.UiSmoke.exe &lt;出力フォルダー&gt;
/// </summary>
internal static partial class Program
{
    private static readonly List<string> Results = new();
    private static string _outDir = string.Empty;
    private static int _fail;

    [STAThread]
    private static int Main(string[] args)
    {
        // ApplicationConfiguration.Initialize() は参照先の GcpConfigSim.App にも
        // 同名の生成型があり型が衝突する (CS0436) ため、同等の初期化を直接呼ぶ。
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.SetDefaultFont(new Font("Yu Gothic UI", 9F));

        _outDir = args.FirstOrDefault() ?? Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(_outDir);

        var conn = Environment.GetEnvironmentVariable("ACS_CONNSTR")
                   ?? @"Server=.\SQLEXPRESS;Database=GcpConfigSimDb;Integrated Security=true;TrustServerCertificate=true;";
        var config = new AppConfig { ConnectionString = conn };
        var services = new SimulatorServices(conn, config.ResolveWorkRoot());

        if (!services.Factory.TryConnect(out var message))
        {
            Console.Error.WriteLine($"DB 接続に失敗しました: {message}");
            return 2;
        }

        try
        {
            RunMainForm(services, config);
            RunServiceDetail(services);

            // 機能 (3)(4) は利用者がボタンを押したときにだけ通る経路なので、
            // 進捗ダイアログごと実際に走らせて確認する。
            Step("(4) アイコン取得の実行", () => UpdateFlowChecks.RunIconUpdate(services));
            // Google Cloud の料金 API は API キーを要求するので、
            // 未設定のときは (3) の実行だけ見送り、案内画面の確認に替える。
            if (services.HasBillingApiKey)
                Step("(3) 価格更新の実行", () => UpdateFlowChecks.RunPriceUpdate(services));
            else
                Step("(3) API キー未設定時の案内", () => RunApiKeyForm(services));
            Step("更新処理の中断", () => UpdateFlowChecks.RunCancel(services));
            Step("更新処理の失敗通知", UpdateFlowChecks.RunFailure);

            RunDiagram(services);
            RunIconBrowser(services);
            RunArchitectureList(services);
            RunUpdateHistory(services);
        }
        catch (Exception ex)
        {
            _fail++;
            Results.Add($"NG  想定外のエラー: {ex}");
        }

        // 後続の Office 貼り付け確認 (build/check-clipboard-paste.ps1) 用に、
        // 最後にもう一度クリップボードへ載せてから終わる。
        if (_fail == 0) LeaveDiagramOnClipboard(services);

        var report = Path.Combine(_outDir, "ui-smoke-report.txt");
        File.WriteAllText(report, string.Join(Environment.NewLine, Results), System.Text.Encoding.UTF8);

        foreach (var line in Results) Console.WriteLine(line);
        Console.WriteLine();
        Console.WriteLine(_fail == 0 ? "画面確認: すべて成功" : $"画面確認: {_fail} 件失敗");
        return _fail == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- 各画面

    private static void RunMainForm(SimulatorServices services, AppConfig config)
    {
        Step("メイン画面 (機能 1)", () =>
        {
            using var form = new MainForm(services, config);
            form.WindowState = FormWindowState.Normal;
            form.Size = new Size(1500, 950);
            Show(form);

            if (form.AutomationRowCount == 0) throw new InvalidOperationException("サービス一覧が空です。");
            Capture(form, "01_main_list");

            var selected = form.AutomationSelect(SampleServiceCodes);
            if (selected < 10) throw new InvalidOperationException($"選択できたサービスが少なすぎます: {selected}");
            Pump();
            Capture(form, "02_main_selected");

            form.AutomationSetKeyword("データベース");
            Pump();
            if (form.AutomationRowCount == 0) throw new InvalidOperationException("キーワード検索の結果が 0 件です。");
            Capture(form, "03_main_keyword");

            form.AutomationSetKeyword(string.Empty);
            Pump();

            form.Close();
            return $"一覧 {form.AutomationRowCount} 行 / 選択 {selected} 件";
        });
    }

    private static void RunServiceDetail(SimulatorServices services)
    {
        Step("サービス詳細 (機能 2)", () =>
        {
            var region = services.DefaultRegion;
            var target = services.Services
                .GetCatalog(new Core.Data.ServiceQuery { RegionId = region.RegionId, CurrencyCode = services.DefaultCurrency })
                .FirstOrDefault(r => r.Service.ServiceCode == "compute-engine")
                ?? throw new InvalidOperationException("compute-engine が見つかりません。");

            using var form = new ServiceDetailForm(services, target.Service.ServiceId, region, services.DefaultCurrency);
            form.WindowState = FormWindowState.Normal;
            form.Size = new Size(1080, 800);
            Show(form);
            Capture(form, "04_service_detail");
            form.Close();

            return $"{target.Service.DisplayName} / 価格 {target.PriceCount:N0} 件";
        });
    }

    private static void RunDiagram(SimulatorServices services)
    {
        Step("構成図 (機能 5・6)", () =>
        {
            var arch = BuildSampleArchitecture(services);

            using var form = new DiagramForm(services, arch);
            form.WindowState = FormWindowState.Normal;
            form.Size = new Size(1560, 960);
            Show(form);

            if (!form.AutomationHasImage) throw new InvalidOperationException("構成図が描画されていません。");
            Capture(form, "05_diagram");

            // 表示倍率と配置の切り替えが通ることを確認する。
            form.AutomationSetZoom(3);           // 100%
            Pump(4);
            if (!form.AutomationHasImage) throw new InvalidOperationException("倍率変更後に描画が失われました。");

            form.AutomationRelayout(grid: true);
            Pump(4);
            Capture(form, "05b_diagram_grid");
            var gridEdges = arch.Edges.Count;

            form.AutomationRelayout(grid: false);
            Pump(4);
            form.AutomationSetZoom(0);           // 全体表示
            Pump(4);

            if (form.AutomationNodeCount != arch.Nodes.Count)
                throw new InvalidOperationException("再レイアウトでノードが失われました。");
            if (gridEdges != 0)
                throw new InvalidOperationException("グリッド配置で接続線が残っています。");
            if (arch.Edges.Count == 0)
                throw new InvalidOperationException("階層配置へ戻したのに接続線が復元されていません。");
            if (arch.Nodes.Select(n => n.LayerNo).Distinct().Count() == 1)
                throw new InvalidOperationException("配置を往復したら段の情報が失われました。");

            // (6) 画面から保存と書き出しを実行する。
            if (!form.AutomationSaveToDatabase())
                throw new InvalidOperationException("構成の保存に失敗しました。");
            if (form.SavedArchitectureId <= 0)
                throw new InvalidOperationException("保存後も構成 ID が採番されていません。");

            var png = Path.Combine(_outDir, "06_diagram_export.png");
            var svg = Path.Combine(_outDir, "06_diagram_export.svg");
            var emf = Path.Combine(_outDir, "06_diagram_export.emf");
            var pngSize = form.AutomationExport("PNG", png);
            var svgSize = form.AutomationExport("SVG", svg);
            var emfSize = form.AutomationExport("EMF", emf);
            if (emfSize < 10_000) throw new InvalidOperationException($"EMF が小さすぎます: {emfSize}");

            // 形式ごとに中身が本当に違うことを確かめる (分岐の取り違えで SVG が .emf に出ていたことがある)。
            var emfHead = File.ReadAllBytes(emf).Take(44).ToArray();
            if (System.Text.Encoding.ASCII.GetString(emfHead, 40, 4) != " EMF")
                throw new InvalidOperationException("EMF の中身が拡張メタファイルではありません。");
            if (!File.ReadAllText(svg).StartsWith("<?xml", StringComparison.Ordinal))
                throw new InvalidOperationException("SVG の中身が XML ではありません。");

            // Word / Excel へ貼れるよう、クリップボードに図形と画像の両方を載せる。
            form.AutomationCopyToClipboard();
            Pump(4);
            if (!Clipboard.ContainsData(DataFormats.EnhancedMetafile))
                throw new InvalidOperationException("クリップボードに拡張メタファイルが載っていません。");
            if (!Clipboard.ContainsImage())
                throw new InvalidOperationException("クリップボードに画像が載っていません。");

            var archId = form.SavedArchitectureId;
            form.Close();

            if (pngSize < 10_000) throw new InvalidOperationException($"PNG が小さすぎます: {pngSize}");

            // 保存したものを読み戻して、同じ内容で開けることを確かめる。
            var reloaded = services.Architectures.Load(archId)
                ?? throw new InvalidOperationException("保存した構成を読み戻せません。");
            if (reloaded.Nodes.Count != arch.Nodes.Count)
                throw new InvalidOperationException(
                    $"読み戻したノード数が一致しません: {reloaded.Nodes.Count} != {arch.Nodes.Count}");
            if (reloaded.Nodes.Any(n => n.IconId is null))
                throw new InvalidOperationException("読み戻した構成でアイコンが失われています。");

            var exports = services.Architectures.GetExports(archId);
            if (exports.Count < 3) throw new InvalidOperationException($"書き出し履歴が足りません: {exports.Count}");

            return $"ノード {arch.Nodes.Count} / 保存 id={archId} / 読み戻し {reloaded.Nodes.Count} 件 / " +
                   $"PNG {pngSize / 1024.0:N0} KB / SVG {svgSize / 1024.0:N0} KB / EMF {emfSize / 1024.0:N0} KB / " +
                   $"クリップボードOK / 履歴 {exports.Count} 件";
        });
    }

    private static void RunIconBrowser(SimulatorServices services)
    {
        Step("アイコン一覧 (機能 4)", () =>
        {
            var pkg = services.Icons.GetCurrentPackage()
                      ?? throw new InvalidOperationException("アイコンパッケージが未取得です。");

            using var form = new IconBrowserForm(services, pkg);
            form.WindowState = FormWindowState.Normal;
            form.Size = new Size(1000, 680);
            Show(form);
            Capture(form, "07_icon_browser");
            form.Close();

            return $"{pkg.VersionTag} / {pkg.IconCount:N0} 件";
        });
    }

    private static void RunArchitectureList(SimulatorServices services)
    {
        Step("保存済み構成 (機能 6)", () =>
        {
            // 一覧に出す行が必要なので、無ければ 1 件保存しておく。
            if (services.Architectures.GetSummaries().Count == 0)
            {
                var arch = BuildSampleArchitecture(services);
                arch.ArchitectureName = $"画面確認用サンプル構成 {DateTime.Now:yyyyMMdd-HHmmss}";
                services.Architectures.Save(arch);
            }

            using var form = new ArchitectureListForm(services);
            form.WindowState = FormWindowState.Normal;
            form.Size = new Size(1120, 660);
            Show(form);
            Capture(form, "08_architecture_list");
            form.Close();

            return $"{services.Architectures.GetSummaries().Count} 件";
        });
    }

    private static void RunUpdateHistory(SimulatorServices services)
    {
        Step("更新履歴 (機能 3・4)", () =>
        {
            using var form = new UpdateHistoryForm(services);
            form.WindowState = FormWindowState.Normal;
            form.Size = new Size(1020, 620);
            Show(form);
            Capture(form, "09_update_history");
            form.Close();

            return $"{services.Logs.GetRecent(200).Count} 件";
        });
    }

    /// <summary>終了時にクリップボードへ構成図を残す。Office への貼り付け確認で使う。</summary>
    private static void LeaveDiagramOnClipboard(SimulatorServices services)
    {
        Step("クリップボードへ保持", () =>
        {
            var arch = BuildSampleArchitecture(services);
            using var form = new DiagramForm(services, arch);
            form.WindowState = FormWindowState.Normal;
            form.Size = new Size(1200, 800);
            Show(form);
            form.AutomationCopyToClipboard();
            Pump(6);

            var ok = Clipboard.ContainsData(DataFormats.EnhancedMetafile);
            form.Close();

            if (!ok) throw new InvalidOperationException("クリップボードへ載せられませんでした。");
            return "拡張メタファイルとビットマップを載せた状態で終了";
        });
    }

    // ---------------------------------------------------------------- 補助

    private static readonly string[] SampleServiceCodes =
    {
        "cloud-cdn", "cloud-dns",
        "vpc", "cloud-load-balancing", "cloud-armor",
        "cloud-run", "gke", "cloud-functions",
        "cloud-sql", "cloud-storage", "memorystore",
        "api-gateway", "pubsub", "vertex-ai",
        "iam", "kms",
        "cloud-monitoring", "cloud-logging",
    };

    private static Architecture BuildSampleArchitecture(SimulatorServices services)
    {
        var region = services.DefaultRegion;
        var rows = services.Services
            .GetCatalog(new Core.Data.ServiceQuery { RegionId = region.RegionId, CurrencyCode = services.DefaultCurrency })
            .ToDictionary(r => r.Service.ServiceCode, StringComparer.OrdinalIgnoreCase);

        var inputs = new List<Core.Diagram.DiagramInput>();
        foreach (var code in SampleServiceCodes)
        {
            if (!rows.TryGetValue(code, out var row)) continue;
            var s = row.Service;
            inputs.Add(new Core.Diagram.DiagramInput
            {
                ServiceId = s.ServiceId,
                Label = s.DisplayName,
                LayerNo = s.LayerNo,
                CategoryOrder = s.CategoryOrder,
                CategoryName = s.CategoryName,
                IconId = s.IconId,
                IconKey = s.IconKey,
                UnitPrice = row.RepresentativePrice ?? 0m,
                BaseUnitPrice = row.BasePrice ?? 0m,
                UnitOfMeasure = row.RepresentativeUnit,
                SkuName = row.RepresentativeSku ?? s.DefaultSku,
                MonthlyUnits = s.DefaultMonthlyUnits,
            });
        }

        // 同名の構成が残っていると保存時に確認ダイアログが出て自動操作が止まる。
        // 実行ごとに一意な名前にしておく。
        return Core.Diagram.DiagramBuilder.Build(
            $"3 層 Web アプリケーション構成 {DateTime.Now:yyyyMMdd-HHmmss}",
            inputs, region, services.DefaultCurrency,
            description: "画面確認で自動生成した構成です。");
    }

    private static void Step(string name, Func<string> action)
    {
        try
        {
            var detail = action();
            Results.Add($"OK  {name} — {detail}");
        }
        catch (Exception ex)
        {
            _fail++;
            Results.Add($"NG  {name} — {ex.Message}{Environment.NewLine}{ex.StackTrace}");
        }
    }

    /// <summary>フォームを表示し、初期処理 (Shown ハンドラー) が終わるまでメッセージを回す。</summary>
    private static void Show(Form form)
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(0, 0);
        form.TopMost = true;
        form.Show();
        form.Activate();
        Pump(20);
    }

    private static void Pump(int cycles = 12)
    {
        for (var i = 0; i < cycles; i++)
        {
            Application.DoEvents();
            Thread.Sleep(60);
        }
    }

    /// <summary>
    /// フォームの内容を PNG に保存する。
    /// 画面のコピー (CopyFromScreen) だと他のウィンドウが手前に来たときにそちらが写ってしまうため、
    /// ウィンドウ自身に描かせる PrintWindow を使う。取れなかったときだけ画面コピーに落とす。
    /// </summary>
    /// <summary>
    /// API キー未設定のときの案内画面を確認する。
    /// Google Cloud には認証不要の料金 API が無く、機能 (3) だけは
    /// 利用者のキーが要る。その導線が画面として成立していることを見る。
    /// </summary>
    private static string RunApiKeyForm(SimulatorServices services)
    {
        using var form = new ApiKeyForm(services);
        Show(form);
        Capture(form, "06b_api_key");

        var texts = form.Controls.Cast<Control>()
            .SelectMany(c => c.Controls.Cast<Control>().Append(c))
            .Select(c => c.Text ?? string.Empty)
            .ToList();
        var guide = texts.FirstOrDefault(t => t.Contains("Cloud Billing API"))
                    ?? throw new InvalidOperationException("取得手順の案内が画面に出ていません。");
        if (!guide.Contains("認証情報"))
            throw new InvalidOperationException("キーの作り方 (認証情報) が案内に含まれていません。");

        form.Close();
        Pump(3);
        return $"案内 {guide.Length:N0} 文字 / 現在: {(services.HasBillingApiKey ? "設定済み" : "未設定")}";
    }

    private static void Capture(Form form, string name)
    {
        Pump(6);

        var bounds = form.Bounds;
        var width = Math.Max(1, bounds.Width);
        var height = Math.Max(1, bounds.Height);

        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var captured = false;

        using (var g = Graphics.FromImage(bmp))
        {
            var hdc = g.GetHdc();
            try
            {
                captured = NativeMethods.PrintWindow(form.Handle, hdc, NativeMethods.PwRenderFullContent);
            }
            finally
            {
                g.ReleaseHdc(hdc);
            }
        }

        if (!captured)
        {
            using var g = Graphics.FromImage(bmp);
            g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
        }

        bmp.Save(Path.Combine(_outDir, name + ".png"), ImageFormat.Png);
    }

    private static partial class NativeMethods
    {
        /// <summary>DirectComposition で描かれた部分も含めて描かせる。</summary>
        public const uint PwRenderFullContent = 0x00000002;

        [System.Runtime.InteropServices.LibraryImport("user32.dll", SetLastError = true)]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        public static partial bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);
    }
}
