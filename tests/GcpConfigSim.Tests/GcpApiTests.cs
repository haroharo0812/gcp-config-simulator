using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using GcpConfigSim.Core.GcpApi;

namespace GcpConfigSim.Tests;

/// <summary>
/// 機能 (3)(4) の外部データ取り扱いの検証。
/// 通信は差し替えたハンドラーで行い、実際の Google Cloud へは接続しない。
/// </summary>
public class GcpBillingClientTests
{
    [Fact]
    public void BuildUrl_APIキーと問い合わせ条件を付ける()
    {
        using var client = new GcpBillingClient(apiKey: "test-key-123");
        var url = client.BuildUrl("/services", ("pageSize", "500"));

        Assert.StartsWith("https://cloudbilling.googleapis.com/v1/services?", url);
        Assert.Contains("pageSize=500", url);
        Assert.Contains("key=test-key-123", url);
    }

    [Fact]
    public void BuildUrl_エンドポイントの末尾スラッシュを重ねない()
    {
        using var client = new GcpBillingClient("https://example.test/v1/", "k");
        Assert.Equal("https://example.test/v1/services?key=k", client.BuildUrl("/services"));
    }

    [Fact]
    public void BuildUrl_キーと値をURLエスケープする()
    {
        using var client = new GcpBillingClient(apiKey: "a b+c/d");
        var url = client.BuildUrl("/services", ("currencyCode", "JPY"));

        Assert.Contains("key=a%20b%2Bc%2Fd", url);
        Assert.DoesNotContain("key=a b+c/d", url);
    }

    [Fact]
    public void EnsureApiKey_未設定なら取得手順を添えて止める()
    {
        using var client = new GcpBillingClient();

        Assert.False(client.HasApiKey);
        var ex = Assert.Throws<GcpApiKeyMissingException>(() => client.EnsureApiKey());

        // 画面はこの本文をそのまま出すので、手順が入っていることを確かめる。
        Assert.Contains("Cloud Billing API", ex.Message);
        Assert.Contains("認証情報", ex.Message);
        Assert.Contains("一覧・詳細・構成図", ex.Message);
    }

    [Fact]
    public void EnsureApiKey_空白だけのキーは未設定として扱う()
    {
        using var client = new GcpBillingClient(apiKey: "   ");
        Assert.False(client.HasApiKey);
        Assert.Throws<GcpApiKeyMissingException>(() => client.EnsureApiKey());
    }

    [Fact]
    public async Task PingAsync_キーが無ければ通信せずfalseを返す()
    {
        var handler = new StubHandler();
        using var http = new HttpClient(handler);
        using var client = new GcpBillingClient(http: http);

        Assert.False(await client.PingAsync());
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task GetServicesAsync_nextPageTokenを辿って全件集める()
    {
        var page1 = JsonSerializer.Serialize(new
        {
            services = new[]
            {
                new { name = "services/6F81-5844-456A", serviceId = "6F81-5844-456A", displayName = "Compute Engine" },
                new { name = "services/95FF-2EF5-5EA1", serviceId = "95FF-2EF5-5EA1", displayName = "Cloud Storage" },
            },
            nextPageToken = "TOKEN-2",
        });
        var page2 = JsonSerializer.Serialize(new
        {
            services = new[]
            {
                new { name = "services/24E6-581D-38E5", serviceId = "24E6-581D-38E5", displayName = "BigQuery" },
            },
            nextPageToken = "",
        });

        var handler = new StubHandler(page1, page2);
        using var http = new HttpClient(handler);
        using var client = new GcpBillingClient(apiKey: "k", http: http);

        var services = await client.GetServicesAsync();

        Assert.Equal(3, services.Count);
        Assert.Equal("Compute Engine", services[0].DisplayName);
        Assert.Equal("BigQuery", services[2].DisplayName);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("pageToken=TOKEN-2", handler.Requests[1]);
    }

    [Fact]
    public async Task GetServicesAsync_403なら有効化の案内を添えて投げる()
    {
        var handler = new StubHandler { Status = HttpStatusCode.Forbidden, Body = "{}" };
        using var http = new HttpClient(handler);
        using var client = new GcpBillingClient(apiKey: "bad", http: http);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetServicesAsync());
        Assert.Equal(HttpStatusCode.Forbidden, ex.StatusCode);
        Assert.Contains("有効化", ex.Message);
    }

