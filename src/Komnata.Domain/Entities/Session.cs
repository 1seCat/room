namespace Komnata.Domain.Entities;

/// <summary>
/// Серверная сессия. В cookie хранится случайный токен, в базе — только его хеш,
/// поэтому утечка базы не позволяет подделать cookie.
/// </summary>
public sealed class Session
{
    public Guid Id { get; set; }

    /// <summary>SHA-256 токена из cookie.</summary>
    public byte[] TokenHash { get; set; } = [];

    public Guid UserId { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>Момент окончания сессии; продлевается при активности пользователя.</summary>
    public DateTime ExpiresAt { get; set; }

    /// <summary>Момент принудительного завершения (выход, смена пароля, блокировка).</summary>
    public DateTime? RevokedAt { get; set; }

    public User User { get; set; } = null!;
}
