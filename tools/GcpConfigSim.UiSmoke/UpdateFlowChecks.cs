using System.Diagnostics;
using GcpConfigSim.App.Forms;
using GcpConfigSim.Core;
using GcpConfigSim.Core.GcpApi;
using GcpConfigSim.Core.Models;

namespace GcpConfigSim.UiSmoke;

/// <summary>
/// 機能 (3)(4) を実際の進捗ダイアログごと実行し、
/// 「完了する」「中断できる」「失敗を伝える」「実行中に画面が固まらない」を確認する。
///
/// これらは利用者がボタンを押したときにだけ通る経路で、
/// リポジトリ単体のテストでは検証できない。
/// </summary>
internal static class UpdateFlowChecks
{
    /// <summary>
    /// 進捗ダイアログを閉じるまで待ちつつ、UI スレッドの応答性を測る。
    /// タイマーは UI スレッドのメッセージループで動くので、
    /// 刻まれた回数が少なければ画面が固まっていたことになる。
    /// </summary>
    private sealed class UiResponsivenessProbe : IDisposable
    {
        private readonly System.Windows.Forms.Timer _timer;
        private readonly Stopwatch _sw = Stopwatch.StartNew();

        public UiResponsivenessProbe(int intervalMs = 100)
        {
            Interval = intervalMs;
            _timer = new System.Windows.Forms.Timer { Interval = intervalMs };
            _timer.Tick += (_, _) =>
            {
                Ticks++;
                var gap = _sw.ElapsedMilliseconds - LastTickAt;
                if (gap > LongestGapMs) LongestGapMs = gap;
                LastTickAt = _sw.ElapsedMilliseconds;
            };
            _timer.Start();
        }

        public int Interval { get; }
        public int Ticks { get; private set; }
        public long LastTickAt { get; private set; }
        public long LongestGapMs { get; private set; }
        public long ElapsedMs => _sw.ElapsedMilliseconds;

        public void Stop()
        {
            _timer.Stop();
            // 最後の刻みから終了までの間も、固まっていた時間として数える。
            var gap = _sw.ElapsedMilliseconds - LastTickAt;
            if (gap > LongestGapMs) LongestGapMs = gap;
        }

        public void Dispose() => _timer.Dispose();
    }

    /// <summary>(4) 公式アイコン取得を、進捗ダイアログ経由で最後まで実行する。</summary>
    public static string RunIconUpdate(SimulatorServices services)
    {
        using var probe = new UiResponsivenessProbe();

        using var dialog = new UpdateProgressForm("(4) 最新の公式アイコンを取得");
        var task = dialog.RunAsync(async (progress, ct) =>
        {
            using var client = services.CreateIconClient();
            var installer = services.CreateIconInstaller();
            var result = await installer.InstallLatestAsync(client, services.WorkRoot, progress, ct);
            return result.BuildMessage();
        });

        dialog.ShowDialog();
        probe.Stop();

        if (!task.IsCompleted) throw new InvalidOperationException("ダイアログが閉じたのに処理が終わっていません。");
        var message = task.GetAwaiter().GetResult();

        var pkg = services.Icons.GetCurrentPackage()
                  ?? throw new InvalidOperationException("アイコンパッケージが登録されていません。");
        if (pkg.IconCount < 100)
            throw new InvalidOperationException($"取り込んだアイコンが少なすぎます: {pkg.IconCount}");

        AssertResponsive(probe, "アイコン取得");
        return $"{pkg.VersionTag} / {pkg.IconCount:N0} 件 / {probe.ElapsedMs:N0} ms / " +
               $"UI 最長停止 {probe.LongestGapMs:N0} ms / {Summarize(message)}";
    }

