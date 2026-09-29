using GcpConfigSim.Core.Models;
using Microsoft.Data.SqlClient;

namespace GcpConfigSim.Core.Data;

/// <summary>更新処理の実行記録。開始時に 1 行起こし、完了時に確定させる。</summary>
public sealed class UpdateLogRepository
{
    private readonly SqlConnectionFactory _factory;

    public UpdateLogRepository(SqlConnectionFactory factory) => _factory = factory;

    public long Start(string updateType)
    {
        const string sql = """
            SET NOCOUNT ON;
            INSERT INTO dbo.t_update_log (update_type, status, started_at)
            VALUES (@type, @status, SYSDATETIME());
            SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
            """;
        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@type", updateType);
        cmd.Parameters.AddWithValue("@status", "running");
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    public void Finish(long logId, string status, int added, int updated, int skipped, string? message)
    {
        const string sql = """
            SET NOCOUNT ON;
            UPDATE dbo.t_update_log
            SET status = @status, finished_at = SYSDATETIME(),
                added_count = @a, updated_count = @u, skipped_count = @s, message = @m
            WHERE log_id = @id;
            """;
        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@id", logId);
        cmd.Parameters.AddWithValue("@status", status);
        cmd.Parameters.AddWithValue("@a", added);
        cmd.Parameters.AddWithValue("@u", updated);
        cmd.Parameters.AddWithValue("@s", skipped);
        cmd.Parameters.AddWithValue("@m", (object?)message ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<UpdateLogEntry> GetRecent(int top = 100)
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT TOP (@top) log_id, update_type, status, started_at, finished_at,
                   added_count, updated_count, skipped_count, message
            FROM dbo.t_update_log ORDER BY started_at DESC, log_id DESC;
            """;
        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@top", top);

        var list = new List<UpdateLogEntry>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new UpdateLogEntry
            {
                LogId = r.GetInt64Or("log_id"),
                UpdateType = r.GetStringOrEmpty("update_type"),
                Status = r.GetStringOrEmpty("status"),
                StartedAt = r.GetDateTimeOr("started_at"),
                FinishedAt = r.GetNullableDateTime("finished_at"),
                AddedCount = r.GetInt32Or("added_count"),
                UpdatedCount = r.GetInt32Or("updated_count"),
                SkippedCount = r.GetInt32Or("skipped_count"),
                Message = r.GetStringOrNull("message"),
            });
        }
        return list;
    }

    /// <summary>種別ごとの最終成功時刻。ステータスバー表示に使う。</summary>
    public DateTime? GetLastSuccess(string updateType)
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT MAX(finished_at) FROM dbo.t_update_log
            WHERE update_type = @type AND status IN (N'success', N'partial');
            """;
        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@type", updateType);
        var v = cmd.ExecuteScalar();
        return v is DateTime dt ? dt : null;
    }
}
