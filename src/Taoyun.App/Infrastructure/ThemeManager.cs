using System.Windows;
using System.Windows.Media;

namespace Taoyun.App.Infrastructure;

/// <summary>主题切换：直接替换应用级画刷资源，所有 DynamicResource 引用即时刷新。</summary>
public static class ThemeManager
{
    private static readonly Dictionary<string, string> Light = new()
    {
        ["BgBrush"] = "#EFF2EC", ["SurfaceBrush"] = "#FBFCF8", ["Surface2Brush"] = "#F2F5EE",
        ["InkBrush"] = "#172A25", ["MutedBrush"] = "#5C7068", ["FaintBrush"] = "#91A29A",
        ["PrimaryBrush"] = "#C25A37", ["PrimaryHoverBrush"] = "#A44424", ["PrimarySoftBrush"] = "#F7E3D7",
        ["AmberBrush"] = "#C4923A", ["AmberSoftBrush"] = "#F7EFDC",
        ["RoseBrush"] = "#C0564E", ["RoseSoftBrush"] = "#F9E6E2", ["VioletBrush"] = "#6F6BA8",
        ["TealBrush"] = "#1F7A6B", ["TealSoftBrush"] = "#DDEFE8",
        ["LineBrush"] = "#DCE4DB", ["LineStrongBrush"] = "#C7D3C9", ["TrackBrush"] = "#E7EDE5",
        ["SelectionBrush"] = "#59C25A37",
        ["HoleClosedBrush"] = "#F6E3C2", ["HoleOpenBrush"] = "#221610", ["HoleStrokeBrush"] = "#8A5636",
        ["BoardBackBrush"] = "#F5EDDC", ["BoardBackLineBrush"] = "#DACAB0",
    };

    private static readonly Dictionary<string, string> Dark = new()
    {
        ["BgBrush"] = "#0C1412", ["SurfaceBrush"] = "#15201C", ["Surface2Brush"] = "#1B2924",
        ["InkBrush"] = "#ECF3EF", ["MutedBrush"] = "#9CB0A8", ["FaintBrush"] = "#62776F",
        ["PrimaryBrush"] = "#E5855C", ["PrimaryHoverBrush"] = "#F09A73", ["PrimarySoftBrush"] = "#3A251C",
        ["AmberBrush"] = "#E5A64B", ["AmberSoftBrush"] = "#382D1B",
        ["RoseBrush"] = "#E27D7D", ["RoseSoftBrush"] = "#3A2523", ["VioletBrush"] = "#8A9EDB",
        ["TealBrush"] = "#5AC7B1", ["TealSoftBrush"] = "#16362F",
        ["LineBrush"] = "#24332E", ["LineStrongBrush"] = "#334840", ["TrackBrush"] = "#22312C",
        ["SelectionBrush"] = "#59E5855C",
        ["HoleClosedBrush"] = "#F3DEBC", ["HoleOpenBrush"] = "#120B07", ["HoleStrokeBrush"] = "#B37A54",
        ["BoardBackBrush"] = "#2A231B", ["BoardBackLineBrush"] = "#443A2D",
    };

    public static bool IsDark { get; private set; }

    public static void Apply(bool dark)
    {
        IsDark = dark;
        var map = dark ? Dark : Light;
        var res = System.Windows.Application.Current?.Resources;
        if (res is null) return;
        foreach (var (key, hex) in map)
            res[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        res["BrandGradientBrush"] = dark
            ? new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#0E2A24"), (Color)ColorConverter.ConvertFromString("#1A4D42"), 45)
            : new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#10362E"), (Color)ColorConverter.ConvertFromString("#226A5A"), 45);
    }

    public static Brush Resolve(string key)
        => System.Windows.Application.Current?.TryFindResource(key) as Brush ?? Brushes.Transparent;
}
