using System.Windows;
using System.Windows.Media;

namespace PlantReport.Desktop.ZeroUI;

// Light Enterprise tokens from ZeroUI.React, paired with the adapted WPF badge.
internal static class StatusPalette
{
    internal static readonly Brush SuccessAccent = Frozen("#059669");
    internal static readonly Brush WarningAccent = Frozen("#D97706");
    internal static readonly Brush DangerAccent = Frozen("#DC2626");
    internal static readonly Brush TextMuted = Frozen("#475569");
    internal static readonly Pen BorderPen = CreateBorder();
    internal static readonly Typeface BoldTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private static SolidColorBrush Frozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private static Pen CreateBorder()
    {
        var pen = new Pen(Frozen("#E2E8F0"), 1);
        pen.Freeze();
        return pen;
    }
}
