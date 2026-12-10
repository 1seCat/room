namespace Komnata.Domain.Entities;

/// <summary>Аккаунт пользователя. Доска и календарь принадлежат пользователю, а не комнате.</summary>
public sealed class User
{
    public Guid Id { get; set; }

    /// <summary>Логин в том виде, в котором его ввёл пользователь.</summary>
    public string Login { get; set; } = string.Empty;

    /// <summary>Логин в верхнем регистре (FormC) — по нему обеспечивается уникальность без учёта регистра.</summary>
    public string LoginNormalized { get; set; } = string.Empty;

    /// <summary>Хеш пароля в формате pbkdf2-sha256. Открытый пароль нигде не хранится.</summary>
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>Отображаемое имя; если не задано, показывается логин.</summary>
    public string? DisplayName { get; set; }

    /// <summary>Часовой пояс пользователя в формате IANA, например <c>Europe/Moscow</c>.</summary>
    public string TimeZoneId { get; set; } = "UTC";

    public DateTime CreatedAt { get; set; }

    /// <summary>У заблокированного пользователя (<c>false</c>) сессии перестают действовать с первого же запроса.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Членство в комнате; пользователь состоит не более чем в одной комнате.</summary>
    public RoomMember? RoomMembership { get; set; }
}
