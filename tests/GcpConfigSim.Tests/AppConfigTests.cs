using System.Text.Json;

namespace GcpConfigSim.Tests;

/// <summary>
/// 同梱する appsettings.json が壊れていないことを確かめる。
/// JSON のエスケープ漏れ (Server=.\SQLEXPRESS のようにバックスラッシュを 1 個だけ書く等) は
/// ビルドでは検出できず、起動時に初めて失敗するため、ここで押さえる。
/// </summary>
public class AppConfigTests
{
    private static string FindAppSettings()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "GcpConfigSim.App", "appsettings.json");
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException("appsettings.json が見つかりません。");
    }

    [Fact]
    public void 同梱の設定ファイルはJSONとして読める()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(FindAppSettings()));
        Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
    }

    [Fact]
    public void 必要な設定項目がそろっている()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(FindAppSettings()));
        var root = doc.RootElement;

        foreach (var key in new[] { "ConnectionString", "WorkRoot", "DefaultRegion", "DefaultCurrency" })
            Assert.True(root.TryGetProperty(key, out _), $"{key} がありません。");
    }

    [Fact]
    public void 接続文字列はSqlClientが解釈できる()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(FindAppSettings()));
        var connectionString = doc.RootElement.GetProperty("ConnectionString").GetString();

        Assert.False(string.IsNullOrWhiteSpace(connectionString));

        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString);
        Assert.False(string.IsNullOrWhiteSpace(builder.DataSource));
        Assert.False(string.IsNullOrWhiteSpace(builder.InitialCatalog));
    }
    [Fact]
    public void 既定の通貨とリージョンは選択肢の中にある()
    {
        // 候補に無い通貨を書くと、起動時に通貨の選択が空のままになり
        // 一覧の利用料がすべて空欄になる。
        using var doc = JsonDocument.Parse(File.ReadAllText(FindAppSettings()));
        var root = doc.RootElement;

        var currency = root.GetProperty("DefaultCurrency").GetString();
        Assert.Contains(currency, GcpConfigSim.Core.Models.Currencies.Supported);

        var region = root.GetProperty("DefaultRegion").GetString();
        Assert.False(string.IsNullOrWhiteSpace(region));
        Assert.DoesNotContain(' ', region!);
    }
}