    [Fact]
    public async Task EnumerateSkusAsync_SKUを価格行に開く()
    {
        var body = JsonSerializer.Serialize(new
        {
            skus = new[]
            {
                new
                {
                    skuId = "2E27-4F75-95CD",
                    description = "N1 Predefined Instance Core running in Tokyo",
                    category = new
                    {
                        serviceDisplayName = "Compute Engine",
                        resourceFamily = "Compute",
                        resourceGroup = "N1Standard",
                        usageType = "OnDemand",
                    },
                    serviceRegions = new[] { "asia-northeast1" },
                    pricingInfo = new[]
                    {
                        new
                        {
                            effectiveTime = "2026-09-01T00:00:00Z",
                            pricingExpression = new
                            {
                                usageUnit = "h",
                                usageUnitDescription = "hour",
                                tieredRates = new[]
                                {
                                    new { startUsageAmount = 0.0, unitPrice = new { currencyCode = "JPY", units = "7", nanos = 250_000_000 } },
                                },
                            },
                        },
                    },
                },
            },
            nextPageToken = "",
        });

        var handler = new StubHandler(body);
        using var http = new HttpClient(handler);
        using var client = new GcpBillingClient(apiKey: "k", http: http);

        var rows = new List<GcpPriceRow>();
        await foreach (var row in client.EnumerateSkusAsync(new GcpSkuQuery
        {
            ServiceId = "6F81-5844-456A",
            CurrencyCode = "JPY",
            RegionCode = "asia-northeast1",
        }))
        {
            rows.Add(row);
        }

        var r = Assert.Single(rows);
        Assert.Equal("2E27-4F75-95CD", r.SkuId);
        Assert.Equal("N1Standard", r.DisplaySku);
        Assert.Equal("hour", r.UsageUnitDescription);
        Assert.Equal(7.25m, r.UnitPrice);
        Assert.Equal("JPY", r.CurrencyCode);
        Assert.Equal("asia-northeast1", r.RegionCode);
        Assert.Contains("currencyCode=JPY", handler.Requests[0]);
        Assert.Contains("/services/6F81-5844-456A/skus", handler.Requests[0]);
    }

    [Fact]
    public async Task EnumerateSkusAsync_404はカタログ無しとして静かに終わる()
    {
        var handler = new StubHandler { Status = HttpStatusCode.NotFound, Body = "{}" };
        using var http = new HttpClient(handler);
        using var client = new GcpBillingClient(apiKey: "k", http: http);

        var count = 0;
        await foreach (var _ in client.EnumerateSkusAsync(new GcpSkuQuery { ServiceId = "X" })) count++;

        Assert.Equal(0, count);
    }

    [Fact]
    public async Task EnumerateSkusAsync_上限に達したら打ち切る()
    {
        var skus = Enumerable.Range(0, 10).Select(i => new
        {
            skuId = $"SKU-{i:D3}",
            description = $"item {i}",
            category = new { serviceDisplayName = "Cloud Storage", resourceFamily = "Storage", resourceGroup = "RegionalStorage", usageType = "OnDemand" },
            serviceRegions = new[] { "asia-northeast1" },
            pricingInfo = new[]
            {
                new
                {
                    effectiveTime = "2026-09-01T00:00:00Z",
                    pricingExpression = new
                    {
                        usageUnit = "GiBy.mo",
                        usageUnitDescription = "gibibyte month",
                        tieredRates = new[] { new { startUsageAmount = 0.0, unitPrice = new { currencyCode = "JPY", units = "3", nanos = 0 } } },
                    },
                },
            },
        }).ToArray();

        var handler = new StubHandler(JsonSerializer.Serialize(new { skus, nextPageToken = "" }));
        using var http = new HttpClient(handler);
        using var client = new GcpBillingClient(apiKey: "k", http: http);

        var count = 0;
        await foreach (var _ in client.EnumerateSkusAsync(new GcpSkuQuery
        {
            ServiceId = "S", CurrencyCode = "JPY", RegionCode = "asia-northeast1", MaxSkus = 4,
        }))
        {
            count++;
        }

        Assert.Equal(4, count);
    }

