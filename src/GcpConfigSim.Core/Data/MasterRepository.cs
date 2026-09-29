using GcpConfigSim.Core.Models;
using Microsoft.Data.SqlClient;

namespace GcpConfigSim.Core.Data;

/// <summary>分類・リージョン・アプリ設定のマスター参照。</summary>
public sealed class MasterRepository
{
    private readonly SqlConnectionFactory _factory;

    public MasterRepository(SqlConnectionFactory factory) => _factory = factory;

    public IReadOnlyList<ServiceCategory> GetCategories(bool activeOnly = true)
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT category_id, category_code, category_name, icon_folder, layer_no, display_order, is_active
            FROM dbo.m_service_category
            WHERE (@activeOnly = 0 OR is_active = 1)
            ORDER BY display_order, category_id;
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@activeOnly", activeOnly ? 1 : 0);

        var list = new List<ServiceCategory>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ServiceCategory
            {
                CategoryId = r.GetInt32Or("category_id"),
                CategoryCode = r.GetStringOrEmpty("category_code"),
                CategoryName = r.GetStringOrEmpty("category_name"),
                IconFolder = r.GetStringOrNull("icon_folder"),
                LayerNo = r.GetInt32Or("layer_no"),
                DisplayOrder = r.GetInt32Or("display_order"),
                IsActive = r.GetBooleanOr("is_active"),
            });
        }
        return list;
    }

    public IReadOnlyList<GcpRegion> GetRegions(bool activeOnly = true)
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT region_id, arm_region_name, region_label, geography, display_order, is_active
            FROM dbo.m_region
            WHERE (@activeOnly = 0 OR is_active = 1)
            ORDER BY display_order, region_id;
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@activeOnly", activeOnly ? 1 : 0);

        var list = new List<GcpRegion>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new GcpRegion
            {
                RegionId = r.GetInt32Or("region_id"),
                ArmRegionName = r.GetStringOrEmpty("arm_region_name"),
                RegionLabel = r.GetStringOrEmpty("region_label"),
                Geography = r.GetStringOrNull("geography"),
                DisplayOrder = r.GetInt32Or("display_order"),
                IsActive = r.GetBooleanOr("is_active"),
            });
        }
        return list;
    }

    public IReadOnlyDictionary<string, string?> GetSettings()
    {
        const string sql = "SET NOCOUNT ON; SELECT setting_key, setting_value FROM dbo.m_app_setting;";

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);

        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            map[r.GetStringOrEmpty("setting_key")] = r.GetStringOrNull("setting_value");
        return map;
    }

    public void SaveSetting(string key, string? value)
    {
        const string sql = """
            SET NOCOUNT ON;
            MERGE dbo.m_app_setting AS t
            USING (SELECT @k AS setting_key) AS s ON t.setting_key = s.setting_key
            WHEN MATCHED THEN UPDATE SET setting_value = @v, updated_at = SYSDATETIME()
            WHEN NOT MATCHED THEN INSERT (setting_key, setting_value) VALUES (@k, @v);
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@k", key);
        cmd.Parameters.AddWithValue("@v", (object?)value ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>リージョンが未登録なら追加して region_id を返す。価格更新で未知のリージョンが出たときに使う。</summary>
    public int EnsureRegion(SqlConnection cn, SqlTransaction? tx, string armRegionName, string? label = null)
    {
        const string sql = """
            SET NOCOUNT ON;
            DECLARE @id INT = (SELECT region_id FROM dbo.m_region WHERE arm_region_name = @arm);
            IF @id IS NULL
            BEGIN
                INSERT INTO dbo.m_region (arm_region_name, region_label, geography, display_order, is_active)
                VALUES (@arm, @label, N'(未分類)', 900, 1);
                SET @id = SCOPE_IDENTITY();
            END
            SELECT @id;
            """;

        var name = string.IsNullOrEmpty(armRegionName) ? GcpRegion.GlobalRegionName : armRegionName;
        using var cmd = new SqlCommand(sql, cn, tx);
        cmd.Parameters.AddWithValue("@arm", name);
        cmd.Parameters.AddWithValue("@label", (object?)label ?? name);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }
}
