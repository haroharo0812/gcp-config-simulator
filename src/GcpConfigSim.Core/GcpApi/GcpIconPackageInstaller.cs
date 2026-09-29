using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using GcpConfigSim.Core.Data;
using GcpConfigSim.Core.Models;

namespace GcpConfigSim.Core.GcpApi;

/// <summary>
/// 機能 (4)：取得した ZIP を展開し、アイコンを DB とローカルへ取り込む。
///
/// Google Cloud のアイコン ZIP は &lt;名前&gt;/&lt;名前&gt;.svg と &lt;名前&gt;/&lt;名前&gt;.png の対で入っている。
/// 構成図では SVG を使う。フォルダー名がそのままサービスの識別子になっているので、
/// これを正規化して照合キーにする。
/// </summary>
public sealed class GcpIconPackageInstaller
{
    private readonly IconRepository _icons;
    private readonly ServiceRepository _services;
    private readonly UpdateLogRepository _logs;

    public GcpIconPackageInstaller(IconRepository icons, ServiceRepository services, UpdateLogRepository logs)
    {
        _icons = icons;
        _services = services;
        _logs = logs;
    }

    /// <summary>ダウンロード → 展開 → 取り込み を通しで行う。</summary>
    public async Task<IconInstallResult> InstallLatestAsync(
        GcpIconPackageClient client,
        string workRoot,
        IProgress<UpdateProgress>? progress = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var logId = _logs.Start(UpdateTypes.Icon);
        var result = new IconInstallResult();

        try
        {
            var location = await client.FindLatestAsync(progress, ct).ConfigureAwait(false);
            if (location is null)
            {
                result.Status = UpdateStatuses.Failed;
                result.Notes.Add(
                    "公式アイコン ZIP を取得できませんでした。ネットワーク接続と設定 IconZipUrl を確認してください。");
                _logs.Finish(logId, result.Status, 0, 0, 0, result.BuildMessage());
                return result;
            }

            result.Location = location;

            var zipPath = Path.Combine(workRoot, "download", $"google-cloud-icons_{location.VersionTag}.zip");
            result.DownloadedBytes = await client.DownloadAsync(location, zipPath, progress, ct).ConfigureAwait(false);

            var extractRoot = Path.Combine(workRoot, "icons", location.VersionTag);
            var installed = Install(location, zipPath, extractRoot, progress, ct);

            result.IconCount = installed.IconCount;
            result.PackageId = installed.PackageId;
            result.AssignedServices = installed.AssignedServices;
            result.ExtractPath = extractRoot;
            result.Status = UpdateStatuses.Success;
            result.Notes.Add(
                $"{location.VersionTag} から {installed.IconCount:N0} 件のアイコンを取り込み、" +
                $"{installed.AssignedServices:N0} 件のサービスへ割り当てました。");
            result.Elapsed = sw.Elapsed;

            _logs.Finish(logId, result.Status, installed.IconCount, installed.AssignedServices, 0, result.BuildMessage());
            return result;
        }
        catch (OperationCanceledException)
        {
            result.Status = UpdateStatuses.Canceled;
            result.Elapsed = sw.Elapsed;
            result.Notes.Add("利用者の操作により中断しました。");
            _logs.Finish(logId, result.Status, 0, 0, 0, result.BuildMessage());
            throw;
        }
        catch (Exception ex)
        {
            result.Status = UpdateStatuses.Failed;
            result.Elapsed = sw.Elapsed;
            result.Notes.Add(ex.Message);
            _logs.Finish(logId, result.Status, 0, 0, 0, result.BuildMessage());
            throw;
        }
    }

    /// <summary>ダウンロード済みの ZIP を展開して取り込む。</summary>
    public (int PackageId, int IconCount, int AssignedServices) Install(
        IconPackageLocation location,
        string zipPath,
        string extractRoot,
        IProgress<UpdateProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(zipPath)) throw new FileNotFoundException("ZIP が見つかりません。", zipPath);

        if (Directory.Exists(extractRoot)) Directory.Delete(extractRoot, recursive: true);
        Directory.CreateDirectory(extractRoot);

        var hash = ComputeSha256(zipPath);
        var fileSize = new FileInfo(zipPath).Length;
        var packageId = _icons.CreatePackage(location.VersionTag, location.Url, fileSize, hash, extractRoot);

