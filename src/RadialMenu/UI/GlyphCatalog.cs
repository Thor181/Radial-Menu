using System.Globalization;

namespace RadialMenu.UI;

public sealed record GlyphInfo(string Code, string Name)
{
    public string Char => GlyphCatalog.ToChar(Code) ?? "";
}

/// <summary>Набор глифов Segoe Fluent Icons / Segoe MDL2 Assets для выбора в редакторе.</summary>
public static class GlyphCatalog
{
    public static IReadOnlyList<GlyphInfo> All { get; } =
    [
        new("E768", "Воспроизведение"),
        new("E769", "Пауза"),
        new("E71A", "Стоп"),
        new("E893", "Следующий"),
        new("E892", "Предыдущий"),
        new("E995", "Громкость +"),
        new("E993", "Громкость −"),
        new("E74F", "Без звука"),
        new("E767", "Динамик"),
        new("E8D6", "Музыка"),
        new("E714", "Видео"),
        new("E722", "Камера"),
        new("E91B", "Фото"),
        new("E8B7", "Папка"),
        new("E8A5", "Документ"),
        new("E8EF", "Калькулятор"),
        new("E774", "Глобус"),
        new("E756", "Командная строка"),
        new("E943", "Код"),
        new("E713", "Настройки"),
        new("E715", "Почта"),
        new("E72E", "Замок"),
        new("E7E8", "Питание"),
        new("E721", "Поиск"),
        new("E80F", "Дом"),
        new("E70F", "Карандаш"),
        new("E896", "Загрузка"),
        new("E734", "Звезда"),
        new("EB51", "Сердце"),
        new("E787", "Календарь"),
        new("E823", "Часы"),
        new("E77B", "Контакт"),
        new("E7FC", "Игры"),
        new("E719", "Магазин"),
        new("E717", "Телефон"),
        new("E7F4", "Монитор"),
        new("E8C8", "Копировать"),
        new("E77F", "Вставить"),
        new("E74D", "Удалить"),
        new("E72C", "Обновить"),
        new("E8A7", "Новое окно"),
        new("E7AC", "Открыть с помощью"),
    ];

    public static string? ToChar(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        code = code.Trim();
        if (code.StartsWith("U+", StringComparison.OrdinalIgnoreCase) || code.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            code = code[2..];
        return int.TryParse(code, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int cp) && cp is > 0 and <= 0x10FFFF
            ? char.ConvertFromUtf32(cp)
            : null;
    }
}
