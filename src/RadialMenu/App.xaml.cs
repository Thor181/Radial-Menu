using System.Windows;
using RadialMenu.Actions;
using RadialMenu.Config;
using RadialMenu.Input;
using RadialMenu.Interop;
using RadialMenu.Media;
using RadialMenu.UI;

namespace RadialMenu;

public partial class App : Application
{
    private static readonly string MutexName = $"RadialMenu_{Environment.UserName}_Instance";
    private static readonly string ShowEventName = $"RadialMenu_{Environment.UserName}_ShowSettings";

    private Mutex? mutex;
    private bool ownsMutex;
    private EventWaitHandle? showEvent;
    private volatile bool exiting;

    private AppConfig config = null!;
    private List<MenuItemConfig> menuItems = [];
    private MenuHook? hook;
    private MenuWindow? menu;
    private MediaMonitor? media;
    private TrayIcon? tray;
    private SettingsWindow? settings;
    private bool paused;
    /// <summary>Накопленная прокрутка колеса (у мышей с плавной прокруткой delta меньше 120).</summary>
    private int wheelAccum;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, a) =>
        {
            Logger.Error("Необработанная ошибка", a.Exception);
            a.Handled = true;
        };

        mutex = new Mutex(false, MutexName);
        bool waitForMutex = e.Args.Contains("--wait-mutex");
        try
        {
            ownsMutex = mutex.WaitOne(waitForMutex ? TimeSpan.FromSeconds(15) : TimeSpan.Zero);
        }
        catch (AbandonedMutexException)
        {
            ownsMutex = true;
        }

        if (!ownsMutex)
        {
            // Программа уже запущена — просим её открыть настройки.
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { /* ignore */ }
            Shutdown();
            return;
        }

        Logger.Info($"Запуск, права администратора: {StartupManager.IsElevated}");
        config = ConfigStore.Load();

        string? startupWarning = null;
        if (config.RunAsAdmin && !StartupManager.IsElevated)
        {
            if (StartupManager.TryRestartElevated())
            {
                Shutdown();
                return;
            }
            startupWarning = "Запуск с правами администратора отменён. Меню не будет работать в окнах, запущенных от администратора.";
        }

        menu = new MenuWindow();
        menu.Prepare();

        media = new MediaMonitor(Dispatcher);
        media.Changed += () =>
        {
            if (menu.IsVisible) menu.SetMedia(config.ShowMedia ? media.Current : null);
        };
        media.Start();

        hook = new MenuHook(Dispatcher)
        {
            ShouldBypass = () => paused || Fullscreen.IsForegroundFullscreen(),
        };
        hook.MenuRequested += OnMenuRequested;
        hook.MenuReleased += OnMenuReleased;
        hook.MenuCancelled += () => menu?.HideMenu();
        hook.WheelScrolled += OnWheel;
        hook.Install();

        tray = new TrayIcon(ShowSettings, TogglePause, ToggleAutostart, ExitApp);
        ActionRunner.Error += msg => Dispatcher.BeginInvoke(() => tray?.ShowError(msg));
        Brightness.Changed += v => Dispatcher.BeginInvoke(() => menu?.ShowOverlay($"Яркость {v}%"));
        Brightness.Failed += () => Dispatcher.BeginInvoke(() => menu?.ShowOverlay("Яркость недоступна"));

        ApplyRuntime();
        ApplyStartupRegistration();
        StartShowSettingsListener();

        if (startupWarning is not null) tray.ShowInfo(startupWarning);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        exiting = true;
        hook?.Dispose();
        tray?.Dispose();
        showEvent?.Set();
        if (ownsMutex)
        {
            try { mutex?.ReleaseMutex(); } catch { /* ignore */ }
        }
        mutex?.Dispose();
        base.OnExit(e);
    }

    private void OnMenuRequested()
    {
        if (menuItems.Count == 0 || menu is null) return;
        wheelAccum = 0;
        menu.SetMedia(config.ShowMedia ? media?.Current : null);
        menu.ShowAtCursor();
        // Снимок обычно уже актуален (обновляется по событиям), но позицию и смену сессии перепроверяем.
        if (config.ShowMedia) media?.Refresh();
    }

    private void OnMenuReleased()
    {
        if (menu is null) return;
        int index = menu.ComputeSelection();
        menu.HideMenu();
        if (index >= 0 && index < menuItems.Count)
            ActionRunner.Run(menuItems[index]);
    }

    private void OnWheel(int delta)
    {
        if (menu is null || !menu.IsVisible) return;
        wheelAccum += delta;
        int notches = wheelAccum / 120;
        if (notches == 0) return;
        wheelAccum -= notches * 120;

        try
        {
            switch (config.WheelAction)
            {
                case WheelAction.Volume:
                    var key = notches > 0 ? MediaCommand.VolumeUp : MediaCommand.VolumeDown;
                    // Одно нажатие медиаклавиши меняет громкость на 2%.
                    for (int i = 0, n = Math.Abs(notches) * config.VolumeStep / 2; i < n; i++)
                        ActionRunner.SendMedia(key);
                    break;

                case WheelAction.Brightness:
                    Brightness.Adjust(menu.Monitor, notches * config.BrightnessStep);
                    break;

                case WheelAction.Tracks:
                    // От себя — следующий трек, на себя — предыдущий; по одному за щелчок.
                    var track = notches > 0 ? MediaCommand.NextTrack : MediaCommand.PreviousTrack;
                    for (int i = 0; i < Math.Abs(notches); i++) ActionRunner.SendMedia(track);
                    menu.ShowOverlay(notches > 0 ? "Следующий трек" : "Предыдущий трек");
                    break;
            }
        }
        catch (Exception ex)
        {
            Logger.Error("Ошибка обработки колеса мыши", ex);
        }
    }

    private void ApplyRuntime()
    {
        hook!.Threshold = TimeSpan.FromMilliseconds(config.HoldThresholdMs);
        hook.Trigger = config.Trigger;
        hook.CaptureWheel = config.WheelAction != WheelAction.None;
        menuItems = config.Items.ToList();
        IconResolver.ClearCache();
        menu!.SetItems(menuItems.Select(IconResolver.ToVisual).ToList(), config.OuterRadius, config.DeadZoneRadius);
        tray!.SetAutostart(config.Autostart);
        tray.SetPaused(paused);
    }

    private void ApplyStartupRegistration()
    {
        try
        {
            StartupManager.Apply(config.Autostart, config.RunAsAdmin);
        }
        catch (Exception ex)
        {
            Logger.Error("Не удалось настроить автозапуск", ex);
            tray?.ShowError("Не удалось настроить автозапуск: " + ex.Message);
        }
    }

    /// <summary>Вызывается редактором по кнопке «Применить».</summary>
    private void ApplyConfig(AppConfig newConfig)
    {
        bool adminChanged = newConfig.RunAsAdmin != config.RunAsAdmin;
        config = newConfig;
        config.Normalize();
        try
        {
            ConfigStore.Save(config);
        }
        catch (Exception ex)
        {
            Logger.Error("Не удалось сохранить настройки", ex);
            MessageBox.Show("Не удалось сохранить настройки: " + ex.Message, "RadialMenu", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        ApplyRuntime();
        ApplyStartupRegistration();

        if (config.RunAsAdmin && !StartupManager.IsElevated)
        {
            var answer = MessageBox.Show(
                "Чтобы работать с правами администратора, программу нужно перезапустить. Перезапустить сейчас?",
                "RadialMenu", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Yes && StartupManager.TryRestartElevated())
                ExitApp();
        }
        else if (adminChanged && !config.RunAsAdmin && StartupManager.IsElevated)
        {
            MessageBox.Show("Программа будет работать без прав администратора после следующего запуска.",
                "RadialMenu", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void ShowSettings()
    {
        if (settings is not null)
        {
            if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal;
            settings.Activate();
            return;
        }
        settings = new SettingsWindow(config.Clone(), ApplyConfig);
        settings.Closed += (_, _) => settings = null;
        settings.Show();
        settings.Activate();
    }

    private void TogglePause()
    {
        paused = !paused;
        tray?.SetPaused(paused);
    }

    private void ToggleAutostart()
    {
        config.Autostart = !config.Autostart;
        try { ConfigStore.Save(config); } catch (Exception ex) { Logger.Error("Не удалось сохранить настройки", ex); }
        tray?.SetAutostart(config.Autostart);
        ApplyStartupRegistration();
        if (config.Autostart && config.RunAsAdmin && !StartupManager.IsElevated)
            tray?.ShowInfo("Автозапуск с правами администратора настроится после перезапуска программы с этими правами.");
    }

    private void StartShowSettingsListener()
    {
        try
        {
            showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        }
        catch (Exception ex)
        {
            Logger.Error("Не удалось создать событие ShowSettings", ex);
            return;
        }

        var thread = new Thread(() =>
        {
            while (true)
            {
                try { showEvent.WaitOne(); } catch { return; }
                if (exiting) return;
                Dispatcher.BeginInvoke(ShowSettings);
            }
        })
        { IsBackground = true, Name = "ShowSettingsListener" };
        thread.Start();
    }

    private void ExitApp()
    {
        exiting = true;
        hook?.Dispose();
        settings?.CloseWithoutPrompt();
        Shutdown();
    }
}
