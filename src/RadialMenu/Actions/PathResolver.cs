namespace RadialMenu.Actions;

public static class PathResolver
{
    /// <summary>
    /// Раскрывает переменные окружения и ищет короткие имена (calc.exe) в PATH и системных папках.
    /// </summary>
    public static string? Resolve(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        if (Path.IsPathRooted(path)) return path;

        var names = Path.HasExtension(path) ? [path] : new[] { path + ".exe", path };
        var dirs = new List<string>
        {
            Environment.SystemDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        };
        dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries));

        foreach (var dir in dirs)
        foreach (var name in names)
        {
            try
            {
                var full = Path.Combine(dir.Trim(), name);
                if (File.Exists(full)) return full;
            }
            catch
            {
                // кривые элементы PATH пропускаем
            }
        }
        return path;
    }
}
