using System.Data;
using GcpConfigSim.Core.Models;
using Microsoft.Data.SqlClient;

namespace GcpConfigSim.Core.Data;

/// <summary>公式アイコンパッケージとアイコン本体の永続化。</summary>
public sealed class IconRepository
{
    private readonly SqlConnectionFactory _factory;

    public IconRepository(SqlConnectionFactory factory) => _factory = factory;

    /// <summary>
    /// 同じ版が既にあれば作り直す。戻り値は package_id。
    ///
    /// t_icon_package を消すと t_icon まで連鎖して消えるが、m_service.icon_id が
    /// それらを参照しているため、そのままでは fk_m_service_icon に阻まれて削除できない。
    /// 先に参照を外してから消す。icon_key は残るので、取り込み後の
    /// <see cref="ServiceRepository.AssignIconsByKey"/> で割り当て直される。
    /// </summary>
    public int CreatePackage(string versionTag, string sourceUrl, long fileSize, string? contentHash, string? extractPath)
    {
        const string sql = """
            SET NOCOUNT ON;

            UPDATE s
            SET s.icon_id = NULL
            FROM dbo.m_service AS s
            INNER JOIN dbo.t_icon AS i ON i.icon_id = s.icon_id
            INNER JOIN dbo.t_icon_package AS p ON p.package_id = i.package_id
            WHERE p.version_tag = @tag;

            DELETE FROM dbo.t_icon_package WHERE version_tag = @tag;

            INSERT INTO dbo.t_icon_package (version_tag, source_url, file_size, content_hash, extract_path, is_current)
            VALUES (@tag, @url, @size, @hash, @path, 0);
            SELECT CAST(SCOPE_IDENTITY() AS INT);
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@tag", versionTag);
        cmd.Parameters.AddWithValue("@url", sourceUrl);
        cmd.Parameters.AddWithValue("@size", fileSize);
        cmd.Parameters.AddWithValue("@hash", (object?)contentHash ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@path", (object?)extractPath ?? DBNull.Value);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// <summary>重複判定でフォルダー名とファイル名を区切る制御文字。</summary>
    private static readonly string KeySeparator = ((char)1).ToString();

    /// <summary>アイコンを一括投入する。SVG 本文込みで数百件になるため SqlBulkCopy を使う。</summary>
    public int BulkInsertIcons(int packageId, IEnumerable<IconItem> icons)
    {
        var table = new DataTable();
        table.Columns.Add("package_id", typeof(int));
        table.Columns.Add("file_name", typeof(string));
        table.Columns.Add("icon_folder", typeof(string));
        table.Columns.Add("icon_number", typeof(string));
        table.Columns.Add("icon_key", typeof(string));
        table.Columns.Add("icon_title", typeof(string));
        table.Columns.Add("svg_content", typeof(string));
        table.Columns.Add("file_path", typeof(string));
        table.Columns.Add("content_hash", typeof(string));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in icons)
        {
            // uq_t_icon_pkg_file (package_id, icon_folder, file_name) と衝突しないよう重複を落とす。
            // 同名ファイルが別フォルダーにも置かれているため、フォルダー込みで判定する。
            if (!seen.Add(i.IconFolder + KeySeparator + i.FileName)) continue;
            table.Rows.Add(packageId, i.FileName, i.IconFolder ?? string.Empty, i.IconNumber, i.IconKey, i.IconTitle,
                           i.SvgContent, i.FilePath, i.ContentHash);
        }

        using var cn = _factory.CreateOpen();
        using var bulk = new SqlBulkCopy(cn) { DestinationTableName = "dbo.t_icon", BulkCopyTimeout = 300 };
        foreach (DataColumn c in table.Columns)
            bulk.ColumnMappings.Add(c.ColumnName, c.ColumnName);
        bulk.WriteToServer(table);

        using var cmd = new SqlCommand(
            "SET NOCOUNT ON; UPDATE dbo.t_icon_package SET icon_count = @n WHERE package_id = @p;", cn);
        cmd.Parameters.AddWithValue("@n", table.Rows.Count);
        cmd.Parameters.AddWithValue("@p", packageId);
        cmd.ExecuteNonQuery();

        return table.Rows.Count;
    }

    public void SetCurrent(int packageId)
    {
        const string sql = """
            SET NOCOUNT ON;
            UPDATE dbo.t_icon_package SET is_current = CASE WHEN package_id = @p THEN 1 ELSE 0 END;
            """;
        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@p", packageId);
        cmd.ExecuteNonQuery();
    }

    public IconPackage? GetCurrentPackage()
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT TOP 1 package_id, version_tag, source_url, file_size, icon_count, extract_path,
                         content_hash, is_current, downloaded_at
            FROM dbo.t_icon_package
            ORDER BY is_current DESC, downloaded_at DESC;
            """;
        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadPackage(r) : null;
    }

