using System.Diagnostics;
using GcpConfigSim.Core;
using GcpConfigSim.Core.GcpApi;
using GcpConfigSim.Core.Data;
using GcpConfigSim.Core.Diagram;
using GcpConfigSim.Core.Models;
using GcpConfigSim.Core.Rendering;

namespace GcpConfigSim.Verify;

/// <summary>
/// ローカル環境での通し検証。UI を起動せずに Core の機能 (3)(4)(5)(6) を実行し、
/// 結果を標準出力と build/ 配下の成果物で確認できるようにする。
/// </summary>
internal static class Program
{
    private static int _pass;
    private static int _fail;
    private static int _skip;

    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        var conn = Environment.GetEnvironmentVariable("ACS_CONNSTR")
                   ?? @"Server=.\SQLEXPRESS;Database=GcpConfigSimDb;Integrated Security=true;TrustServerCertificate=true;";
        var outDir = args.FirstOrDefault() ?? Path.Combine(AppContext.BaseDirectory, "verify-out");
        Directory.CreateDirectory(outDir);

        // 工程の指定: icons / prices / app (一覧・詳細・構成図・保存)。
        // 何も指定しなければすべて実行する。
        var steps = args.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var all = steps.Count == 0;
        var runApp = all || steps.Contains("app");

        var svc = new SimulatorServices(conn, Path.Combine(outDir, "work"));

        Console.WriteLine("=== Google Cloud 構成シミュレーター 通し検証 ===");
        Console.WriteLine($"接続先 : {conn}");
        Console.WriteLine($"出力先 : {outDir}");
        Console.WriteLine();

        Check("DB 接続", () =>
        {
            if (!svc.Factory.TryConnect(out var msg)) throw new InvalidOperationException(msg);
            return msg;
        });

        Check("マスター読込", () =>
        {
            var cats = svc.Master.GetCategories();
            var regions = svc.Master.GetRegions();
            if (cats.Count < 10) throw new InvalidOperationException($"カテゴリが少なすぎます: {cats.Count}");
            if (regions.Count < 5) throw new InvalidOperationException($"リージョンが少なすぎます: {regions.Count}");
            return $"カテゴリ {cats.Count} 件 / リージョン {regions.Count} 件";
        });

        if (all || steps.Contains("icons"))
            await CheckAsync("(4) 公式アイコン取得", () => DownloadIconsAsync(svc));

        if (all || steps.Contains("prices"))
        {
            // Google Cloud の料金 API は API キーを要求する。未設定なら他工程だけ通す。
            if (svc.HasBillingApiKey)
                await CheckAsync("(3) サービス・価格更新", () => UpdatePricesAsync(svc));
            else
                Skip("(3) サービス・価格更新",
                    "Cloud Billing API の API キーが未設定です (m_app_setting.BillingApiKey)。");
        }

        if (runApp)
        {
            RunAppChecks(svc, outDir);
        }

        Check("更新履歴", () =>
        {
            var logs = svc.Logs.GetRecent(20);
            return logs.Count == 0 ? "履歴なし" : $"{logs.Count} 件 / 最新 {logs[0].UpdateType}:{logs[0].Status}";
        });

