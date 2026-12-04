using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using RadialMenu.Interop;
using RadialMenu.Media;

namespace RadialMenu.UI;

/// <summary>
/// Прозрачное окно поверх всех окон: не активируется, не ловит клики.
/// Выбор сектора — по направлению курсора от точки, где открылось меню.
/// </summary>
internal sealed class MenuWindow : Window
{
    private const double Pad = 12;
    /// <summary>Зазор между кольцом и карточкой медиа.</summary>
    private const double CardGap = 10;

    private readonly RingView ring = new();
    private readonly MediaCard card = new() { Visibility = Visibility.Hidden };
    private readonly Canvas root = new();
    private readonly DispatcherTimer cardTimer;
    private double ringBox;
    private readonly ScaleTransform scale = new(1, 1);
    private readonly DispatcherTimer poll;
    private readonly DispatcherTimer overlayTimer;
    private Native.POINT start;
    private double dpiScale = 1;
    private IntPtr hwnd;

    public MenuWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = 0;
        Top = 0;
        Title = "RadialMenu";

        ring.RenderTransformOrigin = new Point(0.5, 0.5);
        ring.RenderTransform = scale;
        root.Children.Add(ring);
        root.Children.Add(card);
        Content = root;

        cardTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        cardTimer.Tick += (_, _) => card.InvalidateVisual();

        poll = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) };
        poll.Tick += (_, _) => ring.Highlighted = ComputeSelection();

        overlayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        overlayTimer.Tick += (_, _) =>
        {
            overlayTimer.Stop();
            ring.Overlay = null;
        };

        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            long ex = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
            ex |= Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TRANSPARENT;
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
        };
    }

    /// <summary>Монитор, на котором открыто меню.</summary>
    public IntPtr Monitor { get; private set; }

    /// <summary>Ненадолго показывает текст в центре кольца.</summary>
    public void ShowOverlay(string text)
    {
        if (!IsVisible) return;
        ring.Overlay = text;
        overlayTimer.Stop();
        overlayTimer.Start();
    }

    /// <summary>Показывает карточку «сейчас играет» (null — скрыть).</summary>
    public void SetMedia(MediaSnapshot? media)
    {
        card.Media = media;
        if (media is not null && IsVisible) cardTimer.Start();
        else cardTimer.Stop();
    }

    /// <summary>Создаёт HWND заранее, чтобы первое открытие было мгновенным.</summary>
    public void Prepare() => new WindowInteropHelper(this).EnsureHandle();

    public void SetItems(IReadOnlyList<RingItemVisual> items, double outerRadius, double deadZone)
    {
        ring.Items = items;
        ring.OuterRadius = outerRadius;
        ring.DeadZone = deadZone;
        ringBox = 2 * (outerRadius + Pad);
        ring.Width = ring.Height = ringBox;
        // Место под карточку резервируется всегда: окно прозрачное и не ловит клики.
        Width = Math.Max(ringBox, MediaCard.CardWidth + 2 * Pad);
        Height = ringBox + CardGap + MediaCard.CardHeight + Pad;
        ring.Highlighted = -1;
        ring.InvalidateVisual();
    }

    public void ShowAtCursor()
    {
        Native.GetCursorPos(out start);
        var mon = Native.MonitorFromPoint(start, Native.MONITOR_DEFAULTTONEAREST);
        Monitor = mon;
        var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(mon, ref mi);
        dpiScale = Native.GetDpiForMonitor(mon, 0, out uint dpiX, out _) == 0 ? dpiX / 96.0 : 1.0;

        ring.Highlighted = -1;
        ring.Overlay = null;
        overlayTimer.Stop();
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;
        if (!IsVisible) Show();
        Place(mi.rcMonitor);

        var duration = TimeSpan.FromMilliseconds(100);
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.85, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.85, 1, duration) { EasingFunction = ease });

        poll.Start();
        if (card.Media is not null) cardTimer.Start();
    }

    /// <summary>Текущий выбранный сектор (-1 — мёртвая зона).</summary>
    public int ComputeSelection()
    {
        if (!Native.GetCursorPos(out var p)) return ring.Highlighted;
        double dx = (p.X - start.X) / dpiScale;
        double dy = (p.Y - start.Y) / dpiScale;
        return SectorMath.Hit(dx, dy, ring.Items.Count, ring.DeadZone);
    }

    public void HideMenu()
    {
        poll.Stop();
        overlayTimer.Stop();
        cardTimer.Stop();
        ring.Overlay = null;
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;
        Hide();
    }

    private void Place(Native.RECT monitor)
    {
        int w = (int)Math.Round(Width * dpiScale), h = (int)Math.Round(Height * dpiScale);
        Move(monitor, w, h);
        // После переезда на монитор с другим DPI WPF сам меняет размер окна — подравниваем по факту.
        if (Native.GetWindowRect(hwnd, out var r))
        {
            int aw = r.Right - r.Left, ah = r.Bottom - r.Top;
            if (aw != w || ah != h) Move(monitor, aw, ah);
        }
    }

    /// <summary>
    /// Кольцо — по центру курсора (в пределах монитора), карточка — под кольцом,
    /// а если снизу не хватает места — над ним.
    /// </summary>
    private void Move(Native.RECT m, int w, int h)
    {
        double s = w / Width; // фактический масштаб окна (после возможной смены DPI)
        int box = (int)Math.Round(ringBox * s);
        int ringX = Clamp(start.X - box / 2, m.Left, m.Right - box);
        int ringY = Clamp(start.Y - box / 2, m.Top, m.Bottom - box);

        int below = (int)Math.Round((CardGap + MediaCard.CardHeight) * s);
        bool cardBelow = ringY + box - (int)Math.Round(Pad * s) + below <= m.Bottom;

        int x = Clamp(ringX + box / 2 - w / 2, m.Left, m.Right - w);
        int y = cardBelow ? ringY : ringY - (h - box);

        double ringLeft = (ringX - x) / s, ringTop = (ringY - y) / s;
        Canvas.SetLeft(ring, ringLeft);
        Canvas.SetTop(ring, ringTop);
        Canvas.SetLeft(card, Math.Clamp(ringLeft + ringBox / 2 - MediaCard.CardWidth / 2, Pad, Width - Pad - MediaCard.CardWidth));
        Canvas.SetTop(card, cardBelow
            ? ringTop + ringBox - Pad + CardGap
            : ringTop + Pad - CardGap - MediaCard.CardHeight);

        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    private static int Clamp(int v, int min, int max) => max < min ? min : Math.Clamp(v, min, max);
}
