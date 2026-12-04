using System.Globalization;
using System.Windows;
using System.Windows.Media;
using RadialMenu.Media;

namespace RadialMenu.UI;

/// <summary>Карточка «сейчас играет»: обложка, название, исполнитель и таймлайн.</summary>
public sealed class MediaCard : FrameworkElement
{
    public const double CardWidth = 320;
    public const double CardHeight = 104;

    private const double Pad = 12;
    private const double Thumb = 56;

    private static readonly Brush CardFill = Frozen(new SolidColorBrush(Color.FromArgb(0xE6, 0x1F, 0x1F, 0x22)));
    private static readonly Brush ThumbFill = Frozen(new SolidColorBrush(Color.FromArgb(0xFF, 0x2C, 0x2C, 0x30)));
    private static readonly Brush TrackFill = Frozen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush ProgressFill = Frozen(new SolidColorBrush(Color.FromArgb(0xFF, 0x3A, 0x86, 0xFF)));
    private static readonly Brush TextBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xFF, 0xF2, 0xF2, 0xF2)));
    private static readonly Brush DimTextBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush FaintTextBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)));
    private static readonly Pen BorderPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 1));

    private static readonly Typeface TitleFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface TextFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface IconFace = new(RingView.IconFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private MediaSnapshot? media;

    public MediaCard()
    {
        Width = CardWidth;
        Height = CardHeight;
    }

    public MediaSnapshot? Media
    {
        get => media;
        set
        {
            media = value;
            Visibility = value is null ? Visibility.Hidden : Visibility.Visible;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var m = media;
        if (m is null) return;

        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRoundedRectangle(CardFill, BorderPen, new Rect(0.5, 0.5, w - 1, h - 1), 12, 12);

        // Обложка
        var thumbRect = new Rect(Pad, Pad, Thumb, Thumb);
        if (m.Thumbnail is not null)
        {
            dc.PushClip(new RectangleGeometry(thumbRect, 6, 6));
            dc.DrawImage(m.Thumbnail, Fill(m.Thumbnail, thumbRect));
            dc.Pop();
        }
        else
        {
            dc.DrawRoundedRectangle(ThumbFill, null, thumbRect, 6, 6);
            var g = Text("", IconFace, 24, DimTextBrush, dip);
            dc.DrawText(g, new Point(thumbRect.X + (Thumb - g.Width) / 2, thumbRect.Y + (Thumb - g.Height) / 2));
        }

        // Текст
        double tx = Pad + Thumb + 12;
        double tw = w - tx - Pad;
        double y = Pad - 1;
        var title = Text(m.Title, TitleFace, 14, TextBrush, dip, tw);
        dc.DrawText(title, new Point(tx, y));
        y += title.Height;
        if (!string.IsNullOrEmpty(m.Artist))
        {
            var artist = Text(m.Artist, TextFace, 12, DimTextBrush, dip, tw);
            dc.DrawText(artist, new Point(tx, y));
            y += artist.Height;
        }
        if (!string.IsNullOrEmpty(m.App) && m.App != m.Title)
        {
            var app = Text(m.App, TextFace, 11, FaintTextBrush, dip, tw);
            dc.DrawText(app, new Point(tx, Math.Max(y + 1, Pad + Thumb - app.Height)));
        }

        // Таймлайн
        bool known = m.Duration > TimeSpan.Zero;
        var pos = m.PositionAt(DateTimeOffset.Now);
        var left = Text(known ? Format(pos, m.Duration) : "--:--", TextFace, 11, DimTextBrush, dip);
        var right = Text(known ? Format(m.Duration, m.Duration) : "--:--", TextFace, 11, DimTextBrush, dip);
        double lineY = h - Pad - 7;
        dc.DrawText(left, new Point(Pad, lineY - left.Height / 2));
        dc.DrawText(right, new Point(w - Pad - right.Width, lineY - right.Height / 2));

        double barX = Pad + Math.Max(left.Width, right.Width) + 10;
        double barW = w - 2 * barX;
        if (barW <= 0) return;
        const double barH = 4;
        dc.DrawRoundedRectangle(TrackFill, null, new Rect(barX, lineY - barH / 2, barW, barH), barH / 2, barH / 2);
        if (known)
        {
            double frac = Math.Clamp(pos.TotalSeconds / m.Duration.TotalSeconds, 0, 1);
            double fw = barW * frac;
            if (fw > 0)
                dc.DrawRoundedRectangle(ProgressFill, null, new Rect(barX, lineY - barH / 2, fw, barH), barH / 2, barH / 2);
            dc.DrawEllipse(TextBrush, null, new Point(barX + fw, lineY), 5, 5);
        }
    }

    /// <summary>Заполняет квадрат с обрезкой краёв (как UniformToFill).</summary>
    private static Rect Fill(ImageSource img, Rect r)
    {
        double iw = img.Width, ih = img.Height;
        if (iw <= 0 || ih <= 0) return r;
        double s = Math.Max(r.Width / iw, r.Height / ih);
        double w = iw * s, h = ih * s;
        return new Rect(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
    }

    private static string Format(TimeSpan t, TimeSpan total) =>
        total.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    private static FormattedText Text(string s, Typeface face, double size, Brush brush, double dip, double maxWidth = 0)
    {
        var t = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, dip);
        if (maxWidth > 0)
        {
            t.MaxTextWidth = maxWidth;
            t.MaxLineCount = 1;
            t.Trimming = TextTrimming.CharacterEllipsis;
        }
        return t;
    }

    private static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}