        Console.WriteLine();
        Console.WriteLine($"=== 合格 {_pass} / 失敗 {_fail}" + (_skip > 0 ? $" / 見送り {_skip}" : "") + " ===");
        return _fail == 0 ? 0 : 1;
    }

    /// <summary>一覧・詳細・構成図・保存・書き出しの確認。DB へ構成を 1 件保存する。</summary>
    private static void RunAppChecks(SimulatorServices svc, string outDir)
    {
        Check("(1) サービス一覧", () =>
        {
            var region = svc.DefaultRegion;
            var rows = svc.Services.GetCatalog(new ServiceQuery
            {
                RegionId = region.RegionId,
                CurrencyCode = svc.DefaultCurrency,
            });
            var priced = rows.Count(r => r.RepresentativePrice is not null);
            if (rows.Count == 0) throw new InvalidOperationException("一覧が空です。");
            return $"{rows.Count} 件 (うち価格あり {priced} 件)";
        });

        Check("(2) サービス詳細", () =>
        {
            var region = svc.DefaultRegion;
            var target = svc.Services.GetCatalog(new ServiceQuery
            {
                RegionId = region.RegionId,
                CurrencyCode = svc.DefaultCurrency,
                Keyword = "Compute Engine",
            }).FirstOrDefault() ?? throw new InvalidOperationException("Compute Engine が見つかりません。");

            var detail = svc.Services.GetById(target.Service.ServiceId)
                         ?? throw new InvalidOperationException("詳細が取得できません。");
            var prices = svc.Services.GetPrices(detail.ServiceId, region.RegionId, svc.DefaultCurrency);
            if (string.IsNullOrWhiteSpace(detail.Summary)) throw new InvalidOperationException("機能概要が空です。");
            return $"{detail.DisplayName} / 概要 {detail.Summary!.Length} 文字 / 価格 {prices.Count} 件";
        });

        Architecture? built = null;
        Check("(5) 構成図の自動生成", () =>
        {
            built = BuildSampleArchitecture(svc);
            if (built.Nodes.Count == 0) throw new InvalidOperationException("ノードがありません。");
            if (built.Edges.Count == 0) throw new InvalidOperationException("接続線がありません。");
            var overlap = CountOverlaps(built);
            if (overlap > 0) throw new InvalidOperationException($"ノードが {overlap} 箇所重なっています。");
            return $"ノード {built.Nodes.Count} / 線 {built.Edges.Count} / " +
                   $"{built.CanvasWidth}x{built.CanvasHeight} / 月額 {built.MonthlyTotal:N0} {built.CurrencyCode}";
        });

        Check("(6) 構成の保存と再読込", () =>
        {
            var arch = built ?? throw new InvalidOperationException("構成が未生成です。");
            arch.ArchitectureName = "検証用 3 層 Web 構成";
            var id = svc.Architectures.Save(arch);
            var loaded = svc.Architectures.Load(id) ?? throw new InvalidOperationException("再読込に失敗しました。");
            if (loaded.Nodes.Count != arch.Nodes.Count)
                throw new InvalidOperationException($"ノード数が一致しません: {loaded.Nodes.Count} != {arch.Nodes.Count}");
            if (loaded.Edges.Count != arch.Edges.Count)
                throw new InvalidOperationException($"線の数が一致しません: {loaded.Edges.Count} != {arch.Edges.Count}");
            if (Math.Abs(loaded.MonthlyTotal - arch.MonthlyTotal) > 0.01m)
                throw new InvalidOperationException("月額合計が一致しません。");
            return $"architecture_id={id} で保存・再読込に成功";
        });

        Check("(6) PNG / SVG 書き出し", () =>
        {
            var arch = built!;
            svc.IconSource.Preload(arch.Nodes.Where(n => n.IconId is not null).Select(n => n.IconId!.Value));

            var png = Path.Combine(outDir, "diagram.png");
            var svgPath = Path.Combine(outDir, "diagram.svg");
            var emfPath = Path.Combine(outDir, "diagram.emf");
            var sw = Stopwatch.StartNew();
            var pngSize = DiagramRenderer.SavePng(arch, svc.IconSource, png, scale: 2.0);
            var svgSize = DiagramRenderer.SaveSvg(arch, svc.IconSource, svgPath);
            var emfSize = DiagramRenderer.SaveEmf(arch, svc.IconSource, emfPath);
            sw.Stop();

            if (pngSize < 10_000) throw new InvalidOperationException($"PNG が小さすぎます: {pngSize} バイト");
            if (svgSize < 5_000) throw new InvalidOperationException($"SVG が小さすぎます: {svgSize} バイト");
            if (emfSize < 5_000) throw new InvalidOperationException($"EMF が小さすぎます: {emfSize} バイト");

            using var bmp = new System.Drawing.Bitmap(png);
            if (bmp.Width < arch.CanvasWidth) throw new InvalidOperationException("PNG の解像度が不足しています。");

            return $"PNG {pngSize / 1024.0:N0} KB ({bmp.Width}x{bmp.Height}) / SVG {svgSize / 1024.0:N0} KB / " +
                   $"EMF {emfSize / 1024.0:N0} KB / {sw.ElapsedMilliseconds} ms";
        });

    }

    private static async Task<string> DownloadIconsAsync(SimulatorServices svc)
    {
        using var client = svc.CreateIconClient();
        var installer = svc.CreateIconInstaller();
        var progress = new Progress<UpdateProgress>(p =>
        {
            if (p.Phase == "ダウンロード" && p.Percent % 25 != 0) return;
            Console.WriteLine($"      [{p.Phase}] {p.Detail}");
        });

        var result = await installer.InstallLatestAsync(client, svc.WorkRoot, progress);

        if (result.Status != UpdateStatuses.Success)
            throw new InvalidOperationException(result.BuildMessage());
        if (result.IconCount < 100)
            throw new InvalidOperationException($"アイコン件数が少なすぎます: {result.IconCount}");

        return $"{result.Location!.VersionTag} / {result.IconCount} 件 / {result.AssignedServices} サービスへ割当";
    }

    private static async Task<string> UpdatePricesAsync(SimulatorServices svc)
    {
        using var client = svc.CreatePriceClient();
        client.EnsureApiKey();
        if (!await client.PingAsync()) throw new InvalidOperationException("Cloud Billing API に到達できません。");

        var updater = svc.CreateCatalogUpdater();
        var region = svc.DefaultRegion;
        var progress = new Progress<UpdateProgress>(p => Console.WriteLine($"      [{p.Phase}] {p.Detail}"));

        var result = await updater.UpdateAsync(region, svc.DefaultCurrency, client, progress);
        if (result.Status == UpdateStatuses.Failed) throw new InvalidOperationException(result.BuildMessage());

        return result.BuildMessage().Replace(Environment.NewLine, " / ");
    }

    /// <summary>典型的な 3 層 Web 構成を組み、各段が埋まる状態を作る。</summary>
    private static Architecture BuildSampleArchitecture(SimulatorServices svc)
    {
        var region = svc.DefaultRegion;
        var rows = svc.Services.GetCatalog(new ServiceQuery
        {
            RegionId = region.RegionId,
            CurrencyCode = svc.DefaultCurrency,
        }).ToDictionary(r => r.Service.ServiceCode, StringComparer.OrdinalIgnoreCase);

        var codes = new[]
        {
            "cloud-cdn", "cloud-dns",
            "vpc", "cloud-load-balancing", "cloud-armor",
            "cloud-run", "gke", "cloud-functions",
            "cloud-sql", "cloud-storage", "memorystore",
            "api-gateway", "pubsub", "vertex-ai",
            "iam", "kms",
            "cloud-monitoring", "cloud-logging",
        };

        var inputs = new List<DiagramInput>();
        foreach (var code in codes)
        {
            if (!rows.TryGetValue(code, out var row)) continue;
            var s = row.Service;
            inputs.Add(new DiagramInput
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
                Quantity = 1m,
                MonthlyUnits = s.DefaultMonthlyUnits,
            });
        }

        return DiagramBuilder.Build(
            "検証用 3 層 Web 構成", inputs, region, svc.DefaultCurrency,
            description: "通し検証で自動生成した構成です。");
    }

    private static int CountOverlaps(Architecture arch)
    {
        var n = arch.Nodes;
        var count = 0;
        for (var i = 0; i < n.Count; i++)
            for (var j = i + 1; j < n.Count; j++)
                if (n[i].PosX < n[j].Right && n[j].PosX < n[i].Right &&
                    n[i].PosY < n[j].Bottom && n[j].PosY < n[i].Bottom)
                    count++;
        return count;
    }

    /// <summary>前提が整わない工程を、失敗にせず見送りとして記録する。</summary>
    private static void Skip(string name, string reason)
    {
        _skip++;
        Console.WriteLine($"  [SKIP] {name}");
        Console.WriteLine($"      {reason}");
    }

    private static void Check(string name, Func<string> action)
    {
        Console.Write($"  {name} ... ");
        try
        {
            var detail = action();
            _pass++;
            Console.WriteLine($"OK   {detail}");
        }
        catch (Exception ex)
        {
            _fail++;
            Console.WriteLine($"NG   {ex.Message}");
        }
    }

    private static async Task CheckAsync(string name, Func<Task<string>> action)
    {
        Console.WriteLine($"  {name} ...");
        try
        {
            var detail = await action();
            _pass++;
            Console.WriteLine($"    OK   {detail}");
        }
        catch (Exception ex)
        {
            _fail++;
            Console.WriteLine($"    NG   {ex.Message}");
        }
    }
}
