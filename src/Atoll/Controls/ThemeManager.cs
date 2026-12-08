using System.Windows;
using System.Windows.Media;
using Atoll.Models;

namespace Atoll.Controls;

public static class ThemeManager
{
    private static IslandThemePreset? _appliedPreset;

    public static void Apply(IslandThemePreset preset)
    {
        if (_appliedPreset == preset) return;
        var res = Application.Current?.Resources;
        if (res is null) return;
        _appliedPreset = preset;

        switch (preset)
        {
            case IslandThemePreset.Graphite:
                SetBrush(res, "IslandSurfaceBrush", Color.FromRgb(22, 22, 26));
                SetBrush(res, "IslandRimBrush", Color.FromArgb(42, 255, 255, 255));
                SetBrush(res, "CardSurfaceBrush", Color.FromRgb(34, 34, 40));
                SetBrush(res, "CardHoverBrush", Color.FromRgb(44, 44, 52));
                SetBrush(res, "CardBorderBrush", Color.FromArgb(34, 255, 255, 255));
                SetBrush(res, "CardBorderHoverBrush", Color.FromArgb(56, 255, 255, 255));
                SetBrush(res, "SubtlePillSurfaceBrush", Color.FromRgb(29, 29, 34));
                SetBrush(res, "InputSurfaceBrush", Color.FromRgb(30, 30, 36));
                break;

            case IslandThemePreset.FrostedDark:
                SetBrush(res, "IslandSurfaceBrush", Color.FromArgb(228, 16, 17, 21));
                SetBrush(res, "IslandRimBrush", Color.FromArgb(54, 255, 255, 255));
                SetBrush(res, "CardSurfaceBrush", Color.FromArgb(216, 34, 36, 44));
                SetBrush(res, "CardHoverBrush", Color.FromArgb(232, 46, 49, 60));
                SetBrush(res, "CardBorderBrush", Color.FromArgb(40, 255, 255, 255));
                SetBrush(res, "CardBorderHoverBrush", Color.FromArgb(64, 255, 255, 255));
                SetBrush(res, "SubtlePillSurfaceBrush", Color.FromArgb(196, 26, 28, 36));
                SetBrush(res, "InputSurfaceBrush", Color.FromArgb(205, 28, 30, 38));
                break;

            case IslandThemePreset.MidnightTint:
                SetBrush(res, "IslandSurfaceBrush", Color.FromRgb(9, 13, 24));
                SetBrush(res, "IslandRimBrush", Color.FromArgb(46, 130, 175, 255));
                SetBrush(res, "CardSurfaceBrush", Color.FromRgb(18, 25, 42));
                SetBrush(res, "CardHoverBrush", Color.FromRgb(26, 36, 58));
                SetBrush(res, "CardBorderBrush", Color.FromArgb(36, 130, 175, 255));
                SetBrush(res, "CardBorderHoverBrush", Color.FromArgb(64, 150, 195, 255));
                SetBrush(res, "SubtlePillSurfaceBrush", Color.FromRgb(14, 20, 34));
                SetBrush(res, "InputSurfaceBrush", Color.FromRgb(14, 20, 35));
                break;

            case IslandThemePreset.Obsidian:
            default:
                SetBrush(res, "IslandSurfaceBrush", Color.FromRgb(6, 6, 8));
                SetBrush(res, "IslandRimBrush", Color.FromArgb(32, 255, 255, 255));
                SetBrush(res, "CardSurfaceBrush", Color.FromRgb(24, 24, 28));
                SetBrush(res, "CardHoverBrush", Color.FromRgb(35, 35, 41));
                SetBrush(res, "CardBorderBrush", Color.FromArgb(26, 255, 255, 255));
                SetBrush(res, "CardBorderHoverBrush", Color.FromArgb(46, 255, 255, 255));
                SetBrush(res, "SubtlePillSurfaceBrush", Color.FromRgb(19, 19, 23));
                SetBrush(res, "InputSurfaceBrush", Color.FromRgb(21, 21, 25));
                break;
        }
    }

    private static void SetBrush(ResourceDictionary res, string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        res[key] = brush;
    }
}
