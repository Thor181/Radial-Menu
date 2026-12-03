using RadialMenu.Config;

namespace RadialMenu;

public static class Logger
{
    private static readonly object Sync = new();
    private const long MaxSize = 1024 * 1024;

    public static string FilePath => Path.Combine(ConfigStore.Directory, "log.txt");

    public static void Info(string message) => Write("INFO", message, null);

    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(ConfigStore.Directory);
                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > MaxSize)
                    File.Move(FilePath, Path.Combine(ConfigStore.Directory, "log.old.txt"), overwrite: true);

                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}";
                if (ex is not null) line += Environment.NewLine + ex;
                File.AppendAllText(FilePath, line + Environment.NewLine);
            }
        }
        catch
        {
            // логирование не должно ронять программу
        }
    }
}
