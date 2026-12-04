namespace CarlaHost.Core;

/// <summary>起動時のウィンドウの大きさを、画面の作業領域（タスクバーを除いた所）に収める。</summary>
public static class WindowFit
{
    /// <summary>作業領域の端から空ける幅（DIP）。</summary>
    public const double Margin = 16;

    /// <summary>
    /// 既定の大きさが作業領域に収まらなければ縮める。最小の大きさも作業領域を超えないようにする。
    /// 値はどれも DIP（WPF の単位）。
    /// </summary>
    public static (double Width, double Height, double MinWidth, double MinHeight) Fit(
        double width, double height, double minWidth, double minHeight, double areaWidth, double areaHeight)
    {
        double maxW = Math.Max(1, areaWidth - Margin * 2);
        double maxH = Math.Max(1, areaHeight - Margin * 2);
        double minW = Math.Min(minWidth, maxW);
        double minH = Math.Min(minHeight, maxH);
        return (Math.Clamp(width, minW, maxW), Math.Clamp(height, minH, maxH), minW, minH);
    }
}
