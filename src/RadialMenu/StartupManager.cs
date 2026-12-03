using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace RadialMenu;

/// <summary>
/// Автозапуск: без прав администратора — ключ Run в реестре,
/// с правами — задача в Планировщике (иначе UAC спрашивал бы при каждом входе).
/// </summary>
internal static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "RadialMenu";
    private const string TaskName = "RadialMenu";

    public static bool IsElevated
    {
        get
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    private static string ExePath => Environment.ProcessPath ?? throw new InvalidOperationException("Не удалось определить путь к программе");

    public static void Apply(bool autostart, bool admin)
    {
        if (!autostart)
        {
            SetRunValue(false);
            DeleteTaskIfExists();
            return;
        }

        if (admin)
        {
            // Без прав админа задачу с повышенными правами не создать — применится после перезапуска с правами.
            if (!IsElevated) return;
            CreateTask();
            SetRunValue(false);
        }
        else
        {
            SetRunValue(true);
            DeleteTaskIfExists();
        }
    }

    /// <summary>Перезапуск с правами администратора. false — пользователь отказался в UAC или ошибка.</summary>
    public static bool TryRestartElevated()
    {
        try
        {
            Process.Start(new ProcessStartInfo(ExePath, "--wait-mutex") { UseShellExecute = true, Verb = "runas" })?.Dispose();
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Logger.Info("Пользователь отказался от запуска с правами администратора");
            return false;
        }
        catch (Exception ex)
        {
            Logger.Error("Не удалось перезапустить с правами администратора", ex);
            return false;
        }
    }

    private static void SetRunValue(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        if (enabled)
            key.SetValue(ValueName, $"\"{ExePath}\"");
        else if (key.GetValue(ValueName) is not null)
            key.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    private static void CreateTask()
    {
        var user = WindowsIdentity.GetCurrent().Name;
        var xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>RadialMenu — радиальное меню по удержанию Caps Lock</Description></RegistrationInfo>
              <Triggers>
                <LogonTrigger><Enabled>true</Enabled><UserId>{SecurityElement.Escape(user)}</UserId></LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{SecurityElement.Escape(user)}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>4</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec><Command>{SecurityElement.Escape(ExePath)}</Command></Exec>
              </Actions>
            </Task>
            """;

        var tmp = Path.Combine(Path.GetTempPath(), $"RadialMenu-task-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(tmp, xml, Encoding.Unicode);
            var (code, output) = Schtasks($"/Create /F /TN \"{TaskName}\" /XML \"{tmp}\"");
            if (code != 0) throw new InvalidOperationException("Не удалось создать задачу автозапуска: " + output.Trim());
        }
        finally
        {
            try { File.Delete(tmp); } catch { /* ignore */ }
        }
    }

    private static void DeleteTaskIfExists()
    {
        if (Schtasks($"/Query /TN \"{TaskName}\"").Code != 0) return;
        var (code, output) = Schtasks($"/Delete /F /TN \"{TaskName}\"");
        if (code != 0) Logger.Info("Не удалось удалить задачу автозапуска (нужны права администратора): " + output.Trim());
    }

    private static (int Code, string Output) Schtasks(string args)
    {
        var psi = new ProcessStartInfo("schtasks.exe", args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(15000))
        {
            try { p.Kill(); } catch { /* ignore */ }
            return (-1, "schtasks не ответил");
        }
        return (p.ExitCode, stdout.Result + stderr.Result);
    }
}
