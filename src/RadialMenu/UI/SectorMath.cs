using System.Windows;

namespace RadialMenu.UI;

public static class SectorMath
{
    /// <summary>
    /// Индекс сектора по смещению курсора от центра (экранные координаты, Y вниз).
    /// Сектор 0 смотрит вверх, далее по часовой стрелке. -1 — мёртвая зона.
    /// </summary>
    public static int Hit(double dx, double dy, int count, double deadZone)
    {
        if (count <= 0) return -1;
        if (dx * dx + dy * dy < deadZone * deadZone) return -1;
        double angle = Math.Atan2(dx, -dy);
        if (angle < 0) angle += 2 * Math.PI;
        double sector = 2 * Math.PI / count;
        return (int)Math.Floor((angle + sector / 2) / sector) % count;
    }

    /// <summary>Точка на окружности; угол 0 — вверх, по часовой стрелке.</summary>
    public static Point At(Point center, double angle, double radius) =>
        new(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle));
}
