namespace Komnata.Domain.Entities;

/// <summary>Стикер визуальной доски. Положение и размеры хранятся в системе координат доски.</summary>
public sealed class BoardRecord
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public BoardRecordType Type { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    public double PositionX { get; set; }

    public double PositionY { get; set; }

    public double Width { get; set; }

    public double Height { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public List<BoardRecordImage> Images { get; set; } = [];
}

/// <summary>Стикер в избранном пользователя. Избранное персонально и не видно другим участникам.</summary>
public sealed class BoardFavorite
{
    public Guid UserId { get; set; }

    public Guid BoardRecordId { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>Изображение, прикреплённое к стикеру. Один файл может быть прикреплён только к одной записи.</summary>
public sealed class BoardRecordImage
{
    public Guid Id { get; set; }

    public Guid BoardRecordId { get; set; }

    public Guid FileId { get; set; }

    /// <summary>Порядок изображения в записи, начиная с 0.</summary>
    public int SortOrder { get; set; }
}
