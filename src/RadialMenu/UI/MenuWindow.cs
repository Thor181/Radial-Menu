using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using RadialMenu.Interop;

namespace RadialMenu.UI;

/// <summary>
/// Прозрачное окно поверх всех окон: не активируется, не ловит клики.
/// Выбор сектора — по направлению курсора от точки, где открылось меню.
/// </summary>
internal sealed class MenuWindow : Window
{
    private const double Pad = 12;

    private readonly RingView ring = new();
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
        Content = ring;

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

    /// <summary>Создаёт HWND заранее, чтобы первое открытие было мгновенным.</summary>
    public void Prepare() => new WindowInteropHelper(this).EnsureHandle();

    public void SetItems(IReadOnlyList<RingItemVisual> items, double outerRadius, double deadZone)
    {
        ring.Items = items;
        ring.OuterRadius = outerRadius;
        ring.DeadZone = deadZone;
        Width = Height = 2 * (outerRadius + Pad);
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
        ring.Overlay = null;
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;
        Hide();
    }

    private void Place(Native.RECT monitor)
    {
        int size = (int)Math.Round(Width * dpiScale);
        Move(monitor, size, size);
        // После переезда на монитор с другим DPI WPF сам меняет размер окна — подравниваем по факту.
        if (Native.GetWindowRect(hwnd, out var r))
        {
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            if (w != size || h != size) Move(monitor, w, h);
        }
    }

    private void Move(Native.RECT m, int w, int h)
    {
        int x = Clamp(start.X - w / 2, m.Left, m.Right - w);
        int y = Clamp(start.Y - h / 2, m.Top, m.Bottom - h);
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    private static int Clamp(int v, int min, int max) => max < min ? min : Math.Clamp(v, min, max);
}
