using Microsoft.Data.SqlClient;

namespace GcpConfigSim.Core.Data;

/// <summary>接続文字列を 1 か所に集約し、開いた接続を返す。</summary>
public sealed class SqlConnectionFactory
{
    public SqlConnectionFactory(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new ArgumentException("接続文字列が空です。", nameof(connectionString));

        ConnectionString = connectionString;
    }

    public string ConnectionString { get; }

    public SqlConnection Create() => new(ConnectionString);

    public SqlConnection CreateOpen()
    {
        var cn = new SqlConnection(ConnectionString);
        cn.Open();
        return cn;
    }

    public async Task<SqlConnection> CreateOpenAsync(CancellationToken ct = default)
    {
        var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        return cn;
    }

    /// <summary>接続確認。失敗理由を呼び出し側に文言で返す。</summary>
    public bool TryConnect(out string message)
    {
        try
        {
            using var cn = CreateOpen();
            using var cmd = cn.CreateCommand();
            cmd.CommandText = "SELECT DB_NAME(), @@VERSION";
            using var r = cmd.ExecuteReader();
            message = r.Read() ? $"接続成功: {r.GetString(0)}" : "接続成功";
            return true;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            return false;
        }
    }
}
