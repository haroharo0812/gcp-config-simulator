using GcpConfigSim.Core.GcpApi;
using GcpConfigSim.Core.Data;
using GcpConfigSim.Core.Models;
using GcpConfigSim.Core.Rendering;

namespace GcpConfigSim.Core;

/// <summary>
/// 画面から使う一式をまとめた入口。接続文字列 1 つで各リポジトリと更新処理を組み立てる。
/// </summary>
public sealed class SimulatorServices
{
    public SimulatorServices(string connectionString, string? workRoot = null)
    {
        Factory = new SqlConnectionFactory(connectionString);
        Master = new MasterRepository(Factory);
        Services = new ServiceRepository(Factory);
        Icons = new IconRepository(Factory);
        Architectures = new ArchitectureRepository(Factory);
        Logs = new UpdateLogRepository(Factory);
        IconSource = new DbIconSource(Icons);
        WorkRoot = workRoot ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GcpConfigSim");
    }

    public SqlConnectionFactory Factory { get; }
    public MasterRepository Master { get; }
    public ServiceRepository Services { get; }
    public IconRepository Icons { get; }
    public ArchitectureRepository Architectures { get; }
    public UpdateLogRepository Logs { get; }
    public DbIconSource IconSource { get; }

    /// <summary>ZIP とアイコンの展開先。</summary>
    public string WorkRoot { get; }

    public string ExportRoot => Path.Combine(WorkRoot, "exports");

    private IReadOnlyDictionary<string, string?>? _settings;

    public IReadOnlyDictionary<string, string?> Settings => _settings ??= Master.GetSettings();

    public void ReloadSettings() => _settings = Master.GetSettings();

    public string GetSetting(string key, string fallback) =>
        Settings.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v! : fallback;

    public int GetIntSetting(string key, int fallback) =>
        int.TryParse(GetSetting(key, fallback.ToString()), out var v) ? v : fallback;

    public string DefaultCurrency => GetSetting("DefaultCurrency", "JPY");
    public string DefaultRegionName => GetSetting("DefaultRegion", "asia-northeast1");
    public int HoursPerMonth => GetIntSetting("HoursPerMonth", 730);

    /// <summary>API キー。未設定なら空文字。</summary>
    public string BillingApiKey => GetSetting("BillingApiKey", string.Empty);

    public bool HasBillingApiKey => BillingApiKey.Length > 0;

    public int MaxSkusPerService => GetIntSetting("MaxSkusPerService", GcpCatalogUpdater.DefaultMaxSkusPerService);

    public GcpBillingClient CreatePriceClient() => new(
        GetSetting("BillingApiBaseUrl", GcpBillingClient.DefaultBaseUrl),
        BillingApiKey);

    public GcpIconPackageClient CreateIconClient() => new(
        GetSetting("IconZipUrl", GcpIconPackageClient.DefaultZipUrl));

    public GcpCatalogUpdater CreateCatalogUpdater() => new(Factory, Logs);

    public GcpIconPackageInstaller CreateIconInstaller() => new(Icons, Services, Logs);

    /// <summary>API キーを保存し、設定を読み直す。</summary>
    public void SaveBillingApiKey(string apiKey)
    {
        Master.SaveSetting("BillingApiKey", apiKey?.Trim() ?? string.Empty);
        ReloadSettings();
    }

    public GcpRegion? FindRegion(string armRegionName) =>
        Master.GetRegions().FirstOrDefault(r =>
            string.Equals(r.ArmRegionName, armRegionName, StringComparison.OrdinalIgnoreCase));

    public GcpRegion DefaultRegion =>
        FindRegion(DefaultRegionName) ?? Master.GetRegions().First();
}
