// Adapted from ZeroUI ZStatusBadge, copyright (c) 2026 Phong Võ, MIT. See LICENSE.txt.
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;


namespace PlantReport.Desktop.ZeroUI
{
    public enum StatusLevel
    {
        Running,
        Standby,
        Fault,
        Offline
    }

    /// <summary>
    /// Modern industrial status badge pill with LED indicator dot.
    /// </summary>
    public class ZStatusBadge : FrameworkElement
    {
        public static readonly DependencyProperty StatusProperty =
            DependencyProperty.Register(
                nameof(Status),
                typeof(StatusLevel),
                typeof(ZStatusBadge),
                new FrameworkPropertyMetadata(StatusLevel.Standby, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty StatusTextProperty =
            DependencyProperty.Register(
                nameof(StatusText),
                typeof(string),
                typeof(ZStatusBadge),
                new FrameworkPropertyMetadata("Connecting", FrameworkPropertyMetadataOptions.AffectsRender));

        public StatusLevel Status
        {
            get => (StatusLevel)GetValue(StatusProperty);
            set => SetValue(StatusProperty, value);
        }

        public string StatusText
        {
            get => (string)GetValue(StatusTextProperty);
            set => SetValue(StatusTextProperty, value);
        }

        public ZStatusBadge()
        {
            Height = 26;
            MinWidth = 80;

        }

        private static FormattedText CreateFormattedText(string text, Typeface typeface, double fontSize, Brush brush, double pixelsPerDip = 1.0)
        {
            return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, fontSize, brush, pixelsPerDip);
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);

            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 1 || h <= 1) return;

            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

            (Brush dotBrush, Brush bgBrush, Brush textBrush) = Status switch
            {
                StatusLevel.Running => (StatusPalette.SuccessAccent, new SolidColorBrush(Color.FromArgb(30, 166, 227, 161)), StatusPalette.SuccessAccent),
                StatusLevel.Standby => (StatusPalette.WarningAccent, new SolidColorBrush(Color.FromArgb(30, 249, 226, 175)), StatusPalette.WarningAccent),
                StatusLevel.Fault => (StatusPalette.DangerAccent, new SolidColorBrush(Color.FromArgb(30, 243, 139, 168)), StatusPalette.DangerAccent),
                _ => (StatusPalette.TextMuted, new SolidColorBrush(Color.FromArgb(30, 100, 116, 139)), StatusPalette.TextMuted)
            };

            // Pill container
            dc.DrawRoundedRectangle(bgBrush, StatusPalette.BorderPen, new Rect(0.5, 0.5, w - 1, h - 1), h / 2.0, h / 2.0);

            // LED Dot
            double dotRadius = 3.5;
            double dotX = 12;
            double dotY = h / 2.0;
            dc.DrawEllipse(dotBrush, null, new Point(dotX, dotY), dotRadius, dotRadius);

            // Text
            string display = string.IsNullOrEmpty(StatusText) ? Status.ToString() : StatusText;
            var ft = CreateFormattedText(display, StatusPalette.BoldTypeface, 11.0, textBrush, dpi);
            dc.DrawText(ft, new Point(dotX + dotRadius + 6, dotY - ft.Height / 2.0));
        }
    

}
}