    /// <summary>応答を並べて返すだけのハンドラー。要求 URL を記録する。</summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Queue<string> _bodies;

        public StubHandler(params string[] bodies) => _bodies = new Queue<string>(bodies);

        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        public string? Body { get; init; }
        public List<string> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!.ToString());
            var body = Body ?? (_bodies.Count > 0 ? _bodies.Dequeue() : "{}");
            return Task.FromResult(new HttpResponseMessage(Status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }
}

/// <summary>SKU から価格行への変換規則の検証。</summary>
public class GcpSkuFlattenTests
{
    private static GcpSku Sku(
        string usageType = "OnDemand",
        string[]? regions = null,
        params (double Start, decimal Price)[] tiers)
    {
        var rates = (tiers.Length == 0 ? new[] { (Start: 0.0, Price: 1m) } : tiers)
            .Select(t => new GcpTieredRate
            {
                StartUsageAmount = t.Start,
                UnitPrice = new GcpMoney
                {
                    CurrencyCode = "JPY",
                    Units = ((long)decimal.Truncate(t.Price)).ToString(),
                    Nanos = (long)((t.Price - decimal.Truncate(t.Price)) * 1_000_000_000m),
                },
            })
            .ToList();

        return new GcpSku
        {
            SkuId = "TEST-SKU",
            Description = "test sku",
            ServiceRegions = (regions ?? new[] { "asia-northeast1" }).ToList(),
            Category = new GcpSkuCategory
            {
                ServiceDisplayName = "Compute Engine",
                ResourceFamily = "Compute",
                ResourceGroup = "N1Standard",
                UsageType = usageType,
            },
            PricingInfo = new List<GcpPricingInfo>
            {
                new()
                {
                    EffectiveTime = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
                    PricingExpression = new GcpPricingExpression
                    {
                        UsageUnit = "h",
                        UsageUnitDescription = "hour",
                        TieredRates = rates,
                    },
                },
            },
        };
    }

    private static readonly GcpSkuQuery TokyoJpy = new()
    {
        ServiceId = "S", CurrencyCode = "JPY", RegionCode = "asia-northeast1",
    };

    [Fact]
    public void 段階料金は最小の区分を代表にする()
    {
        var rows = GcpBillingClient.Flatten(
            Sku(tiers: new[] { (1024.0, 5m), (0.0, 8m), (10240.0, 3m) }), TokyoJpy).ToList();

        var row = Assert.Single(rows);
        Assert.Equal(8m, row.UnitPrice);
        Assert.Equal(0m, row.StartUsageAmount);
    }

    [Fact]
    public void 確約利用の価格は既定では取り込まない()
    {
        Assert.Empty(GcpBillingClient.Flatten(Sku("Commit1Yr"), TokyoJpy));
        Assert.Empty(GcpBillingClient.Flatten(Sku("Preemptible"), TokyoJpy));
        Assert.Single(GcpBillingClient.Flatten(Sku("OnDemand"), TokyoJpy));
    }

    [Fact]
    public void 確約利用を含める指定なら取り込む()
    {
        var query = new GcpSkuQuery
        {
            ServiceId = "S", CurrencyCode = "JPY", RegionCode = "asia-northeast1", IncludeCommitments = true,
        };
        var row = Assert.Single(GcpBillingClient.Flatten(Sku("Commit1Yr"), query));
        Assert.Equal("Commit1Yr", row.UsageType);
    }

    [Fact]
    public void 別リージョン専用のSKUは取り込まない()
    {
        Assert.Empty(GcpBillingClient.Flatten(Sku(regions: new[] { "us-central1" }), TokyoJpy));
    }

    [Fact]
    public void リージョンを持たないSKUはグローバル扱いにする()
    {
        // Cloud DNS や IAM のようにリージョンの概念が無い課金。
        var row = Assert.Single(GcpBillingClient.Flatten(Sku(regions: Array.Empty<string>()), TokyoJpy));
        Assert.Equal("global", row.RegionCode);

        var row2 = Assert.Single(GcpBillingClient.Flatten(Sku(regions: new[] { "global" }), TokyoJpy));
        Assert.Equal("global", row2.RegionCode);
    }

