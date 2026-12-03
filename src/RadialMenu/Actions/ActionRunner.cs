using System.Diagnostics;
using System.Text;
using RadialMenu.Config;
using RadialMenu.Interop;

namespace RadialMenu.Actions;

public static class ActionRunner
{
    /// <summary>Сообщение об ошибке для пользователя. Может прийти из фонового потока.</summary>
    public static event Action<string>? Error;

    /// <summary>Нужно ли выводить на передний план окно, которое откроет действие.</summary>
    public static bool OpensWindow(MenuItemConfig item) => item.Action switch
    {
        ActionKind.Launch or ActionKind.Url => true,
        ActionKind.Command => item.ShowWindow,
        _ => false,
    };

    public static void Run(MenuItemConfig item)
    {
        try
        {
            if (OpensWindow(item)) Native.AllowForegroundForNextProcess();

            switch (item.Action)
            {
                case ActionKind.Media: SendMedia(item.Media); break;
                case ActionKind.Launch: Launch(item); break;
                case ActionKind.Url: OpenUrl(item); break;
                case ActionKind.Command: RunCommand(item); break;
            }
        }
        catch (Exception ex)
        {
            Report(item, ex.Message, ex);
        }
    }

    private static void SendMedia(MediaCommand cmd)
    {
        ushort vk = cmd switch
        {
            MediaCommand.PlayPause => 0xB3,
            MediaCommand.NextTrack => 0xB0,
            MediaCommand.PreviousTrack => 0xB1,
            MediaCommand.VolumeUp => 0xAF,
            MediaCommand.VolumeDown => 0xAE,
            MediaCommand.Mute => 0xAD,
            _ => 0,
        };
        if (vk == 0) return;
        Native.Send(Native.Key(vk, 0, up: false, extended: true), Native.Key(vk, 0, up: true, extended: true));
    }

    private static void Launch(MenuItemConfig item)
    {
        if (string.IsNullOrWhiteSpace(item.Path))
            throw new InvalidOperationException("не указан путь к программе");

        var path = Environment.ExpandEnvironmentVariables(item.Path.Trim().Trim('"'));
        var psi = new ProcessStartInfo(path)
        {
            UseShellExecute = true,
            Arguments = Environment.ExpandEnvironmentVariables(item.Arguments),
        };
        if (!string.IsNullOrWhiteSpace(item.WorkingDirectory))
            psi.WorkingDirectory = Environment.ExpandEnvironmentVariables(item.WorkingDirectory.Trim().Trim('"'));
        else if (Path.IsPathRooted(path) && File.Exists(path))
            psi.WorkingDirectory = Path.GetDirectoryName(path)!;

        Process.Start(psi)?.Dispose();
    }

    private static void OpenUrl(MenuItemConfig item)
    {
        var url = item.Url.Trim();
        if (url.Length == 0) throw new InvalidOperationException("не указан адрес");
        if (!Uri.TryCreate(url, UriKind.Absolute, out _)) url = "https://" + url;
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
    }

    private static void RunCommand(MenuItemConfig item)
    {
        if (string.IsNullOrWhiteSpace(item.Command))
            throw new InvalidOperationException("команда пустая");

        string file, args;
        if (item.Shell == ShellKind.PowerShell)
        {
            file = "powershell.exe";
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(item.Command));
            args = (item.ShowWindow ? "-NoProfile -NoExit" : "-NoProfile -NonInteractive") + " -EncodedCommand " + encoded;
        }
        else
        {
            file = "cmd.exe";
            args = (item.ShowWindow ? "/k " : "/c ") + item.Command;
        }

        var workDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (item.ShowWindow)
        {
            Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true, WorkingDirectory = workDir })?.Dispose();
            return;
        }

        var psi = new ProcessStartInfo(file, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workDir,
        };
        var process = Process.Start(psi) ?? throw new InvalidOperationException("процесс не запустился");

        _ = Task.Run(async () =>
        {
            using (process)
            {
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                await stdout;
                var err = (await stderr).Trim();
                if (process.ExitCode != 0)
                {
                    var firstLine = err.Split('\n', 2)[0].Trim();
                    var text = $"команда завершилась с кодом {process.ExitCode}";
                    if (firstLine.Length > 0) text += ": " + firstLine;
                    Report(item, text, null, details: err);
                }
            }
        });
    }

    private static void Report(MenuItemConfig item, string message, Exception? ex, string? details = null)
    {
        var text = $"«{item.Label}»: {message}";
        Logger.Error(details is { Length: > 0 } ? text + Environment.NewLine + details : text, ex);
        Error?.Invoke(text);
    }
}
