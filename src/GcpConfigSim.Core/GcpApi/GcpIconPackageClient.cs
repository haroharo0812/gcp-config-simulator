namespace GcpConfigSim.Core.GcpApi;

/// <summary>公式アイコン ZIP の所在。</summary>
public sealed record IconPackageLocation(string VersionTag, string Url, long ContentLength)
{
    public override string ToString() => $"{VersionTag} ({ContentLength / 1024.0 / 1024.0:N2} MB)";
}

/// <summary>
/// 機能 (4)：Google Cloud の公式アイコン ZIP を取得する。
///
/// 配布先は固定 URL で、版数やハッシュが URL に入らない。
/// このため版は「取得日」で表す。内容が変わったかは ZIP のハッシュで判定できる。
/// </summary>
public sealed class GcpIconPackageClient : IDisposable
{
    public const string DefaultZipUrl = "https://cloud.google.com/static/icons/files/google-cloud-icons.zip";

    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public GcpIconPackageClient(string? zipUrl = null, HttpClient? http = null)
    {
        ZipUrl = string.IsNullOrWhiteSpace(zipUrl) ? DefaultZipUrl : zipUrl!;
        _ownsClient = http is null;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
    }

    public string ZipUrl { get; }

    /// <summary>配布物の所在と大きさを確かめる。取得できなければ null。</summary>
    public async Task<IconPackageLocation?> FindLatestAsync(
        IProgress<UpdateProgress>? progress = null,
        CancellationToken ct = default)
    {
        progress?.Report(new UpdateProgress("配布物の確認", 0, 0, ZipUrl));

        using var req = new HttpRequestMessage(HttpMethod.Get, ZipUrl);
        req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);

        using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
                                   .ConfigureAwait(false);
        if (res.StatusCode is not (System.Net.HttpStatusCode.OK or System.Net.HttpStatusCode.PartialContent))
            return null;

        var size = res.Content.Headers.ContentRange?.Length ?? res.Content.Headers.ContentLength ?? 0;

        // 版数が URL に無いので、配布物の更新日時があればそれを、無ければ取得日を版とする。
        var stamp = res.Content.Headers.LastModified ?? res.Headers.Date ?? DateTimeOffset.Now;
        return new IconPackageLocation(stamp.ToString("yyyyMMdd"), ZipUrl, size);
    }

    /// <summary>ZIP をローカルへ保存する。</summary>
    public async Task<long> DownloadAsync(
        IconPackageLocation location,
        string destinationPath,
        IProgress<UpdateProgress>? progress = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);

        using var res = await _http.GetAsync(location.Url, HttpCompletionOption.ResponseHeadersRead, ct)
                                   .ConfigureAwait(false);
        res.EnsureSuccessStatusCode();

        var total = res.Content.Headers.ContentLength ?? location.ContentLength;
        await using var src = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var dst = File.Create(destinationPath);

        var buffer = new byte[81920];
        long written = 0;
        var lastReport = 0L;
        int read;

        while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            written += read;

            if (written - lastReport >= 256 * 1024)
            {
                lastReport = written;
                progress?.Report(new UpdateProgress("ダウンロード", (int)(written / 1024), (int)(total / 1024),
                    $"{written / 1024.0 / 1024.0:N1} MB / {total / 1024.0 / 1024.0:N1} MB"));
            }
        }

        progress?.Report(new UpdateProgress("ダウンロード", (int)(written / 1024), (int)(total / 1024), "完了"));
        return written;
    }

    public void Dispose()
    {
        if (_ownsClient) _http.Dispose();
    }
}
