namespace GcpConfigSim.Core.Rendering;

/// <summary>構成図の配色と文字サイズ。PNG と SVG の両方の描画で共有する。</summary>
public static class DiagramTheme
{
    public const string Background = "#FFFFFF";
    public const string TitleColor = "#1B2A38";
    public const string SubTitleColor = "#5A6B7B";

    public const string BandFill = "#F2F7FC";
    public const string BandStroke = "#C6D7E7";
    public const string BandLabel = "#2B4A6B";

    public const string SidebarFill = "#FAF5EE";
    public const string SidebarStroke = "#E0CBAA";
    public const string SidebarLabel = "#7A5A28";

    public const string NodeFill = "#FFFFFF";
    public const string NodeStroke = "#B7C6D6";
    public const string NodeLabel = "#1B2A38";
    public const string NodeSubLabel = "#69798A";
    public const string NodeCost = "#0F5C9E";

    public const string EdgeStroke = "#68809A";

    public const string LegendText = "#5A6B7B";
    public const string AccentBar = "#0078D4";

    public const double TitleFontSize = 21;
    public const double SubTitleFontSize = 12.5;
    public const double BandFontSize = 13;
    public const double NodeFontSize = 12;
    public const double NodeSubFontSize = 10.5;
    public const double CostFontSize = 12;
    public const double LegendFontSize = 11;

    public const string FontFamily = "Yu Gothic UI, Meiryo, Segoe UI, sans-serif";

    /// <summary>段ごとの帯色。落ち着いた寒色を段が下がるほどわずかに変える。</summary>
    public static string BandFillFor(int layer) => layer switch
    {
        0 => "#EEF6FD",
        1 => "#F1F6FB",
        2 => "#F2F8F5",
        3 => "#FAF6F1",
        4 => "#F5F2FA",
        _ => BandFill,
    };

    public static string BandStrokeFor(int layer) => layer switch
    {
        0 => "#BBD7F0",
        1 => "#C2D4E6",
        2 => "#BFDCCB",
        3 => "#E3D2BE",
        4 => "#D4C9E6",
        _ => BandStroke,
    };
}
