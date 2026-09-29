using System.Diagnostics;
using GcpConfigSim.Core;
using Microsoft.Data.SqlClient;

namespace GcpConfigSim.Tests;

/// <summary>
/// テスト専用データベース (GcpConfigSimDb_Test) を一度だけ作り、全テストで共有する。
/// SQL Server に繋がらない環境ではテストを飛ばせるよう <see cref="Available"/> を見る。
/// </summary>
public sealed class DatabaseFixture : IDisposable
{
    public const string DatabaseName = "GcpConfigSimDb_Test";

    public DatabaseFixture()
    {
        Server = Environment.GetEnvironmentVariable("ACS_TEST_SERVER") ?? @".\SQLEXPRESS";
        ConnectionString =
            $"Server={Server};Database={DatabaseName};Integrated Security=true;TrustServerCertificate=true;";

        try
        {
            Deploy();
            Services = new SimulatorServices(ConnectionString,
                Path.Combine(Path.GetTempPath(), "GcpConfigSimTest"));
            Available = Services.Factory.TryConnect(out _);
        }
        catch (Exception ex)
        {
            SkipReason = ex.Message;
            Available = false;
        }
    }

    public string Server { get; }
    public string ConnectionString { get; }
    public SimulatorServices Services { get; } = null!;
    public bool Available { get; }
    public string? SkipReason { get; private set; }

    /// <summary>db/01_schema.sql と 02_seed.sql をテスト用 DB へ流す。</summary>
    private void Deploy()
    {
        var dbDir = FindDbDirectory();
        foreach (var file in new[] { "01_schema.sql", "02_seed.sql" })
        {
            var path = Path.Combine(dbDir, file);
            var psi = new ProcessStartInfo("sqlcmd")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var arg in new[]
                     {
                         "-S", Server, "-E", "-b", "-I", "-f", "65001",
                         "-v", $"DbName={DatabaseName}", "-i", path,
                     })
            {
                psi.ArgumentList.Add(arg);
            }

            using var process = Process.Start(psi)
                ?? throw new InvalidOperationException("sqlcmd を起動できませんでした。");
            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit(180_000);

            if (process.ExitCode != 0)
                throw new InvalidOperationException($"{file} の適用に失敗しました: {stderr}{stdout}");
        }
    }

    /// <summary>テストの実行ディレクトリから上へ辿って db フォルダーを探す。</summary>
    private static string FindDbDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "db", "01_schema.sql");
            if (File.Exists(candidate)) return Path.Combine(dir.FullName, "db");
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("db フォルダーが見つかりません。");
    }

    public void Dispose()
    {
        if (!Available) return;

        // 単一接続のみ張っているので、落としきってから DB を消す。
        try
        {
            SqlConnection.ClearAllPools();
            using var cn = new SqlConnection(
                $"Server={Server};Database=master;Integrated Security=true;TrustServerCertificate=true;");
            cn.Open();
            using var cmd = new SqlCommand(
                $"IF DB_ID(N'{DatabaseName}') IS NOT NULL BEGIN " +
                $"ALTER DATABASE [{DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
                $"DROP DATABASE [{DatabaseName}]; END", cn);
            cmd.ExecuteNonQuery();
        }
        catch (Exception)
        {
            // 後始末に失敗してもテスト結果には影響させない。
        }
    }
}

[CollectionDefinition("database")]
public sealed class DatabaseCollection : ICollectionFixture<DatabaseFixture>;
