using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace GcpConfigSim.Core.GcpApi;

/// <summary>
/// Cloud Billing Catalog API のクライアント。
///
/// Azure / AWS と違い、Google Cloud には認証なしで使える料金 API が無い。
/// 公開されている一般公開カタログ (services / skus) も API キーを要求するため、
/// 利用者が無料の API キーを用意して設定する必要がある。
/// キーが未設定のときは <see cref="GcpApiKeyMissingException"/> を投げ、
/// 画面側で取得手順を案内する。
/// </summary>
public sealed class GcpBillingClient : IDisposable
{
    public const string DefaultBaseUrl = "https://cloudbilling.googleapis.com/v1";

    /// <summary>1 回の問い合わせで取る件数。API の上限は 5000。</summary>
    public const int PageSize = 500;

    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public GcpBillingClient(string? baseUrl = null, string? apiKey = null, HttpClient? http = null)
    {
        BaseUrl = (string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl!).TrimEnd('/');
        ApiKey = apiKey?.Trim() ?? string.Empty;
        _ownsClient = http is null;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
    }

    public string BaseUrl { get; }
    public string ApiKey { get; }

    public bool HasApiKey => ApiKey.Length > 0;

    /// <summary>キーが無ければここで止める。呼び出し側は例外の本文をそのまま表示できる。</summary>
    public void EnsureApiKey()
    {
        if (!HasApiKey) throw new GcpApiKeyMissingException();
    }

