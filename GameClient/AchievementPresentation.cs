namespace GameClient;

internal readonly record struct AchievementVisual(
    string Title,
    string Description,
    string RoomIconKey,
    string PaintedIconFile,
    int Order,
    bool IsSecret = false);

internal static class AchievementPresentation
{
    public const string SecretVolchekCode = "secret_volchek777";

    private static readonly Dictionary<string, AchievementVisual> Catalog = new(StringComparer.OrdinalIgnoreCase)
    {
        ["wins_1"] = new("Первая победа", "Одержите победу в 1 партии.", "ach-spear", "spear.png", 1),
        ["wins_10"] = new("Ветеран", "Одержите победу в 10 партиях.", "red", "portrait-red.png", 2),
        ["wins_50"] = new("Легенда", "Одержите победу в 50 партиях.", "yellow", "portrait-yellow.png", 3),
        ["camps_10"] = new("Строитель", "Постройте 10 лагерей.", "ach-camp", "camp.png", 4),
        ["explorers_10"] = new("Исследователь", "Создайте 10 исследователей.", "ach-explore", "explore.png", 5),
        ["paths_100"] = new("Путешественник", "Пройдите 100 путей исследователями.", "ach-hide", "hide.png", 6),
        ["resource_hoarder"] = new("Запасливый", "Соберите не менее 10 единиц каждого ресурса одновременно.", "ach-meat", "meat.png", 7),
        [SecretVolchekCode] = new("Секрет volchek777", "Вы нашли тайную комбинацию клавиш!", "ach-flint", "flint.png", 8, IsSecret: true),
    };

    public static AchievementVisual Describe(AchievementUnlockedEvent item)
    {
        if (Catalog.TryGetValue(item.Code, out var visual))
            return visual;

        return new AchievementVisual(
            string.IsNullOrWhiteSpace(item.Title) ? item.Code : item.Title,
            item.Description ?? string.Empty,
            "ach-spear",
            "spear.png",
            100);
    }

    public static IReadOnlyList<AchievementUnlockedEvent> Sort(IEnumerable<AchievementUnlockedEvent> items) =>
        items.OrderBy(item => Describe(item).Order)
             .ThenBy(item => item.Code, StringComparer.OrdinalIgnoreCase)
             .ToArray();
}
