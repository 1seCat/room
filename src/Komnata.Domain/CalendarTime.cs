namespace Komnata.Domain;

/// <summary>Результат преобразования локального времени в момент UTC.</summary>
/// <param name="UtcDateTime">Момент времени в UTC.</param>
/// <param name="UtcOffset">Смещение пояса в этом моменте (для показа пользователю).</param>
/// <param name="IsAmbiguous">Локальное время существует дважды (переход на зимнее время); выбрано зимнее.</param>
public sealed record LocalTimeResolution(DateTime UtcDateTime, TimeSpan UtcOffset, bool IsAmbiguous);

/// <summary>
/// Работа с моментами времени календаря. Момент хранится в UTC, а для отображения
/// переводится в часовой пояс IANA, сохранённый для записи.
/// </summary>
public static class CalendarTime
{
    public static readonly DateTime MinSupportedUtc = new(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public static readonly DateTime MaxSupportedUtc = new(2100, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Находит часовой пояс по идентификатору IANA (UTC, Europe/Moscow, America/New_York, ...).</summary>
    public static bool TryResolveZone(string? timeZoneId, out TimeZoneInfo zone)
    {
        zone = TimeZoneInfo.Utc;
        if (string.IsNullOrWhiteSpace(timeZoneId) || timeZoneId.Length > Limits.TimeZoneIdMaxLength)
        {
            return false;
        }

        // «UTC» обрабатываем отдельно: на разных платформах поиск по этому идентификатору ведётся по-разному.
        if (timeZoneId is "UTC" or "Etc/UTC" or "Etc/Universal" or "Zulu")
        {
            return true;
        }

        return TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var found) && found is not null && (zone = found) is not null;
    }

    /// <summary>
    /// Преобразует локальное время (без смещения) в момент UTC по заданному поясу.
    /// Несуществующее локальное время (переход на летнее время) отклоняется;
    /// для времени, которое существует дважды, выбирается зимнее (более поздний момент).
    /// </summary>
    public static LocalTimeResolution Resolve(DateTime localDateTime, TimeZoneInfo zone)
    {
        var local = DateTime.SpecifyKind(localDateTime, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            throw new InvalidInputException("localDateTime",
                $"Времени {local:yyyy-MM-dd HH:mm} не существует в поясе {zone.Id}: в эту ночь часы переводят вперёд.");
        }

        var isAmbiguous = zone.IsAmbiguousTime(local);
        var utc = isAmbiguous
            ? ResolveAmbiguousToLaterInstant(local, zone)
            : TimeZoneInfo.ConvertTimeToUtc(local, zone);
        if (utc < MinSupportedUtc || utc >= MaxSupportedUtc)
        {
            throw new InvalidInputException("localDateTime", "Дата должна находиться в диапазоне от 1900 до 2100 года.");
        }

        return new LocalTimeResolution(utc, zone.GetUtcOffset(utc), isAmbiguous);
    }

    /// <summary>
    /// Неоднозначное локальное время существует дважды: до перевода часов и после. Берём более поздний момент
    /// (зимнее время). Расчёт идёт по правилам пояса явно, поэтому результат не зависит от платформы.
    /// </summary>
    private static DateTime ResolveAmbiguousToLaterInstant(DateTime local, TimeZoneInfo zone)
    {
        var rule = zone.GetAdjustmentRules()
            .FirstOrDefault(candidate => local >= candidate.DateStart && local <= candidate.DateEnd);
        if (rule is null)
        {
            return TimeZoneInfo.ConvertTimeToUtc(local, zone);
        }

        var standardOffset = zone.BaseUtcOffset + rule.BaseUtcOffsetDelta;
        var daylightOffset = standardOffset + rule.DaylightDelta;
        var candidates = new[]
        {
            DateTime.SpecifyKind(local - standardOffset, DateTimeKind.Utc),
            DateTime.SpecifyKind(local - daylightOffset, DateTimeKind.Utc),
        };

        // Оставляем только те моменты, которые действительно дают это локальное время в поясе.
        var valid = candidates
            .Where(candidate => TimeZoneInfo.ConvertTimeFromUtc(candidate, zone) == local)
            .ToList();
        return valid.Count == 0 ? candidates[0] : valid.Max();
    }

    /// <summary>Переводит момент UTC в локальное время пояса (Kind = Unspecified).</summary>
    public static DateTime ToLocal(DateTime utc, TimeZoneInfo zone)
    {
        var utcValue = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        return TimeZoneInfo.ConvertTimeFromUtc(utcValue, zone);
    }

    /// <summary>Календарная дата, в которую попадает момент UTC в заданном поясе.</summary>
    public static DateOnly GetLocalDate(DateTime utc, TimeZoneInfo zone)
    {
        return DateOnly.FromDateTime(ToLocal(utc, zone));
    }

    /// <summary>
    /// Группирует записи по календарным дням в поясе отображения. Записи, близкие к полуночи,
    /// могут попадать в разные дни в зависимости от пояса — поэтому группировка идёт по локальной дате,
    /// а не по дате в UTC.
    /// </summary>
    public static IReadOnlyDictionary<DateOnly, List<T>> GroupByLocalDate<T>(
        IEnumerable<T> items,
        Func<T, DateTime> utcSelector,
        TimeZoneInfo displayZone)
    {
        var groups = new SortedDictionary<DateOnly, List<T>>();
        foreach (var item in items)
        {
            var date = GetLocalDate(utcSelector(item), displayZone);
            if (!groups.TryGetValue(date, out var list))
            {
                list = [];
                groups[date] = list;
            }

            list.Add(item);
        }

        return groups;
    }
}
