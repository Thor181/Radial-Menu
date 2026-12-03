using System.Runtime.InteropServices;
using System.Text;

namespace RadialMenu.Interop;

internal static class Fullscreen
{
    private static readonly string[] ShellClasses = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd"];

    /// <summary>
    /// true, если активное окно целиком закрывает свой монитор (игры, F11 в браузере, видео во весь экран).
    /// Рабочий стол, панель задач и обычные развёрнутые окна с заголовком не считаются.
    /// </summary>
    public static bool IsForegroundFullscreen()
    {
        var hwnd = Native.GetForegroundWindow();
        if (hwnd == IntPtr.Zero || hwnd == Native.GetDesktopWindow() || hwnd == Native.GetShellWindow())
            return false;

        var sb = new StringBuilder(64);
        Native.GetClassName(hwnd, sb, sb.Capacity);
        if (ShellClasses.Contains(sb.ToString())) return false;

        if (!Native.GetWindowRect(hwnd, out var r)) return false;

        var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfo(Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST), ref mi))
            return false;

        var m = mi.rcMonitor;
        bool covers = r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
        if (!covers) return false;

        // Развёрнутое обычное окно при автоскрытии панели задач тоже закрывает весь монитор — его не считаем.
        long style = Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE).ToInt64();
        bool hasCaption = (style & Native.WS_CAPTION) == Native.WS_CAPTION;
        return !(hasCaption && Native.IsZoomed(hwnd));
    }
}
