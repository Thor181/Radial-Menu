using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using RadialMenu.Interop;

namespace RadialMenu.Input;

/// <summary>
/// Перехватывает Caps Lock через низкоуровневый хук клавиатуры.
/// Короткое нажатие работает как обычный Caps Lock, удержание дольше порога открывает меню.
/// </summary>
internal sealed class CapsLockHook : IDisposable
{
    private const uint VK_CAPITAL = 0x14;
    private const ushort CapsScan = 0x3A;

    private enum State
    {
        Idle,
        /// <summary>Caps нажат, ждём порог.</summary>
        Pending,
        /// <summary>Меню открыто, ждём отпускания Caps.</summary>
        Menu,
        /// <summary>Тап уже отправлен (Caps «пересёкся» с другой клавишей), глушим Caps до отпускания.</summary>
        Swallow,
        /// <summary>Пауза или полноэкранное окно — пропускаем Caps как есть до отпускания.</summary>
        Bypass,
    }

    private readonly Native.LowLevelKeyboardProc proc;
    private readonly Native.LowLevelKeyboardProc mouseProc;
    private readonly DispatcherTimer timer;
    private readonly Dispatcher dispatcher;
    private IntPtr hook;
    private IntPtr mouseHook;
    private State state = State.Idle;
    /// <summary>ПКМ закрыла меню — глушим её отпускание, чтобы под курсором не открылось контекстное меню.</summary>
    private bool swallowRightUp;

    public CapsLockHook(Dispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
        proc = HookProc;
        mouseProc = MouseHookProc;
        timer = new DispatcherTimer(DispatcherPriority.Send, dispatcher);
        timer.Tick += OnTimer;
    }

    public TimeSpan Threshold { get; set; } = TimeSpan.FromMilliseconds(300);

    /// <summary>Если возвращает true, Caps не перехватывается (пауза, полноэкранное окно).</summary>
    public Func<bool> ShouldBypass { get; set; } = () => false;

    /// <summary>Порог удержания пройден — пора показать меню.</summary>
    public event Action? MenuRequested;

    /// <summary>Caps отпущен при открытом меню.</summary>
    public event Action? MenuReleased;

    /// <summary>Перехватывать ли колесо мыши, пока меню открыто.</summary>
    public bool CaptureWheel { get; set; }

    /// <summary>Колесо прокручено при открытом меню. Аргумент — delta (кратно 120 на щелчок, положительное — от себя).</summary>
    public event Action<int>? WheelScrolled;

    /// <summary>Меню закрыто без выбора (нажата ПКМ).</summary>
    public event Action? MenuCancelled;