    [Fact]
    public void 選択リージョンとglobalの両方に出るSKUはリージョン側に入れる()
    {
        var row = Assert.Single(GcpBillingClient.Flatten(
            Sku(regions: new[] { "global", "asia-northeast1" }), TokyoJpy));
        Assert.Equal("asia-northeast1", row.RegionCode);
    }

    [Fact]
    public void 単価の無いSKUは落とす()
    {
        var sku = Sku();
        sku.PricingInfo[0].PricingExpression!.TieredRates[0].UnitPrice = null;
        Assert.Empty(GcpBillingClient.Flatten(sku, TokyoJpy));
    }

    [Fact]
    public void 価格情報が複数あれば最新の発効分を使う()
    {
        var sku = Sku();
        sku.PricingInfo.Add(new GcpPricingInfo
        {
            EffectiveTime = new DateTime(2026, 9, 20, 0, 0, 0, DateTimeKind.Utc),
            PricingExpression = new GcpPricingExpression
            {
                UsageUnit = "h",
                UsageUnitDescription = "hour",
                TieredRates = new List<GcpTieredRate>
                {
                    new() { StartUsageAmount = 0, UnitPrice = new GcpMoney { CurrencyCode = "JPY", Units = "9", Nanos = 0 } },
                },
            },
        });

        var row = Assert.Single(GcpBillingClient.Flatten(sku, TokyoJpy));
        Assert.Equal(9m, row.UnitPrice);
        Assert.Equal(new DateTime(2026, 9, 20, 0, 0, 0, DateTimeKind.Utc), row.EffectiveTime);
    }

    [Theory]
    [InlineData("0", 0, 0)]
    [InlineData("7", 250_000_000, 7.25)]
    [InlineData("0", 26_000, 0.000026)]
    [InlineData("1234", 999_999_999, 1234.999999999)]
    public void 金額はunitsとnanosから誤差なく組み立てる(string units, long nanos, decimal expected)
    {
        var money = new GcpMoney { Units = units, Nanos = nanos };
        Assert.Equal(expected, money.ToDecimal());
    }

    [Fact]
    public void unitsが空でもnanosだけで金額になる()
    {
        // 単価が 1 円未満の SKU は units が返らないことがある。
        Assert.Equal(0.000004m, new GcpMoney { Units = null, Nanos = 4_000 }.ToDecimal());
    }

    [Fact]
    public void DisplaySkuはリソースグループを優先する()
    {
        Assert.Equal("N1Standard", new GcpPriceRow { ResourceGroup = "N1Standard", ResourceFamily = "Compute", SkuId = "X" }.DisplaySku);
        Assert.Equal("Compute", new GcpPriceRow { ResourceFamily = "Compute", SkuId = "X" }.DisplaySku);
        Assert.Equal("X", new GcpPriceRow { SkuId = "X" }.DisplaySku);
    }
}

/// <summary>サービスの突き合わせとスラグ生成の検証。</summary>
public class GcpCatalogUpdaterTests
{
    [Theory]
    [InlineData("Compute Engine", "compute-engine")]
    [InlineData("Cloud SQL", "cloud-sql")]
    [InlineData("Cloud Key Management Service (KMS)", "cloud-key-management-service-kms")]
    [InlineData("Cloud Pub/Sub", "cloud-pub-sub")]
    [InlineData("  Cloud   Storage  ", "cloud-storage")]
    [InlineData("BigQuery", "bigquery")]
    [InlineData("---", "service")]
    public void MakeCode_表示名からスラグを作る(string input, string expected)
    {
        Assert.Equal(expected, GcpCatalogUpdater.MakeCode(input));
    }

    [Fact]
    public void MakeCode_150文字で切り末尾のハイフンを残さない()
    {
        var code = GcpCatalogUpdater.MakeCode(new string('a', 200));
        Assert.Equal(150, code.Length);
    }

    private static GcpBillingService Svc(string id, string name) =>
        new() { ServiceId = id, DisplayName = name };

