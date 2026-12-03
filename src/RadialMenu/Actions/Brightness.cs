using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;

namespace RadialMenu.Actions;

/// <summary>
/// Яркость монитора: внешние мониторы — через DDC/CI (dxva2), встроенный экран ноутбука — через WMI.
/// Вызовы медленные (десятки миллисекунд), поэтому работа идёт в фоне, а быстрые щелчки колеса складываются.
/// </summary>
internal static class Brightness
{
    private static readonly object Gate = new();
    private static int pendingDelta;
    private static IntPtr pendingMonitor;
    private static bool running;

    /// <summary>Кэш текущей яркости, чтобы не читать её с монитора на каждый щелчок.</summary>
    private static readonly Dictionary<IntPtr, (int Value, long Ticks)> Cache = new();
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(3);
    /// <summary>Мониторы, которые не ответили по DDC/CI (обычно встроенный экран).</summary>
    private static readonly HashSet<IntPtr> NoDdc = [];

    /// <summary>Новая яркость в процентах. Приходит из фонового потока.</summary>
    public static event Action<int>? Changed;

    /// <summary>Яркость поменять не удалось. Приходит из фонового потока.</summary>
    public static event Action? Failed;

    /// <param name="hMonitor">Монитор, яркость которого меняем (тот, где открыто меню).</param>
    /// <param name="deltaPercent">Изменение в процентах.</param>
    public static void Adjust(IntPtr hMonitor, int deltaPercent)
    {
        lock (Gate)
        {
            if (pendingMonitor != hMonitor) pendingDelta = 0;
            pendingMonitor = hMonitor;
            pendingDelta += deltaPercent;
            if (running) return;
            running = true;
        }
        Task.Run(Worker);
    }

    private static void Worker()
    {
        while (true)
        {
            int delta;
            IntPtr monitor;
            lock (Gate)
            {
                if (pendingDelta == 0)
                {
                    running = false;
                    return;
                }
                delta = pendingDelta;
                monitor = pendingMonitor;
                pendingDelta = 0;
            }

            try
            {
                int? value = TryDdc(monitor, delta) ?? TryWmi(monitor, delta);
                if (value is int v) Changed?.Invoke(v);
                else Failed?.Invoke();
            }
            catch (Exception ex)
            {
                Logger.Error("Не удалось изменить яркость", ex);
                Failed?.Invoke();
            }
        }
    }

    private static bool TryCached(IntPtr monitor, out int value)
    {
        value = 0;
        if (!Cache.TryGetValue(monitor, out var c)) return false;
        if (Stopwatch.GetElapsedTime(c.Ticks) > CacheTtl) return false;
        value = c.Value;
        return true;
    }

    // --- DDC/CI ---

    private static int? TryDdc(IntPtr monitor, int delta)
    {
        if (NoDdc.Contains(monitor)) return null;
        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(monitor, out uint count) || count == 0)
        {
            NoDdc.Add(monitor);
            return null;
        }

        var physical = new PHYSICAL_MONITOR[count];
        if (!GetPhysicalMonitorsFromHMONITOR(monitor, count, physical))
        {
            NoDdc.Add(monitor);
            return null;
        }

        try
        {
            int? result = null;
            foreach (var pm in physical)
            {
                if (!GetMonitorBrightness(pm.hPhysicalMonitor, out uint min, out uint cur, out uint max) || max <= min)
                    continue;

                int range = (int)(max - min);
                int percent = TryCached(monitor, out var cached) ? cached : (int)Math.Round((cur - min) * 100.0 / range);
                int target = Math.Clamp(percent + delta, 0, 100);
                uint raw = min + (uint)Math.Round(target * range / 100.0);
                if (SetMonitorBrightness(pm.hPhysicalMonitor, raw))
                    result = target;
            }

            if (result is int r) Cache[monitor] = (r, Stopwatch.GetTimestamp());
            else NoDdc.Add(monitor);
            return result;
        }
        finally
        {
            DestroyPhysicalMonitors(count, physical);
        }
    }

    // --- WMI (встроенный экран) ---

    private static int? TryWmi(IntPtr monitor, int delta)
    {
        int current;
        if (!TryCached(monitor, out current))
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE");
            int? found = null;
            try
            {
                foreach (ManagementObject o in searcher.Get())
                    using (o)
                        found ??= Convert.ToInt32(o["CurrentBrightness"]);
            }
            catch (ManagementException)
            {
                return null; // экран не поддерживает управление яркостью
            }
            if (found is not int f) return null;
            current = f;
        }

        int target = Math.Clamp(current + delta, 0, 100);
        using var cls = new ManagementClass(@"root\WMI", "WmiMonitorBrightnessMethods", null);
        bool ok = false;
        try
        {
            foreach (ManagementObject o in cls.GetInstances())
                using (o)
                {
                    o.InvokeMethod("WmiSetBrightness", [(uint)1, (byte)target]);
                    ok = true;
                }
        }
        catch (ManagementException)
        {
            return null;
        }

        if (!ok) return null;
        Cache[monitor] = (target, Stopwatch.GetTimestamp());
        return target;
    }

    // --- dxva2 ---

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szPhysicalMonitorDescription;
    }

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetMonitorBrightness(IntPtr hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool SetMonitorBrightness(IntPtr hMonitor, uint dwNewBrightness);
}
