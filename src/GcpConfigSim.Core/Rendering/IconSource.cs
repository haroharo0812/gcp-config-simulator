using GcpConfigSim.Core.Data;

namespace GcpConfigSim.Core.Rendering;

/// <summary>構成図の描画にアイコン SVG を供給する。</summary>
public interface IIconSource
{
    /// <summary>icon_id に対応する SVG 本文。未取得なら null。</summary>
    string? GetSvg(int iconId);
}

/// <summary>DB から読み、プロセス内でキャッシュするアイコン供給元。</summary>
public sealed class DbIconSource : IIconSource
{
    private readonly IconRepository _icons;
    private readonly Dictionary<int, string?> _cache = new();
    private readonly Lock _gate = new();

    public DbIconSource(IconRepository icons) => _icons = icons;

    /// <summary>描画前に必要なアイコンをまとめて読み込んでおく。</summary>
    public void Preload(IEnumerable<int> iconIds)
    {
        var missing = new List<int>();
        lock (_gate)
        {
            foreach (var id in iconIds.Distinct())
                if (!_cache.ContainsKey(id)) missing.Add(id);
        }

        if (missing.Count == 0) return;
        var map = _icons.GetSvgMap(missing);

        lock (_gate)
        {
            foreach (var id in missing)
                _cache[id] = map.TryGetValue(id, out var svg) ? svg : null;
        }
    }

    public string? GetSvg(int iconId)
    {
        lock (_gate)
        {
            if (_cache.TryGetValue(iconId, out var cached)) return cached;
        }

        var svg = _icons.GetSvg(iconId);
        lock (_gate) _cache[iconId] = svg;
        return svg;
    }

    public void Clear()
    {
        lock (_gate) _cache.Clear();
    }
}

/// <summary>テストや、アイコン未取得時の代替に使う供給元。</summary>
public sealed class DictionaryIconSource : IIconSource
{
    private readonly IReadOnlyDictionary<int, string> _map;

    public DictionaryIconSource(IReadOnlyDictionary<int, string> map) => _map = map;

    public static DictionaryIconSource Empty { get; } = new(new Dictionary<int, string>());

    public string? GetSvg(int iconId) => _map.TryGetValue(iconId, out var v) ? v : null;
}
