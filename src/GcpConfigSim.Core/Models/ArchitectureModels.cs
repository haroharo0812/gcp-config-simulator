namespace GcpConfigSim.Core.Models;

/// <summary>保存された構成（構成図 1 枚）。</summary>
public sealed class Architecture
{
    public int ArchitectureId { get; set; }
    public string ArchitectureName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int? RegionId { get; set; }
    public string? RegionLabel { get; set; }
    public string? ArmRegionName { get; set; }
    public string CurrencyCode { get; set; } = Currencies.Display;

    /// <summary>併記する基準通貨。Google Cloud の定価は USD 建てなので既定は USD。</summary>
    public string BaseCurrencyCode { get; set; } = Currencies.Base;

    public string LayoutMode { get; set; } = LayoutModes.Layered;
    public int CanvasWidth { get; set; } = 1600;
    public int CanvasHeight { get; set; } = 1000;
    public decimal MonthlyTotal { get; set; }

    /// <summary>基準通貨での月額合計。</summary>
    public decimal BaseMonthlyTotal { get; set; }

    /// <summary>表示通貨と基準通貨が同じときは併記しない。</summary>
    public bool ShowBaseCurrency =>
        !string.Equals(CurrencyCode, BaseCurrencyCode, StringComparison.OrdinalIgnoreCase);

    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<ArchitectureNode> Nodes { get; } = new();
    public List<ArchitectureEdge> Edges { get; } = new();

    public override string ToString() => ArchitectureName;
}

public static class LayoutModes
{
    /// <summary>カテゴリの階層ごとに帯を作る既定レイアウト。</summary>
    public const string Layered = "layered";

    /// <summary>階層を無視して等幅で並べるレイアウト。</summary>
    public const string Grid = "grid";
}

/// <summary>構成図上の 1 ノード（配置した 1 サービス）。</summary>
public sealed class ArchitectureNode
{
    public int NodeId { get; set; }
    public int ArchitectureId { get; set; }
    public int ServiceId { get; set; }
    public string NodeLabel { get; set; } = string.Empty;
    public int LayerNo { get; set; }
    public int SeqNo { get; set; }
    public int PosX { get; set; }
    public int PosY { get; set; }
    public int Width { get; set; } = DiagramMetrics.NodeWidth;
    public int Height { get; set; } = DiagramMetrics.NodeHeight;
    public decimal Quantity { get; set; } = 1m;
    public decimal MonthlyUnits { get; set; } = 1m;
    public decimal UnitPrice { get; set; }

    /// <summary>基準通貨での単価。</summary>
    public decimal BaseUnitPrice { get; set; }

    public string? UnitOfMeasure { get; set; }
    public string? SkuName { get; set; }
    public decimal MonthlyCost { get; set; }

    /// <summary>基準通貨での月額。</summary>
    public decimal BaseMonthlyCost { get; set; }

    public int? IconId { get; set; }
    public string? Note { get; set; }

    /// <summary>描画にのみ使う補助情報。DB には保持しない。</summary>
    public string? CategoryName { get; set; }

    /// <summary>描画にのみ使う補助情報。DB には保持しない。</summary>
    public string? IconKey { get; set; }

    public int CenterX => PosX + Width / 2;
    public int CenterY => PosY + Height / 2;
    public int Bottom => PosY + Height;
    public int Right => PosX + Width;

    public override string ToString() => NodeLabel;
}

/// <summary>ノード間の接続線。</summary>
public sealed class ArchitectureEdge
{
    public int EdgeId { get; set; }
    public int ArchitectureId { get; set; }
    public int FromNodeId { get; set; }
    public int ToNodeId { get; set; }
    public string? EdgeLabel { get; set; }
    public string EdgeStyle { get; set; } = EdgeStyles.Solid;

    /// <summary>永続化前のノード識別子。レイアウト直後は NodeId が未採番なので SeqNo で結ぶ。</summary>
    public int FromSeq { get; set; }

    /// <summary>永続化前のノード識別子。</summary>
    public int ToSeq { get; set; }
}

public static class EdgeStyles
{
    public const string Solid = "solid";
    public const string Dashed = "dashed";
}

/// <summary>エクスポート履歴 1 件。</summary>
public sealed class ArchitectureExport
{
    public int ExportId { get; init; }
    public int ArchitectureId { get; init; }
    public string ExportFormat { get; init; } = "PNG";
    public string FilePath { get; init; } = string.Empty;
    public long FileSize { get; init; }
    public DateTime ExportedAt { get; init; }
}

/// <summary>構成一覧に表示するサマリー。</summary>
public sealed class ArchitectureSummary
{
    public int ArchitectureId { get; init; }
    public string ArchitectureName { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string CurrencyCode { get; init; } = Currencies.Display;
    public string BaseCurrencyCode { get; init; } = Currencies.Base;
    public string LayoutMode { get; init; } = LayoutModes.Layered;
    public decimal MonthlyTotal { get; init; }
    public decimal BaseMonthlyTotal { get; init; }
    public string? RegionLabel { get; init; }
    public string? ArmRegionName { get; init; }
    public int NodeCount { get; init; }
    public int EdgeCount { get; init; }
    public int ExportCount { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}

/// <summary>構成図の寸法定数。レイアウト計算とレンダラーで共有する。</summary>
public static class DiagramMetrics
{
    public const int NodeWidth = 190;
    public const int NodeHeight = 116;
    public const int NodeGapX = 24;
    public const int NodeGapY = 22;
    public const int IconSize = 40;

    public const int CanvasMargin = 36;
    public const int TitleHeight = 74;
    public const int BandLabelHeight = 30;
    public const int BandPadding = 16;
    public const int BandGap = 44;

    public const int SidebarWidth = 246;
    public const int SidebarGap = 32;

    public const int LegendHeight = 54;

    /// <summary>横並びの最大列数。これを超えると折り返す。</summary>
    public const int MaxColumns = 5;
}
