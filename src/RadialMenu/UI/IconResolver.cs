using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RadialMenu.Actions;
using RadialMenu.Config;

namespace RadialMenu.UI;

/// <summary>Превращает пункт конфига в то, что рисует кольцо: картинку или глиф.</summary>
public static class IconResolver
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static RingItemVisual ToVisual(MenuItemConfig item)
    {
        ImageSource? image = null;
        string? glyph = null;

        switch (item.IconKind)
        {
            case IconKind.File:
                image = Cached("file:" + item.IconPath, () => LoadImageFile(item.IconPath));
                break;
            case IconKind.Glyph:
                glyph = GlyphCatalog.ToChar(item.Glyph);
                break;
            case IconKind.Auto when item.Action == ActionKind.Launch:
                image = Cached("exe:" + item.Path, () => LoadFileIcon(item.Path));
                break;
        }

        if (image is null && glyph is null)
            glyph = GlyphCatalog.ToChar(DefaultGlyph(item));

        return new RingItemVisual { Label = item.Label, Image = image, Glyph = glyph };
    }

    public static void ClearCache() => Cache.Clear();

    public static string DefaultGlyph(MenuItemConfig item) => item.Action switch
    {
        ActionKind.Media => item.Media switch
        {
            MediaCommand.PlayPause => "E768",
            MediaCommand.NextTrack => "E893",
            MediaCommand.PreviousTrack => "E892",
            MediaCommand.VolumeUp => "E995",
            MediaCommand.VolumeDown => "E993",
            MediaCommand.Mute => "E74F",
            _ => "E8D6",
        },
        ActionKind.Url => "E774",
        ActionKind.Command => "E756",
        _ => "E7AC",
    };

    private static ImageSource? Cached(string key, Func<ImageSource?> load)
    {
        if (Cache.TryGetValue(key, out var img)) return img;
        try
        {
            img = load();
        }
        catch (Exception ex)
        {
            Logger.Error($"Не удалось загрузить иконку ({key})", ex);
            img = null;
        }
        Cache[key] = img;
        return img;
    }

    private static ImageSource? LoadImageFile(string path)
    {
        path = Environment.ExpandEnvironmentVariables(path ?? "").Trim('"');
        if (!File.Exists(path)) return null;
        var decoder = BitmapDecoder.Create(new Uri(Path.GetFullPath(path)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        // Для .ico берём самый крупный кадр
        BitmapSource frame = decoder.Frames.MaxBy(f => f.PixelWidth)!;
        frame.Freeze();
        return frame;
    }

    private static ImageSource? LoadFileIcon(string path)
    {
        var resolved = PathResolver.Resolve(path);
        if (resolved is null || !(File.Exists(resolved) || Directory.Exists(resolved))) return null;

        System.Drawing.Icon? icon = null;
        try
        {
            if (File.Exists(resolved))
                icon = System.Drawing.Icon.ExtractIcon(resolved!, 0, 64) ?? System.Drawing.Icon.ExtractAssociatedIcon(resolved);
            if (icon is null) return null;
            var src = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        finally
        {
            icon?.Dispose();
        }
    }
}
