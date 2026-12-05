using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace RadialMenu.Config;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
}

public enum ActionKind { Media, Launch, Url, Command }

public enum MediaCommand { PlayPause, NextTrack, PreviousTrack, VolumeUp, VolumeDown, Mute }

public enum ShellKind { PowerShell, Cmd }

public enum IconKind { Auto, Glyph, File }

/// <summary>Что делает колесо мыши, пока меню открыто.</summary>
public enum WheelAction { None, Volume, Brightness, Tracks }

/// <summary>Чем открывается меню.</summary>
public enum MenuTrigger { CapsLock, MiddleButton, Both }

public sealed class MenuItemConfig : ObservableObject
{
    private string label = "";
    private ActionKind action;
    private MediaCommand media;
    private string path = "";
    private string arguments = "";
    private string workingDirectory = "";
    private string url = "";
    private ShellKind shell;
    private string command = "";
    private bool showWindow;
    private IconKind iconKind;
    private string glyph = "";
    private string iconPath = "";

    public string Label { get => label; set => Set(ref label, value ?? ""); }
    public ActionKind Action { get => action; set => Set(ref action, value); }

    // Media
    public MediaCommand Media { get => media; set => Set(ref media, value); }

    // Launch
    public string Path { get => path; set => Set(ref path, value ?? ""); }
    public string Arguments { get => arguments; set => Set(ref arguments, value ?? ""); }
    public string WorkingDirectory { get => workingDirectory; set => Set(ref workingDirectory, value ?? ""); }

    // Url
    public string Url { get => url; set => Set(ref url, value ?? ""); }

    // Command
    public ShellKind Shell { get => shell; set => Set(ref shell, value); }
    public string Command { get => command; set => Set(ref command, value ?? ""); }
    public bool ShowWindow { get => showWindow; set => Set(ref showWindow, value); }

    // Icon
    public IconKind IconKind { get => iconKind; set => Set(ref iconKind, value); }
    /// <summary>Hex-код глифа Segoe Fluent Icons, например "E768".</summary>
    public string Glyph { get => glyph; set => Set(ref glyph, value ?? ""); }
    public string IconPath { get => iconPath; set => Set(ref iconPath, value ?? ""); }

    /// <summary>Зарезервировано под подменю (пока не используется).</summary>
    public List<MenuItemConfig>? Children { get; set; }

    public static MenuItemConfig MediaItem(string label, MediaCommand cmd) =>
        new() { Label = label, Action = ActionKind.Media, Media = cmd };

    public static MenuItemConfig LaunchItem(string label, string path) =>
        new() { Label = label, Action = ActionKind.Launch, Path = path };
}

public sealed class AppConfig : ObservableObject
{
    public const int MinItems = 2;
    public const int MaxItems = 12;

    private MenuTrigger trigger = MenuTrigger.CapsLock;
    private int holdThresholdMs = 300;
    private double outerRadius = 150;
    private double deadZoneRadius = 40;
    private bool autostart;
    private bool runAsAdmin;
    private WheelAction wheelAction = WheelAction.Volume;
    private int volumeStep = 2;
    private int brightnessStep = 5;
    private bool showMedia = true;

    public int Version { get; set; } = 1;
    public MenuTrigger Trigger { get => trigger; set => Set(ref trigger, value); }
    public int HoldThresholdMs { get => holdThresholdMs; set => Set(ref holdThresholdMs, value); }
    public double OuterRadius { get => outerRadius; set => Set(ref outerRadius, value); }
    public double DeadZoneRadius { get => deadZoneRadius; set => Set(ref deadZoneRadius, value); }
    public bool Autostart { get => autostart; set => Set(ref autostart, value); }
    public bool RunAsAdmin { get => runAsAdmin; set => Set(ref runAsAdmin, value); }
    public WheelAction WheelAction { get => wheelAction; set => Set(ref wheelAction, value); }
    /// <summary>Шаг громкости на один щелчок колеса, % (Windows меняет громкость медиаклавишей на 2%).</summary>
    public int VolumeStep { get => volumeStep; set => Set(ref volumeStep, value); }
    /// <summary>Шаг яркости на один щелчок колеса, %.</summary>
    public int BrightnessStep { get => brightnessStep; set => Set(ref brightnessStep, value); }
    /// <summary>Показывать под кольцом, что сейчас играет, с таймлайном.</summary>
    public bool ShowMedia { get => showMedia; set => Set(ref showMedia, value); }
    public ObservableCollection<MenuItemConfig> Items { get; set; } = new();

    public static List<MenuItemConfig> DefaultItems() =>
    [
        MenuItemConfig.MediaItem("Play/Pause", MediaCommand.PlayPause),
        MenuItemConfig.MediaItem("Следующий", MediaCommand.NextTrack),
        MenuItemConfig.MediaItem("Громче", MediaCommand.VolumeUp),
        MenuItemConfig.MediaItem("Без звука", MediaCommand.Mute),
        MenuItemConfig.MediaItem("Тише", MediaCommand.VolumeDown),
        MenuItemConfig.MediaItem("Предыдущий", MediaCommand.PreviousTrack),
        MenuItemConfig.LaunchItem("Проводник", "explorer.exe"),
        MenuItemConfig.LaunchItem("Калькулятор", "calc.exe"),
    ];

    public static AppConfig CreateDefault()
    {
        var cfg = new AppConfig();
        foreach (var item in DefaultItems()) cfg.Items.Add(item);
        return cfg;
    }

    public AppConfig Clone() =>
        JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(this, ConfigStore.JsonOptions), ConfigStore.JsonOptions)!;

    /// <summary>Приводит значения к допустимым диапазонам.</summary>
    public void Normalize()
    {
        HoldThresholdMs = Math.Clamp(HoldThresholdMs, 50, 5000);
        OuterRadius = Math.Clamp(OuterRadius, 80, 400);
        DeadZoneRadius = Math.Clamp(DeadZoneRadius, 10, OuterRadius * 0.6);
        if (!Enum.IsDefined(Trigger)) Trigger = MenuTrigger.CapsLock;
        if (!Enum.IsDefined(WheelAction)) WheelAction = WheelAction.Volume;
        VolumeStep = Math.Clamp(VolumeStep / 2 * 2, 2, 20);
        BrightnessStep = Math.Clamp(BrightnessStep, 1, 25);
        Items ??= new();
        for (int i = Items.Count - 1; i >= 0; i--)
            if (Items[i] is null) Items.RemoveAt(i);
        while (Items.Count > MaxItems) Items.RemoveAt(Items.Count - 1);
        var defaults = DefaultItems();
        while (Items.Count < MinItems) Items.Add(defaults[Items.Count]);
    }
}
