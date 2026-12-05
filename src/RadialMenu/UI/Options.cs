using System.Globalization;
using System.Windows;
using System.Windows.Data;
using RadialMenu.Config;

namespace RadialMenu.UI;

public sealed record Option(object Value, string Title);

/// <summary>Списки для выпадающих меню редактора.</summary>
public static class Options
{
    public static IReadOnlyList<Option> Actions { get; } =
    [
        new(ActionKind.Media, "Медиа-клавиша"),
        new(ActionKind.Launch, "Запустить программу или файл"),
        new(ActionKind.Url, "Открыть ссылку"),
        new(ActionKind.Command, "Выполнить команду"),
    ];

    public static IReadOnlyList<Option> MediaCommands { get; } =
    [
        new(MediaCommand.PlayPause, "Play / Pause"),
        new(MediaCommand.NextTrack, "Следующий трек"),
        new(MediaCommand.PreviousTrack, "Предыдущий трек"),
        new(MediaCommand.VolumeUp, "Громкость +"),
        new(MediaCommand.VolumeDown, "Громкость −"),
        new(MediaCommand.Mute, "Выключить звук"),
    ];

    public static IReadOnlyList<Option> Shells { get; } =
    [
        new(ShellKind.PowerShell, "PowerShell"),
        new(ShellKind.Cmd, "Командная строка (cmd)"),
    ];

    public static IReadOnlyList<Option> Triggers { get; } =
    [
        new(MenuTrigger.CapsLock, "Удержание Caps Lock"),
        new(MenuTrigger.MiddleButton, "Удержание колеса мыши"),
        new(MenuTrigger.Both, "Caps Lock или колесо мыши"),
    ];

    public static IReadOnlyList<Option> WheelActions { get; } =
    [
        new(WheelAction.Volume, "Громкость"),
        new(WheelAction.Brightness, "Яркость монитора"),
        new(WheelAction.Tracks, "Переключение треков"),
        new(WheelAction.None, "Ничего (прокрутка как обычно)"),
    ];

    public static IReadOnlyList<Option> IconKinds { get; } =
    [
        new(IconKind.Auto, "Автоматически"),
        new(IconKind.Glyph, "Значок из набора"),
        new(IconKind.File, "Свой файл"),
    ];
}

/// <summary>Visible, если значение enum совпадает с параметром (можно несколько через |).</summary>
public sealed class EnumVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var name = value?.ToString();
        var options = (parameter as string ?? "").Split('|');
        return name is not null && options.Contains(name) ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