    public IReadOnlyList<IconPackage> GetPackages()
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT package_id, version_tag, source_url, file_size, icon_count, extract_path,
                   content_hash, is_current, downloaded_at
            FROM dbo.t_icon_package ORDER BY downloaded_at DESC;
            """;
        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        var list = new List<IconPackage>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(ReadPackage(r));
        return list;
    }

    /// <summary>SVG 本文を除いた一覧。アイコン参照ダイアログ用。</summary>
    public IReadOnlyList<IconItem> GetIconHeaders(int packageId, string? keyword = null)
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT icon_id, package_id, file_name, icon_folder, icon_number, icon_key, icon_title,
                   file_path, content_hash
            FROM dbo.t_icon
            WHERE package_id = @p
              AND (@kw IS NULL OR icon_title LIKE @like OR icon_folder LIKE @like)
            ORDER BY icon_folder, icon_title;
            """;
        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@p", packageId);
        var kw = string.IsNullOrWhiteSpace(keyword) ? null : keyword.Trim();
        cmd.Parameters.AddWithValue("@kw", (object?)kw ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@like", kw is null ? DBNull.Value : $"%{kw}%");

        var list = new List<IconItem>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(ReadIcon(r, withSvg: false));
        return list;
    }

    public string? GetSvg(int iconId)
    {
        const string sql = "SET NOCOUNT ON; SELECT svg_content FROM dbo.t_icon WHERE icon_id = @id;";
        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@id", iconId);
        return cmd.ExecuteScalar() as string;
    }

    /// <summary>構成図の描画に必要なアイコンをまとめて取得する。</summary>
    public IReadOnlyDictionary<int, string> GetSvgMap(IEnumerable<int> iconIds)
    {
        var ids = iconIds.Distinct().ToArray();
        var map = new Dictionary<int, string>();
        if (ids.Length == 0) return map;

        var names = ids.Select((_, i) => "@i" + i).ToArray();
        var sql = $"SET NOCOUNT ON; SELECT icon_id, svg_content FROM dbo.t_icon WHERE icon_id IN ({string.Join(",", names)});";

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        for (var i = 0; i < ids.Length; i++) cmd.Parameters.AddWithValue(names[i], ids[i]);

        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var svg = r.GetStringOrNull("svg_content");
            if (svg is not null) map[r.GetInt32Or("icon_id")] = svg;
        }
        return map;
    }

    /// <summary>icon_key での検索。パッケージ指定が無いときは現在の版から探す。</summary>
    public IconItem? FindByKey(string iconKey, int? packageId = null)
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT TOP 1 i.icon_id, i.package_id, i.file_name, i.icon_folder, i.icon_number, i.icon_key,
                         i.icon_title, i.svg_content, i.file_path, i.content_hash
            FROM dbo.t_icon AS i
            INNER JOIN dbo.t_icon_package AS p ON p.package_id = i.package_id
            WHERE i.icon_key = @key AND (@pkg IS NULL OR i.package_id = @pkg)
            ORDER BY p.is_current DESC, p.downloaded_at DESC, i.icon_id;
            """;
        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@key", iconKey);
        cmd.Parameters.AddWithValue("@pkg", (object?)packageId ?? DBNull.Value);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadIcon(r, withSvg: true) : null;
    }

    public int GetIconCount()
    {
        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand("SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.t_icon;", cn);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private static IconPackage ReadPackage(SqlDataReader r) => new()
    {
        PackageId = r.GetInt32Or("package_id"),
        VersionTag = r.GetStringOrEmpty("version_tag"),
        SourceUrl = r.GetStringOrEmpty("source_url"),
        FileSize = r.GetInt64Or("file_size"),
        IconCount = r.GetInt32Or("icon_count"),
        ExtractPath = r.GetStringOrNull("extract_path"),
        ContentHash = r.GetStringOrNull("content_hash"),
        IsCurrent = r.GetBooleanOr("is_current"),
        DownloadedAt = r.GetDateTimeOr("downloaded_at"),
    };

    private static IconItem ReadIcon(SqlDataReader r, bool withSvg) => new()
    {
        IconId = r.GetInt32Or("icon_id"),
        PackageId = r.GetInt32Or("package_id"),
        FileName = r.GetStringOrEmpty("file_name"),
        IconFolder = r.GetStringOrNull("icon_folder"),
        IconNumber = r.GetStringOrNull("icon_number"),
        IconKey = r.GetStringOrEmpty("icon_key"),
        IconTitle = r.GetStringOrEmpty("icon_title"),
        SvgContent = withSvg ? r.GetStringOrNull("svg_content") : null,
        FilePath = r.GetStringOrNull("file_path"),
        ContentHash = r.GetStringOrNull("content_hash"),
    };
}
