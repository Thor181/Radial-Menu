using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RadialMenu.Config;

public static class ConfigStore
{
    public static string Directory { get; } =
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RadialMenu");

    public static string FilePath { get; } = System.IO.Path.Combine(Directory, "config.json");

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppConfig Load()
    {
        AppConfig? cfg = null;
        if (File.Exists(FilePath))
        {
            try
            {
                cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(FilePath), JsonOptions);
            }
            catch (Exception ex)
            {
                Logger.Error("Не удалось прочитать config.json, используются настройки по умолчанию", ex);
                try { File.Copy(FilePath, System.IO.Path.Combine(Directory, "config.bad.json"), overwrite: true); }
                catch { /* ignore */ }
            }
        }

        bool isNew = cfg is null;
        cfg ??= AppConfig.CreateDefault();
        cfg.Normalize();
        if (isNew) Save(cfg);
        return cfg;
    }

    public static void Save(AppConfig cfg)
    {
        System.IO.Directory.CreateDirectory(Directory);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(cfg, JsonOptions));
        File.Move(tmp, FilePath, overwrite: true);
    }
}
