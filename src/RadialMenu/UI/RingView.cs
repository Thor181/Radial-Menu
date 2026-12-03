using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace RadialMenu.UI;

public sealed class RingItemVisual
{
    public string Label { get; init; } = "";
    public ImageSource? Image { get; init; }
    /// <summary>Символ глифа (уже как char-строка).</summary>
    public string? Glyph { get; init; }
}

/// <summary>Рисует радиальное меню целиком через OnRender.</summary>
public sealed class RingView : FrameworkElement
{
    private static readonly Brush RingFill = Frozen(new SolidColorBrush(Color.FromArgb(0xE6, 0x1F, 0x1F, 0x22)));
    private static readonly Brush CenterFill = Frozen(new SolidColorBrush(Color.FromArgb(0xF2, 0x16, 0x16, 0x18)));
    private static readonly Brush HighlightFill = Frozen(new SolidColorBrush(Color.FromArgb(0xE6, 0x3A, 0x86, 0xFF)));
    private static readonly Brush TextBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xFF, 0xF2, 0xF2, 0xF2)));
    private static readonly Brush DimTextBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)));
    private static readonly Pen BorderPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 1));
    private static readonly Pen SeparatorPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)), 1));

    private static readonly Typeface LabelFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface CenterFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly Typeface IconFace = new(IconFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private int highlighted = -1;
    private string? overlay;

    public IReadOnlyList<RingItemVisual> Items { get; set; } = [];
    public double OuterRadius { get; set; } = 150;
    public double DeadZone { get; set; } = 40;

    /// <summary>Временный текст в центре (например, уровень яркости); важнее подписи выбранного сектора.</summary>
    public string? Overlay
    {
        get => overlay;
        set
        {
            if (overlay == value) return;
            overlay = value;
            InvalidateVisual();
        }
    }

    public int Highlighted
    {
        get => highlighted;
        set
        {
            if (highlighted == value) return;
            highlighted = value;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        int n = Items.Count;
        if (n == 0) return;

        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double outer = OuterRadius;
        double inner = Math.Max(DeadZone, outer * 0.4);
        double sector = 2 * Math.PI / n;

        dc.DrawEllipse(RingFill, BorderPen, c, outer, outer);

        if (highlighted >= 0 && highlighted < n)
            dc.DrawGeometry(HighlightFill, null, SectorGeometry(c, inner, outer, highlighted * sector - sector / 2, highlighted * sector + sector / 2));

        for (int i = 0; i < n; i++)
        {
            double a = i * sector - sector / 2;
            dc.DrawLine(SeparatorPen, SectorMath.At(c, a, inner), SectorMath.At(c, a, outer));
        }

        dc.DrawEllipse(CenterFill, BorderPen, c, inner, inner);

        double mid = (inner + outer) / 2;
        double iconSize = Math.Clamp(outer * 0.19, 18, 48);
        double labelSize = Math.Clamp(outer * 0.075, 9, 15);
        double chord = Math.Min(2 * mid * Math.Sin(Math.Min(sector, Math.PI) / 2), outer - inner) * 0.95;

        for (int i = 0; i < n; i++)
        {
            var item = Items[i];
            var p = SectorMath.At(c, i * sector, mid);
            double iconTop = p.Y - iconSize / 2 - labelSize * 0.6;

            if (item.Image is not null)
            {
                dc.DrawImage(item.Image, new Rect(p.X - iconSize / 2, iconTop, iconSize, iconSize));
            }
            else if (!string.IsNullOrEmpty(item.Glyph))
            {
                var g = new FormattedText(item.Glyph, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, IconFace, iconSize * 0.85, TextBrush, dip);
                dc.DrawText(g, new Point(p.X - g.Width / 2, iconTop + (iconSize - g.Height) / 2));
            }

            if (!string.IsNullOrEmpty(item.Label) && chord > 10)
            {
                var t = new FormattedText(item.Label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, LabelFace, labelSize, i == highlighted ? TextBrush : DimTextBrush, dip)
                {
                    MaxTextWidth = chord,
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis,
                    TextAlignment = TextAlignment.Center,
                };
                dc.DrawText(t, new Point(p.X - chord / 2, iconTop + iconSize + 2));
            }
        }

        string? centerText = !string.IsNullOrEmpty(overlay) ? overlay
            : highlighted >= 0 && highlighted < n ? Items[highlighted].Label
            : null;
        if (!string.IsNullOrEmpty(centerText))
        {
            double w = inner * 1.6;
            var t = new FormattedText(centerText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, CenterFace, Math.Clamp(outer * 0.09, 11, 18), TextBrush, dip)
            {
                MaxTextWidth = w,
                MaxLineCount = 3,
                Trimming = TextTrimming.CharacterEllipsis,
                TextAlignment = TextAlignment.Center,
            };
            dc.DrawText(t, new Point(c.X - w / 2, c.Y - t.Height / 2));
        }
    }

    private static Geometry SectorGeometry(Point c, double inner, double outer, double a1, double a2)
    {
        bool large = a2 - a1 > Math.PI;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(SectorMath.At(c, a1, outer), isFilled: true, isClosed: true);
            ctx.ArcTo(SectorMath.At(c, a2, outer), new Size(outer, outer), 0, large, SweepDirection.Clockwise, true, true);
            ctx.LineTo(SectorMath.At(c, a2, inner), true, true);
            ctx.ArcTo(SectorMath.At(c, a1, inner), new Size(inner, inner), 0, large, SweepDirection.Counterclockwise, true, true);
        }
        g.Freeze();
        return g;
    }

    private static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}
