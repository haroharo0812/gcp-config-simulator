namespace GcpConfigSim.Core.Models;

/// <summary>取り込んだ公式アイコンパッケージ 1 版。</summary>
public sealed class IconPackage
{
    public int PackageId { get; init; }
    public string VersionTag { get; init; } = string.Empty;
    public string SourceUrl { get; init; } = string.Empty;
    public long FileSize { get; init; }
    public int IconCount { get; init; }
    public string? ExtractPath { get; init; }
    public string? ContentHash { get; init; }
    public bool IsCurrent { get; init; }
    public DateTime DownloadedAt { get; init; }

    public override string ToString() =>
        $"{VersionTag} / {IconCount} 件 / {DownloadedAt:yyyy-MM-dd HH:mm}";
}

/// <summary>アイコン 1 件。SVG 本文を DB に持つため、展開先が失われても構成図を再描画できる。</summary>
public sealed class IconItem
{
    public int IconId { get; init; }
    public int PackageId { get; init; }
    public string FileName { get; init; } = string.Empty;
    public string? IconFolder { get; init; }
    public string? IconNumber { get; init; }
    public string IconKey { get; init; } = string.Empty;
    public string IconTitle { get; init; } = string.Empty;
    public string? SvgContent { get; init; }
    public string? FilePath { get; init; }
    public string? ContentHash { get; init; }

    public override string ToString() => IconTitle;
}

/// <summary>更新処理（サービス／価格／アイコン）の実行記録。</summary>
public sealed class UpdateLogEntry
{
    public long LogId { get; init; }
    public string UpdateType { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public DateTime StartedAt { get; init; }
    public DateTime? FinishedAt { get; init; }
    public int AddedCount { get; init; }
    public int UpdatedCount { get; init; }
    public int SkippedCount { get; init; }
    public string? Message { get; init; }

    public TimeSpan? Duration => FinishedAt is null ? null : FinishedAt.Value - StartedAt;
}

public static class UpdateTypes
{
    public const string ServiceCatalog = "service";
    public const string Price = "price";
    public const string Icon = "icon";
}

public static class UpdateStatuses
{
    public const string Success = "success";
    public const string Partial = "partial";
    public const string Failed = "failed";
    public const string Canceled = "canceled";
}