        var items = new List<IconItem>();
        using (var zip = ZipFile.OpenRead(zipPath))
        {
            var entries = zip.Entries.Where(IsTargetIcon).ToList();
            var n = 0;

            foreach (var entry in entries)
            {
                ct.ThrowIfCancellationRequested();

                var parsed = ParseEntry(entry.FullName);
                var svg = ReadEntryText(entry);
                var relative = SanitizeRelativePath(entry.FullName);
                var target = Path.Combine(extractRoot, relative);

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target, svg, new UTF8Encoding(false));

                items.Add(new IconItem
                {
                    PackageId = packageId,
                    FileName = Path.GetFileName(entry.FullName),
                    IconFolder = parsed.Folder,
                    IconNumber = null,
                    IconKey = parsed.Key,
                    IconTitle = parsed.Title,
                    SvgContent = svg,
                    FilePath = target,
                    ContentHash = ComputeSha256Text(svg),
                });

                if (++n % 25 == 0)
                    progress?.Report(new UpdateProgress("展開", n, entries.Count, $"{n} / {entries.Count} 件"));
            }

            progress?.Report(new UpdateProgress("展開", entries.Count, entries.Count, "完了"));
        }

        var inserted = _icons.BulkInsertIcons(packageId, items);
        _icons.SetCurrent(packageId);
        var assigned = _services.AssignIconsByKey(packageId);

        return (packageId, inserted, assigned);
    }

    /// <summary>構成図に使う SVG だけを選ぶ。PNG は同じ絵柄なので取り込まない。</summary>
    internal static bool IsTargetIcon(ZipArchiveEntry entry) =>
        entry.Length > 0 &&
        entry.FullName.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) &&
        !entry.FullName.StartsWith("__MACOSX", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// ZIP エントリ名から分類・表示名・照合キーを取り出す。
    /// 例: compute_engine/compute_engine.svg → キー compute-engine / 表示名 Compute Engine
    /// </summary>
    public static (string? Folder, string Key, string Title) ParseEntry(string entryPath)
    {
        var parts = entryPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var fileName = parts[^1];
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var folder = parts.Length >= 2 ? parts[^2] : null;

        var title = string.Join(' ',
            stem.Replace('_', ' ').Replace('-', ' ')
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.Length <= 3 && w.All(char.IsLetter)
                    ? w.ToUpperInvariant()
                    : char.ToUpperInvariant(w[0]) + w[1..]));

        if (title.Length == 0) title = stem;

        return (folder, NormalizeKey(stem), title);
    }

    /// <summary>
    /// 照合キーを作る。m_service.icon_key と同じ規則で正規化する
    /// (小文字・英数字以外は 1 個のハイフン)。
    /// </summary>
    public static string NormalizeKey(string name)
    {
        var sb = new StringBuilder(name.Length);
        var lastDash = false;
        foreach (var ch in name.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch) && ch < 128)
            {
                sb.Append(ch);
                lastDash = false;
            }
            else if (!lastDash && sb.Length > 0)
            {
                sb.Append('-');
                lastDash = true;
            }
        }
        return sb.ToString().Trim('-');
    }

    /// <summary>ZIP エントリのパスから、展開先の外へ出る要素を取り除く。</summary>
    internal static string SanitizeRelativePath(string entryPath)
    {
        var parts = entryPath
            .Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(p => p != "." && p != "..")
            .Select(p => string.Concat(p.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)))
            .ToArray();

        return parts.Length == 0 ? "icon.svg" : Path.Combine(parts);
    }

    private static string ReadEntryText(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        using var r = new StreamReader(s, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return r.ReadToEnd();
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static string ComputeSha256Text(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}

/// <summary>アイコン取り込みの結果。</summary>
public sealed class IconInstallResult
{
    public string Status { get; set; } = UpdateStatuses.Success;
    public IconPackageLocation? Location { get; set; }
    public int PackageId { get; set; }
    public int IconCount { get; set; }
    public int AssignedServices { get; set; }
    public long DownloadedBytes { get; set; }
    public string? ExtractPath { get; set; }
    public TimeSpan Elapsed { get; set; }
    public List<string> Notes { get; } = new();

    public string BuildMessage()
    {
        var head = Location is null
            ? "アイコンパッケージ未取得"
            : $"{Location.VersionTag} / {DownloadedBytes / 1024.0 / 1024.0:N2} MB / {IconCount:N0} 件 / " +
              $"所要 {Elapsed.TotalSeconds:N1} 秒";
        return Notes.Count == 0 ? head : head + Environment.NewLine + string.Join(Environment.NewLine, Notes);
    }
}
