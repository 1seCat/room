namespace Komnata.Domain;

/// <summary>Роль участника в комнате.</summary>
public enum RoomRole
{
    Member = 1,
    Owner = 2,
}

/// <summary>Тип стикера. Цвет и иконку задаёт приложение, пользователь менять их не может.</summary>
public enum BoardRecordType
{
    Tactility = 1,
    Activity = 2,
    Product = 3,
    Other = 4,
}

/// <summary>Состояние загруженного файла.</summary>
public enum StoredFileStatus
{
    /// <summary>Загружен, но ещё не прикреплён к записи (форма создания ещё не сохранена).</summary>
    Pending = 1,

    /// <summary>Прикреплён к стикеру или календарной записи.</summary>
    Attached = 2,
}
