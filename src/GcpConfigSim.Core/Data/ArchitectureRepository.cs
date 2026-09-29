using GcpConfigSim.Core.Models;
using Microsoft.Data.SqlClient;

namespace GcpConfigSim.Core.Data;

/// <summary>構成（構成図）の保存・読込・削除とエクスポート履歴。</summary>
public sealed class ArchitectureRepository
{
    private readonly SqlConnectionFactory _factory;

    public ArchitectureRepository(SqlConnectionFactory factory) => _factory = factory;

    /// <summary>ヘッダー・ノード・エッジをまとめて保存する。既存 ID があれば上書きする。</summary>
    public int Save(Architecture arch)
    {
        using var cn = _factory.CreateOpen();
        using var tx = cn.BeginTransaction();
        try
        {
            if (arch.ArchitectureId > 0)
            {
                ExecHeaderUpdate(cn, tx, arch);
                ExecNonQuery(cn, tx,
                    "SET NOCOUNT ON; DELETE FROM dbo.t_architecture_edge WHERE architecture_id = @id;",
                    ("@id", arch.ArchitectureId));
                ExecNonQuery(cn, tx,
                    "SET NOCOUNT ON; DELETE FROM dbo.t_architecture_node WHERE architecture_id = @id;",
                    ("@id", arch.ArchitectureId));
            }
            else
            {
                arch.ArchitectureId = ExecHeaderInsert(cn, tx, arch);
            }

            // SeqNo -> 採番された node_id
            var idBySeq = new Dictionary<int, int>();
            foreach (var n in arch.Nodes)
            {
                n.ArchitectureId = arch.ArchitectureId;
                n.NodeId = InsertNode(cn, tx, n);
                idBySeq[n.SeqNo] = n.NodeId;
            }

            foreach (var e in arch.Edges)
            {
                if (!idBySeq.TryGetValue(e.FromSeq, out var from) || !idBySeq.TryGetValue(e.ToSeq, out var to))
                    continue;   // レイアウト後にノードが除かれた場合は線も落とす
                e.ArchitectureId = arch.ArchitectureId;
                e.FromNodeId = from;
                e.ToNodeId = to;
                e.EdgeId = InsertEdge(cn, tx, e);
            }

            tx.Commit();
            return arch.ArchitectureId;
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    public IReadOnlyList<ArchitectureSummary> GetSummaries()
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT architecture_id, architecture_name, description, currency_code, base_currency_code,
                   layout_mode, monthly_total, base_monthly_total,
                   arm_region_name, region_label, node_count, edge_count, export_count, created_at, updated_at
            FROM dbo.v_architecture_summary
            ORDER BY updated_at DESC, architecture_id DESC;
            """;
        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);

        var list = new List<ArchitectureSummary>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ArchitectureSummary
            {
                ArchitectureId = r.GetInt32Or("architecture_id"),
                ArchitectureName = r.GetStringOrEmpty("architecture_name"),
                Description = r.GetStringOrNull("description"),
                CurrencyCode = r.GetStringOrEmpty("currency_code"),
                BaseCurrencyCode = r.GetStringOrEmpty("base_currency_code"),
                LayoutMode = r.GetStringOrEmpty("layout_mode"),
                MonthlyTotal = r.GetDecimalOr("monthly_total"),
                BaseMonthlyTotal = r.GetDecimalOr("base_monthly_total"),
                ArmRegionName = r.GetStringOrNull("arm_region_name"),
                RegionLabel = r.GetStringOrNull("region_label"),
                NodeCount = r.GetInt32Or("node_count"),
                EdgeCount = r.GetInt32Or("edge_count"),
                ExportCount = r.GetInt32Or("export_count"),
                CreatedAt = r.GetDateTimeOr("created_at"),
                UpdatedAt = r.GetDateTimeOr("updated_at"),
            });
        }
        return list;
    }

    public Architecture? Load(int architectureId)
    {
        const string headSql = """
            SET NOCOUNT ON;
            SELECT a.architecture_id, a.architecture_name, a.description, a.region_id, a.currency_code,
                   a.base_currency_code, a.layout_mode, a.canvas_width, a.canvas_height,
                   a.monthly_total, a.base_monthly_total, a.created_by,
                   a.created_at, a.updated_at, r.arm_region_name, r.region_label
            FROM dbo.t_architecture AS a
            LEFT JOIN dbo.m_region AS r ON r.region_id = a.region_id
            WHERE a.architecture_id = @id;
            """;
        // アイコンを取り込み直すと t_icon の行が入れ替わり、保存済みの icon_id が
        // どこも指さなくなる。その場合はサービスに割り当てられている現在のアイコンへ寄せる。
        const string nodeSql = """
            SET NOCOUNT ON;
            SELECT n.node_id, n.architecture_id, n.service_id, n.node_label, n.layer_no, n.seq_no,
                   n.pos_x, n.pos_y, n.width, n.height, n.quantity, n.monthly_units,
                   n.unit_price, n.base_unit_price, n.unit_of_measure, n.sku_name,
                   n.monthly_cost, n.base_monthly_cost,
                   COALESCE(i.icon_id, s.icon_id) AS icon_id,
                   n.note, c.category_name, s.icon_key
            FROM dbo.t_architecture_node AS n
            INNER JOIN dbo.m_service AS s ON s.service_id = n.service_id
            INNER JOIN dbo.m_service_category AS c ON c.category_id = s.category_id
            LEFT JOIN dbo.t_icon AS i ON i.icon_id = n.icon_id
            WHERE n.architecture_id = @id
            ORDER BY n.layer_no, n.seq_no, n.node_id;
            """;
        const string edgeSql = """
            SET NOCOUNT ON;
            SELECT edge_id, architecture_id, from_node_id, to_node_id, edge_label, edge_style
            FROM dbo.t_architecture_edge WHERE architecture_id = @id ORDER BY edge_id;
            """;

        using var cn = _factory.CreateOpen();

        Architecture arch;
        using (var cmd = new SqlCommand(headSql, cn))
        {
            cmd.Parameters.AddWithValue("@id", architectureId);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            arch = new Architecture
            {
                ArchitectureId = r.GetInt32Or("architecture_id"),
                ArchitectureName = r.GetStringOrEmpty("architecture_name"),
                Description = r.GetStringOrNull("description"),
                RegionId = r.GetNullableInt32("region_id"),
                ArmRegionName = r.GetStringOrNull("arm_region_name"),
                RegionLabel = r.GetStringOrNull("region_label"),
                CurrencyCode = r.GetStringOrEmpty("currency_code"),
                BaseCurrencyCode = r.GetStringOrEmpty("base_currency_code"),
                LayoutMode = r.GetStringOrEmpty("layout_mode"),
                CanvasWidth = r.GetInt32Or("canvas_width"),
                CanvasHeight = r.GetInt32Or("canvas_height"),
                MonthlyTotal = r.GetDecimalOr("monthly_total"),
                BaseMonthlyTotal = r.GetDecimalOr("base_monthly_total"),
                CreatedBy = r.GetStringOrNull("created_by"),
                CreatedAt = r.GetDateTimeOr("created_at"),
                UpdatedAt = r.GetDateTimeOr("updated_at"),
            };
        }

        var seqByNodeId = new Dictionary<int, int>();
        using (var cmd = new SqlCommand(nodeSql, cn))
        {
            cmd.Parameters.AddWithValue("@id", architectureId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var n = new ArchitectureNode
                {
                    NodeId = r.GetInt32Or("node_id"),
                    ArchitectureId = r.GetInt32Or("architecture_id"),
                    ServiceId = r.GetInt32Or("service_id"),
                    NodeLabel = r.GetStringOrEmpty("node_label"),
                    LayerNo = r.GetInt32Or("layer_no"),
                    SeqNo = r.GetInt32Or("seq_no"),
                    PosX = r.GetInt32Or("pos_x"),
                    PosY = r.GetInt32Or("pos_y"),
                    Width = r.GetInt32Or("width"),
                    Height = r.GetInt32Or("height"),
                    Quantity = r.GetDecimalOr("quantity", 1m),
                    MonthlyUnits = r.GetDecimalOr("monthly_units", 1m),
                    UnitPrice = r.GetDecimalOr("unit_price"),
                    BaseUnitPrice = r.GetDecimalOr("base_unit_price"),
                    UnitOfMeasure = r.GetStringOrNull("unit_of_measure"),
                    SkuName = r.GetStringOrNull("sku_name"),
                    MonthlyCost = r.GetDecimalOr("monthly_cost"),
                    BaseMonthlyCost = r.GetDecimalOr("base_monthly_cost"),
                    IconId = r.GetNullableInt32("icon_id"),
                    Note = r.GetStringOrNull("note"),
                    CategoryName = r.GetStringOrNull("category_name"),
                    IconKey = r.GetStringOrNull("icon_key"),
                };
                seqByNodeId[n.NodeId] = n.SeqNo;
                arch.Nodes.Add(n);
            }
        }

        using (var cmd = new SqlCommand(edgeSql, cn))
        {
            cmd.Parameters.AddWithValue("@id", architectureId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var from = r.GetInt32Or("from_node_id");
                var to = r.GetInt32Or("to_node_id");
                arch.Edges.Add(new ArchitectureEdge
                {
                    EdgeId = r.GetInt32Or("edge_id"),
                    ArchitectureId = r.GetInt32Or("architecture_id"),
                    FromNodeId = from,
                    ToNodeId = to,
                    FromSeq = seqByNodeId.TryGetValue(from, out var fs) ? fs : 0,
                    ToSeq = seqByNodeId.TryGetValue(to, out var ts) ? ts : 0,
                    EdgeLabel = r.GetStringOrNull("edge_label"),
                    EdgeStyle = r.GetStringOrEmpty("edge_style"),
                });
            }
        }

        return arch;
    }

    public void Delete(int architectureId)
    {
        using var cn = _factory.CreateOpen();
        ExecNonQuery(cn, null,
            "SET NOCOUNT ON; DELETE FROM dbo.t_architecture WHERE architecture_id = @id;",
            ("@id", architectureId));
    }

    public bool NameExists(string name, int excludeId = 0)
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT COUNT(*) FROM dbo.t_architecture
            WHERE architecture_name = @name AND architecture_id <> @ex;
            """;
        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@name", name);
        cmd.Parameters.AddWithValue("@ex", excludeId);
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    public int AddExport(int architectureId, string format, string filePath, long fileSize)
    {
        const string sql = """
            SET NOCOUNT ON;
            INSERT INTO dbo.t_architecture_export (architecture_id, export_format, file_path, file_size)
            VALUES (@a, @f, @p, @s);
            SELECT CAST(SCOPE_IDENTITY() AS INT);
            """;
        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@a", architectureId);
        cmd.Parameters.AddWithValue("@f", format);
        cmd.Parameters.AddWithValue("@p", filePath);
        cmd.Parameters.AddWithValue("@s", fileSize);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public IReadOnlyList<ArchitectureExport> GetExports(int architectureId)
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT export_id, architecture_id, export_format, file_path, file_size, exported_at
            FROM dbo.t_architecture_export WHERE architecture_id = @a ORDER BY exported_at DESC, export_id DESC;
            """;
        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@a", architectureId);

        var list = new List<ArchitectureExport>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ArchitectureExport
            {
                ExportId = r.GetInt32Or("export_id"),
                ArchitectureId = r.GetInt32Or("architecture_id"),
                ExportFormat = r.GetStringOrEmpty("export_format"),
                FilePath = r.GetStringOrEmpty("file_path"),
                FileSize = r.GetInt64Or("file_size"),
                ExportedAt = r.GetDateTimeOr("exported_at"),
            });
        }
        return list;
    }

    private static int ExecHeaderInsert(SqlConnection cn, SqlTransaction tx, Architecture a)
    {
        const string sql = """
            SET NOCOUNT ON;
            INSERT INTO dbo.t_architecture
                (architecture_name, description, region_id, currency_code, base_currency_code, layout_mode,
                 canvas_width, canvas_height, monthly_total, base_monthly_total, created_by)
            VALUES (@name, @desc, @region, @cur, @baseCur, @layout, @w, @h, @total, @baseTotal, @by);
            SELECT CAST(SCOPE_IDENTITY() AS INT);
            """;
        using var cmd = new SqlCommand(sql, cn, tx);
        BindHeader(cmd, a);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private static void ExecHeaderUpdate(SqlConnection cn, SqlTransaction tx, Architecture a)
    {
        const string sql = """
            SET NOCOUNT ON;
            UPDATE dbo.t_architecture
            SET architecture_name = @name, description = @desc, region_id = @region, currency_code = @cur,
                base_currency_code = @baseCur, layout_mode = @layout, canvas_width = @w, canvas_height = @h,
                monthly_total = @total, base_monthly_total = @baseTotal,
                created_by = @by, updated_at = SYSDATETIME()
            WHERE architecture_id = @id;
            """;
        using var cmd = new SqlCommand(sql, cn, tx);
        BindHeader(cmd, a);
        cmd.Parameters.AddWithValue("@id", a.ArchitectureId);
        cmd.ExecuteNonQuery();
    }

    private static void BindHeader(SqlCommand cmd, Architecture a)
    {
        cmd.Parameters.AddWithValue("@name", a.ArchitectureName);
        cmd.Parameters.AddWithValue("@desc", (object?)a.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@region", (object?)a.RegionId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@cur", a.CurrencyCode);
        cmd.Parameters.AddWithValue("@baseCur", a.BaseCurrencyCode);
        cmd.Parameters.AddWithValue("@layout", a.LayoutMode);
        cmd.Parameters.AddWithValue("@w", a.CanvasWidth);
        cmd.Parameters.AddWithValue("@h", a.CanvasHeight);
        cmd.Parameters.AddWithValue("@total", a.MonthlyTotal);
        cmd.Parameters.AddWithValue("@baseTotal", a.BaseMonthlyTotal);
        cmd.Parameters.AddWithValue("@by", (object?)a.CreatedBy ?? DBNull.Value);
    }

    private static int InsertNode(SqlConnection cn, SqlTransaction tx, ArchitectureNode n)
    {
        const string sql = """
            SET NOCOUNT ON;
            INSERT INTO dbo.t_architecture_node
                (architecture_id, service_id, node_label, layer_no, seq_no, pos_x, pos_y, width, height,
                 quantity, monthly_units, unit_price, base_unit_price, unit_of_measure, sku_name,
                 monthly_cost, base_monthly_cost, icon_id, note)
            VALUES (@arch, @svc, @label, @layer, @seq, @x, @y, @w, @h,
                    @qty, @units, @price, @basePrice, @unit, @sku, @cost, @baseCost, @icon, @note);
            SELECT CAST(SCOPE_IDENTITY() AS INT);
            """;
        using var cmd = new SqlCommand(sql, cn, tx);
        cmd.Parameters.AddWithValue("@arch", n.ArchitectureId);
        cmd.Parameters.AddWithValue("@svc", n.ServiceId);
        cmd.Parameters.AddWithValue("@label", n.NodeLabel);
        cmd.Parameters.AddWithValue("@layer", n.LayerNo);
        cmd.Parameters.AddWithValue("@seq", n.SeqNo);
        cmd.Parameters.AddWithValue("@x", n.PosX);
        cmd.Parameters.AddWithValue("@y", n.PosY);
        cmd.Parameters.AddWithValue("@w", n.Width);
        cmd.Parameters.AddWithValue("@h", n.Height);
        cmd.Parameters.AddWithValue("@qty", n.Quantity);
        cmd.Parameters.AddWithValue("@units", n.MonthlyUnits);
        cmd.Parameters.AddWithValue("@price", n.UnitPrice);
        cmd.Parameters.AddWithValue("@basePrice", n.BaseUnitPrice);
        cmd.Parameters.AddWithValue("@unit", (object?)n.UnitOfMeasure ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@sku", (object?)n.SkuName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@cost", n.MonthlyCost);
        cmd.Parameters.AddWithValue("@baseCost", n.BaseMonthlyCost);
        cmd.Parameters.AddWithValue("@icon", (object?)n.IconId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@note", (object?)n.Note ?? DBNull.Value);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private static int InsertEdge(SqlConnection cn, SqlTransaction tx, ArchitectureEdge e)
    {
        const string sql = """
            SET NOCOUNT ON;
            INSERT INTO dbo.t_architecture_edge (architecture_id, from_node_id, to_node_id, edge_label, edge_style)
            VALUES (@arch, @from, @to, @label, @style);
            SELECT CAST(SCOPE_IDENTITY() AS INT);
            """;
        using var cmd = new SqlCommand(sql, cn, tx);
        cmd.Parameters.AddWithValue("@arch", e.ArchitectureId);
        cmd.Parameters.AddWithValue("@from", e.FromNodeId);
        cmd.Parameters.AddWithValue("@to", e.ToNodeId);
        cmd.Parameters.AddWithValue("@label", (object?)e.EdgeLabel ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@style", e.EdgeStyle);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private static void ExecNonQuery(SqlConnection cn, SqlTransaction? tx, string sql,
                                     params (string Name, object Value)[] ps)
    {
        using var cmd = new SqlCommand(sql, cn, tx);
        foreach (var (name, value) in ps) cmd.Parameters.AddWithValue(name, value);
        cmd.ExecuteNonQuery();
    }
}