    /// <summary>キーが有効かを 1 件だけ取得して確かめる。</summary>
    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        if (!HasApiKey) return false;
        try
        {
            using var res = await _http.GetAsync(BuildUrl("/services", ("pageSize", "1")), ct)
                                       .ConfigureAwait(false);
            return res.StatusCode == HttpStatusCode.OK;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>課金対象サービスの一覧を取る。</summary>
    public async Task<List<GcpBillingService>> GetServicesAsync(
        IProgress<UpdateProgress>? progress = null,
        CancellationToken ct = default)
    {
        EnsureApiKey();

        var all = new List<GcpBillingService>();
        string? token = null;
        var page = 0;

        do
        {
            ct.ThrowIfCancellationRequested();

            var url = token is null
                ? BuildUrl("/services", ("pageSize", PageSize.ToString()))
                : BuildUrl("/services", ("pageSize", PageSize.ToString()), ("pageToken", token));

            var res = await GetJsonAsync<GcpServiceListResponse>(url, ct).ConfigureAwait(false);
            all.AddRange(res.Services);
            token = res.NextPageToken;

            progress?.Report(new UpdateProgress("サービス一覧", ++page, 0, $"累計 {all.Count:N0} 件"));
        }
        while (!string.IsNullOrEmpty(token));

        return all;
    }

    /// <summary>1 サービスの SKU を列挙する。</summary>
    public async IAsyncEnumerable<GcpPriceRow> EnumerateSkusAsync(
        GcpSkuQuery query,
        IProgress<UpdateProgress>? progress = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        EnsureApiKey();

        string? token = null;
        var emitted = 0;

        do
        {
            ct.ThrowIfCancellationRequested();

            var parameters = new List<(string, string)>
            {
                ("pageSize", PageSize.ToString()),
                ("currencyCode", query.CurrencyCode),
            };
            if (token is not null) parameters.Add(("pageToken", token));

            var url = BuildUrl($"/services/{query.ServiceId}/skus", parameters.ToArray());

            GcpSkuListResponse res;
            try
            {
                res = await GetJsonAsync<GcpSkuListResponse>(url, ct).ConfigureAwait(false);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                yield break;   // そのサービスにカタログが無い
            }

            foreach (var sku in res.Skus)
            {
                foreach (var row in Flatten(sku, query))
                {
                    yield return row;

                    if (++emitted % 500 == 0)
                        progress?.Report(new UpdateProgress(
                            "取得", emitted, query.MaxSkus, $"{query.ServiceId} — {emitted:N0} 件"));

                    if (query.MaxSkus > 0 && emitted >= query.MaxSkus) yield break;
                }
            }

            token = res.NextPageToken;
        }
        while (!string.IsNullOrEmpty(token));
    }

    /// <summary>
    /// SKU を価格行に開く。
    /// 段階料金は最初の区分 (startUsageAmount が最小のもの) を代表として採る。
    /// </summary>
    internal static IEnumerable<GcpPriceRow> Flatten(GcpSku sku, GcpSkuQuery query)
    {
        var usageType = sku.Category?.UsageType ?? "OnDemand";
        if (!query.IncludeCommitments &&
            !string.Equals(usageType, "OnDemand", StringComparison.OrdinalIgnoreCase))
            yield break;

        var isGlobal = sku.ServiceRegions.Count == 0 ||
                       sku.ServiceRegions.Any(r => string.Equals(r, "global", StringComparison.OrdinalIgnoreCase));

        var matchesRegion = string.IsNullOrEmpty(query.RegionCode) ||
                            sku.ServiceRegions.Contains(query.RegionCode, StringComparer.OrdinalIgnoreCase);

        if (!isGlobal && !matchesRegion) yield break;

        var pricing = sku.PricingInfo
            .OrderByDescending(p => p.EffectiveTime ?? DateTime.MinValue)
            .FirstOrDefault();
        var expression = pricing?.PricingExpression;
        if (expression is null) yield break;

        var rate = expression.TieredRates
            .OrderBy(r => r.StartUsageAmount)
            .FirstOrDefault(r => r.UnitPrice is not null);
        if (rate?.UnitPrice is null) yield break;

        yield return new GcpPriceRow
        {
            ServiceId = query.ServiceId,
            ServiceDisplayName = sku.Category?.ServiceDisplayName ?? string.Empty,
            SkuId = sku.SkuId,
            Description = sku.Description,
            ResourceFamily = sku.Category?.ResourceFamily,
            ResourceGroup = sku.Category?.ResourceGroup,
            UsageType = usageType,
            UsageUnit = expression.UsageUnit,
            UsageUnitDescription = expression.UsageUnitDescription,
            UnitPrice = rate.UnitPrice.ToDecimal(),
            CurrencyCode = rate.UnitPrice.CurrencyCode,
            StartUsageAmount = (decimal)rate.StartUsageAmount,
            RegionCode = isGlobal && !matchesRegion ? "global" : query.RegionCode,
            EffectiveTime = pricing?.EffectiveTime,
        };
    }

    internal string BuildUrl(string path, params (string Key, string Value)[] parameters)
    {
        var query = parameters
            .Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}")
            .ToList();
        query.Add($"key={Uri.EscapeDataString(ApiKey)}");
        return $"{BaseUrl}{path}?{string.Join("&", query)}";
    }

    private async Task<T> GetJsonAsync<T>(string url, CancellationToken ct) where T : new()
    {
        using var res = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct)
                                   .ConfigureAwait(false);

        if (!res.IsSuccessStatusCode)
        {
            var body = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var hint = res.StatusCode switch
            {
                HttpStatusCode.Forbidden =>
                    " API キーが無効か、Cloud Billing API が有効化されていない可能性があります。",
                HttpStatusCode.TooManyRequests =>
                    " 呼び出しの上限に達しました。しばらく待ってから再実行してください。",
                _ => string.Empty,
            };
            throw new HttpRequestException(
                $"Cloud Billing API がエラーを返しました ({(int)res.StatusCode} {res.ReasonPhrase})。{hint}" +
                Environment.NewLine + Trim(body),
                inner: null, statusCode: res.StatusCode);
        }

        await using var stream = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, ct).ConfigureAwait(false)
               ?? new T();
    }

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
    };

    private static string Trim(string s) => s.Length <= 400 ? s : s[..400] + "...";

    public void Dispose()
    {
        if (_ownsClient) _http.Dispose();
    }
}
