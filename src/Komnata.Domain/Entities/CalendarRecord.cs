namespace Komnata.Domain.Entities;

/// <summary>
/// Запись личного календаря. Момент времени хранится в UTC, дополнительно сохраняется
/// часовой пояс IANA, в котором запись создавалась.
/// </summary>
public sealed class CalendarRecord
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    /// <summary>Момент времени в UTC (PostgreSQL <c>timestamptz</c>).</summary>
    public DateTime DateTimeUtc { get; set; }

    /// <summary>Часовой пояс IANA, в котором вводилось время.</summary>
    public string TimeZoneId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public List<CalendarRecordImage> Images { get; set; } = [];
}

/// <summary>Изображение, прикреплённое к записи календаря. Один файл может быть прикреплён только к одной записи.</summary>
public sealed class CalendarRecordImage
{
    public Guid Id { get; set; }

    public Guid CalendarRecordId { get; set; }

    public Guid FileId { get; set; }

    /// <summary>Порядок изображения в записи, начиная с 0.</summary>
    public int SortOrder { get; set; }
}