    /// <summary>(3) サービス・価格更新を、進捗ダイアログ経由で最後まで実行する。</summary>
    public static string RunPriceUpdate(SimulatorServices services)
    {
        using var probe = new UiResponsivenessProbe();
        var region = services.DefaultRegion;

        using var dialog = new UpdateProgressForm("(3) 最新の利用料に更新");
        var task = dialog.RunAsync(async (progress, ct) =>
        {
            using var client = services.CreatePriceClient();
            if (!await client.PingAsync(ct))
                throw new InvalidOperationException("Cloud Billing API に到達できませんでした。");

            var updater = services.CreateCatalogUpdater();
            var result = await updater.UpdateAsync(
                region, services.DefaultCurrency, client, progress, services.MaxSkusPerService, ct);
            return result.BuildMessage();
        });

        dialog.ShowDialog();
        probe.Stop();

        if (!task.IsCompleted) throw new InvalidOperationException("ダイアログが閉じたのに処理が終わっていません。");
        var message = task.GetAwaiter().GetResult();

        var last = services.Logs.GetLastSuccess(UpdateTypes.Price)
                   ?? throw new InvalidOperationException("更新履歴に成功が記録されていません。");

        AssertResponsive(probe, "価格更新");
        return $"{region.RegionLabel} / {probe.ElapsedMs:N0} ms / UI 最長停止 {probe.LongestGapMs:N0} ms / " +
               $"履歴 {last:HH:mm:ss} / {Summarize(message)}";
    }

    /// <summary>処理中に [中断] を押したときに、きちんと止まって閉じることを確認する。</summary>
    public static string RunCancel(SimulatorServices services)
    {
        using var dialog = new UpdateProgressForm("中断の確認");

        var started = new TaskCompletionSource();
        var task = dialog.RunAsync(async (progress, ct) =>
        {
            started.TrySetResult();
            for (var i = 0; i < 600; i++)
            {
                ct.ThrowIfCancellationRequested();
                progress.Report(new UpdateProgress("待機", i, 600, $"{i} / 600"));
                await Task.Delay(50, ct);
            }
            return "中断されませんでした";
        });

        // 1 秒ほど走らせてから中断ボタンを押す。
        var timer = new System.Windows.Forms.Timer { Interval = 1000 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            dialog.AutomationCancel();
        };
        timer.Start();

        var sw = Stopwatch.StartNew();
        dialog.ShowDialog();
        sw.Stop();
        timer.Dispose();

        if (!task.IsCompleted) throw new InvalidOperationException("中断後もダイアログが閉じていません。");
        if (!task.IsCanceled) throw new InvalidOperationException($"中断扱いになっていません: {task.Status}");
        if (sw.ElapsedMilliseconds > 10_000)
            throw new InvalidOperationException($"中断に時間がかかりすぎています: {sw.ElapsedMilliseconds} ms");

        return $"{sw.ElapsedMilliseconds:N0} ms で中断してダイアログが閉じた";
    }

    /// <summary>処理が失敗したときに、例外が呼び出し側へ伝わることを確認する。</summary>
    public static string RunFailure()
    {
        using var dialog = new UpdateProgressForm("失敗の確認");
        var task = dialog.RunAsync((progress, ct) =>
        {
            progress.Report(new UpdateProgress("接続", 0, 0, "疎通を確認しています"));
            throw new InvalidOperationException("疎通に失敗しました（検証用の擬似エラー）");
        });

        dialog.ShowDialog();

        if (!task.IsFaulted) throw new InvalidOperationException($"失敗扱いになっていません: {task.Status}");
        var message = task.Exception!.InnerException!.Message;
        if (!message.Contains("疎通に失敗"))
            throw new InvalidOperationException($"エラー内容が伝わっていません: {message}");

        return $"例外がそのまま伝わった: {message}";
    }

    /// <summary>
    /// UI スレッドが長時間止まっていないことを確かめる。
    /// 1.5 秒を超えて刻まれなければ、利用者には固まったように見える。
    /// </summary>
    private static void AssertResponsive(UiResponsivenessProbe probe, string label)
    {
        const long limitMs = 1500;
        if (probe.LongestGapMs > limitMs)
            throw new InvalidOperationException(
                $"{label}の実行中に UI が {probe.LongestGapMs:N0} ms 応答しませんでした（上限 {limitMs} ms）。");
        if (probe.Ticks == 0)
            throw new InvalidOperationException($"{label}の実行中に UI がまったく応答しませんでした。");
    }

    private static string Summarize(string message)
    {
        var first = message.Split(Environment.NewLine)[0];
        return first.Length <= 90 ? first : first[..90] + "…";
    }
}