    public void Install()
    {
        hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, proc, Native.GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero)
            throw new InvalidOperationException($"SetWindowsHookEx failed: {Marshal.GetLastWin32Error()}");
    }

    public void Dispose()
    {
        timer.Stop();
        if (hook != IntPtr.Zero)
        {
            Native.UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }
        swallowRightUp = false;
        RemoveMouseHook();
    }

    /// <summary>Хук мыши ставится только пока меню открыто (или ждём отпускания ПКМ).</summary>
    private void UpdateMouseHook()
    {
        bool need = state == State.Menu || swallowRightUp;
        if (need && mouseHook == IntPtr.Zero)
        {
            mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, mouseProc, Native.GetModuleHandle(null), 0);
            if (mouseHook == IntPtr.Zero)
                Logger.Error($"SetWindowsHookEx(WH_MOUSE_LL) failed: {Marshal.GetLastWin32Error()}", null);
        }
        else if (!need)
        {
            RemoveMouseHook();
        }
    }

    private void RemoveMouseHook()
    {
        if (mouseHook == IntPtr.Zero) return;
        Native.UnhookWindowsHookEx(mouseHook);
        mouseHook = IntPtr.Zero;
    }

    private IntPtr MouseHookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                if (HandleMouse((int)wParam, Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam)))
                    return 1;
            }
            catch (Exception ex)
            {
                Logger.Error("Ошибка в обработчике мыши", ex);
            }
        }
        return Native.CallNextHookEx(mouseHook, nCode, wParam, lParam);
    }

    /// <returns>true — событие поглощено.</returns>
    private bool HandleMouse(int msg, Native.MSLLHOOKSTRUCT m)
    {
        if ((m.flags & Native.LLMHF_INJECTED) != 0) return false;

        if (msg == Native.WM_RBUTTONDOWN && state == State.Menu)
        {
            // Закрываем меню без выбора; Caps дальше глушим до отпускания.
            state = State.Swallow;
            swallowRightUp = true;
            dispatcher.BeginInvoke(() => MenuCancelled?.Invoke());
            return true;
        }

        if (msg == Native.WM_MOUSEWHEEL && state == State.Menu && CaptureWheel)
        {
            int delta = (short)(m.mouseData >> 16);
            dispatcher.BeginInvoke(() => WheelScrolled?.Invoke(delta));
            return true;
        }

        if (msg == Native.WM_RBUTTONUP && swallowRightUp)
        {
            swallowRightUp = false;
            dispatcher.BeginInvoke(UpdateMouseHook);
            return true;
        }

        return false;
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                if (Handle((int)wParam, Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam)))
                    return 1;
            }
            catch (Exception ex)
            {
                Logger.Error("Ошибка в обработчике клавиатуры", ex);
                state = State.Idle;
            }
        }
        return Native.CallNextHookEx(hook, nCode, wParam, lParam);
    }

    /// <returns>true — событие поглощено.</returns>
    private bool Handle(int msg, Native.KBDLLHOOKSTRUCT k)
    {
        // Наши собственные (и любые другие программные) нажатия не трогаем.
        if ((k.flags & Native.LLKHF_INJECTED) != 0) return false;

        bool down = msg is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN;
        bool up = msg is Native.WM_KEYUP or Native.WM_SYSKEYUP;

        if (k.vkCode == VK_CAPITAL)
        {
            switch (state)
            {
                case State.Idle:
                    if (!down) return false;
                    if (ShouldBypass())
                    {
                        state = State.Bypass;
                        return false;
                    }
                    state = State.Pending;
                    timer.Interval = Threshold;
                    timer.Start();
                    return true;

                case State.Bypass:
                    if (up) state = State.Idle;
                    return false;

                case State.Pending:
                    if (!up) return true; // автоповтор
                    timer.Stop();
                    state = State.Idle;
                    SendCapsTap();
                    return true;

                case State.Menu:
                    if (!up) return true;
                    state = State.Idle;
                    UpdateMouseHook();
                    dispatcher.BeginInvoke(() => MenuReleased?.Invoke());
                    return true;

                case State.Swallow:
                    if (up) state = State.Idle;
                    return true;
            }
            return false;
        }

        // Другая клавиша нажата до порога: считаем Caps коротким тапом.
        if (state == State.Pending && down)
        {
            timer.Stop();
            state = State.Swallow;
            bool extended = (k.flags & Native.LLKHF_EXTENDED) != 0;
            // Глушим исходное нажатие и отправляем всё заново в правильном порядке: Caps, затем клавиша.
            Native.Send(
                Native.Key((ushort)VK_CAPITAL, CapsScan, up: false, extended: false),
                Native.Key((ushort)VK_CAPITAL, CapsScan, up: true, extended: false),
                Native.Key((ushort)k.vkCode, (ushort)k.scanCode, up: false, extended));
            return true;
        }

        return false;
    }

    private static void SendCapsTap() =>
        Native.Send(
            Native.Key((ushort)VK_CAPITAL, CapsScan, up: false, extended: false),
            Native.Key((ushort)VK_CAPITAL, CapsScan, up: true, extended: false));

    private void OnTimer(object? sender, EventArgs e)
    {
        timer.Stop();
        if (state != State.Pending) return;
        state = State.Menu;
        UpdateMouseHook();
        try
        {
            MenuRequested?.Invoke();
        }
        catch (Exception ex)
        {
            Logger.Error("Не удалось показать меню", ex);
        }
    }
}