    [Fact]
    public void MatchServices_表示名が一致するサービスだけ対象にする()
    {
        var catalog = new[]
        {
            new GcpCatalogUpdater.ServiceIndexEntry(1, "compute-engine", "Compute Engine"),
            new GcpCatalogUpdater.ServiceIndexEntry(2, "bigquery", "BigQuery"),
            new GcpCatalogUpdater.ServiceIndexEntry(3, "iot-core", "Cloud IoT Core"),
        };
        var api = new[] { Svc("AAAA", "Compute Engine"), Svc("BBBB", "BigQuery") };

        var targets = GcpCatalogUpdater.MatchServices(catalog, api, null);

        Assert.Equal(2, targets.Count);
        Assert.Equal("AAAA", targets[0].BillingServiceId);
        Assert.DoesNotContain(targets, t => t.DisplayName == "Cloud IoT Core");
    }

    [Fact]
    public void MatchServices_同じ課金サービスを共有する行をまとめる()
    {
        // Networking は VPC / Cloud NAT / 下り通信が共有する。
        // 取得は 1 回で済ませ、3 行すべてへ同じ SKU を入れる。
        var catalog = new[]
        {
            new GcpCatalogUpdater.ServiceIndexEntry(10, "vpc", "Networking"),
            new GcpCatalogUpdater.ServiceIndexEntry(11, "cloud-nat", "Networking"),
            new GcpCatalogUpdater.ServiceIndexEntry(12, "network-egress", "Networking"),
        };

        var targets = GcpCatalogUpdater.MatchServices(catalog, new[] { Svc("NNNN", "Networking") }, null);

        var target = Assert.Single(targets);
        Assert.Equal(new[] { 10, 11, 12 }, target.ServiceIds);
    }

    [Fact]
    public void MatchServices_表記の揺れは正規化キーで拾う()
    {
        var catalog = new[] { new GcpCatalogUpdater.ServiceIndexEntry(1, "cloud-pub-sub", "Cloud Pub/Sub") };
        var targets = GcpCatalogUpdater.MatchServices(catalog, new[] { Svc("PPPP", "Cloud Pub / Sub") }, null);

        Assert.Equal("PPPP", Assert.Single(targets).BillingServiceId);
    }

    [Fact]
    public void MatchServices_対象指定があればそれだけに絞る()
    {
        var catalog = new[]
        {
            new GcpCatalogUpdater.ServiceIndexEntry(1, "compute-engine", "Compute Engine"),
            new GcpCatalogUpdater.ServiceIndexEntry(2, "bigquery", "BigQuery"),
        };
        var api = new[] { Svc("AAAA", "Compute Engine"), Svc("BBBB", "BigQuery") };

        var targets = GcpCatalogUpdater.MatchServices(catalog, api, new[] { "BigQuery" });

        Assert.Equal("BigQuery", Assert.Single(targets).DisplayName);
    }

    [Fact]
    public void MatchServices_serviceIdや表示名が空のAPI行は無視する()
    {
        var catalog = new[] { new GcpCatalogUpdater.ServiceIndexEntry(1, "bigquery", "BigQuery") };
        var api = new[] { Svc("", "BigQuery"), Svc("XXXX", ""), Svc("BBBB", "BigQuery") };

        Assert.Equal("BBBB", Assert.Single(GcpCatalogUpdater.MatchServices(catalog, api, null)).BillingServiceId);
    }
}

/// <summary>公式アイコン ZIP の取り扱いの検証。</summary>
public class GcpIconPackageTests
{
    [Theory]
    [InlineData("compute_engine/compute_engine.svg", "compute_engine", "compute-engine", "Compute Engine")]
    [InlineData("cloud_storage/cloud_storage.svg", "cloud_storage", "cloud-storage", "Cloud Storage")]
    [InlineData("bigquery/bigquery.svg", "bigquery", "bigquery", "Bigquery")]
    [InlineData("cloud_sql/cloud_sql.svg", "cloud_sql", "cloud-sql", "Cloud SQL")]
    [InlineData("google_kubernetes_engine/google_kubernetes_engine.svg",
                "google_kubernetes_engine", "google-kubernetes-engine", "Google Kubernetes Engine")]
    [InlineData("pubsub.svg", null, "pubsub", "Pubsub")]
    public void ParseEntry_分類とキーと表示名を取り出す(
        string entry, string? folder, string key, string title)
    {
        var parsed = GcpIconPackageInstaller.ParseEntry(entry);

        Assert.Equal(folder, parsed.Folder);
        Assert.Equal(key, parsed.Key);
        Assert.Equal(title, parsed.Title);
    }

