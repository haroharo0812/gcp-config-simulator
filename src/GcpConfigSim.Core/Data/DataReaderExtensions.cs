using System.Data;

namespace GcpConfigSim.Core.Data;

/// <summary>DbDataReader から型付きで値を取り出す小さなヘルパー群。</summary>
internal static class DataReaderExtensions
{
    public static string GetStringOrEmpty(this IDataRecord r, string name)
    {
        var i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? string.Empty : r.GetString(i);
    }

    public static string? GetStringOrNull(this IDataRecord r, string name)
    {
        var i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? null : r.GetString(i);
    }

    public static int GetInt32Or(this IDataRecord r, string name, int fallback = 0)
    {
        var i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? fallback : r.GetInt32(i);
    }

    public static int? GetNullableInt32(this IDataRecord r, string name)
    {
        var i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? null : r.GetInt32(i);
    }

    public static long GetInt64Or(this IDataRecord r, string name, long fallback = 0)
    {
        var i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? fallback : r.GetInt64(i);
    }

    public static decimal GetDecimalOr(this IDataRecord r, string name, decimal fallback = 0m)
    {
        var i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? fallback : r.GetDecimal(i);
    }

    public static decimal? GetNullableDecimal(this IDataRecord r, string name)
    {
        var i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? null : r.GetDecimal(i);
    }

    public static bool GetBooleanOr(this IDataRecord r, string name, bool fallback = false)
    {
        var i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? fallback : r.GetBoolean(i);
    }

    public static DateTime GetDateTimeOr(this IDataRecord r, string name, DateTime fallback = default)
    {
        var i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? fallback : r.GetDateTime(i);
    }

    public static DateTime? GetNullableDateTime(this IDataRecord r, string name)
    {
        var i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? null : r.GetDateTime(i);
    }
}