    [Theory]
    [InlineData("Compute Engine", "compute-engine")]
    [InlineData("cloud_sql", "cloud-sql")]
    [InlineData("Cloud Pub/Sub", "cloud-pub-sub")]
    [InlineData("  BigQuery  ", "bigquery")]
    public void NormalizeKey_マスターと同じ規則で正規化する(string input, string expected)
    {
        Assert.Equal(expected, GcpIconPackageInstaller.NormalizeKey(input));
    }

    [Fact]
    public void SanitizeRelativePath_展開先の外へ出る要素を落とす()
    {
        var path = GcpIconPackageInstaller.SanitizeRelativePath("../../etc/compute_engine/compute_engine.svg");

        Assert.DoesNotContain("..", path);
        Assert.EndsWith("compute_engine.svg", path);
    }

    [Fact]
    public void IsTargetIcon_SVGだけを取り込む()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            AddEntry(zip, "compute_engine/compute_engine.svg");
            AddEntry(zip, "compute_engine/compute_engine.png");          // PNG は同じ絵柄なので対象外
            AddEntry(zip, "__MACOSX/compute_engine/._compute_engine.svg"); // macOS のごみ
            AddEntry(zip, "readme.txt");
        }

        ms.Position = 0;
        using var read = new ZipArchive(ms, ZipArchiveMode.Read);
        var targets = read.Entries.Where(GcpIconPackageInstaller.IsTargetIcon)
                                  .Select(e => e.FullName).ToList();

        Assert.Equal(new[] { "compute_engine/compute_engine.svg" }, targets);
    }

    [Fact]
    public void 配布URLは設定で差し替えられる()
    {
        using var a = new GcpIconPackageClient();
        Assert.Equal(GcpIconPackageClient.DefaultZipUrl, a.ZipUrl);

        using var b = new GcpIconPackageClient("https://example.test/icons.zip");
        Assert.Equal("https://example.test/icons.zip", b.ZipUrl);

        using var c = new GcpIconPackageClient("   ");
        Assert.Equal(GcpIconPackageClient.DefaultZipUrl, c.ZipUrl);
    }

    [Fact]
    public async Task FindLatestAsync_更新日時を版として扱う()
    {
        var handler = new RangeStubHandler
        {
            LastModified = new DateTimeOffset(2026, 7, 14, 9, 0, 0, TimeSpan.Zero),
            TotalLength = 1_234_567,
        };
        using var http = new HttpClient(handler);
        using var client = new GcpIconPackageClient("https://example.test/icons.zip", http);

        var location = await client.FindLatestAsync();

        Assert.NotNull(location);
        Assert.Equal("20260714", location!.VersionTag);
        Assert.Equal(1_234_567, location.ContentLength);
    }

    [Fact]
    public async Task FindLatestAsync_取得できなければnullを返す()
    {
        var handler = new RangeStubHandler { Status = HttpStatusCode.NotFound };
        using var http = new HttpClient(handler);
        using var client = new GcpIconPackageClient("https://example.test/icons.zip", http);

        Assert.Null(await client.FindLatestAsync());
    }

    private static void AddEntry(ZipArchive zip, string name)
    {
        using var w = new StreamWriter(zip.CreateEntry(name).Open());
        w.Write("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\"></svg>");
    }

    /// <summary>Range 要求に部分応答を返すだけのハンドラー。</summary>
    private sealed class RangeStubHandler : HttpMessageHandler
    {
        public HttpStatusCode Status { get; init; } = HttpStatusCode.PartialContent;
        public DateTimeOffset? LastModified { get; init; }
        public long TotalLength { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var res = new HttpResponseMessage(Status) { Content = new ByteArrayContent(new byte[] { 0x50 }) };
            if (Status == HttpStatusCode.PartialContent)
            {
                res.Content.Headers.ContentRange =
                    new System.Net.Http.Headers.ContentRangeHeaderValue(0, 0, TotalLength);
                res.Content.Headers.LastModified = LastModified;
            }
            return Task.FromResult(res);
        }
    }
}
