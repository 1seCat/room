namespace Komnata.Domain.Entities;

/// <summary>Комната — закрытая группа пользователей. Открытый ключ комнаты не хранится.</summary>
public sealed class Room
{
    public Guid Id { get; set; }

    /// <summary>SHA-256 нормализованного ключа комнаты.</summary>
    public byte[] KeyHash { get; set; } = [];

    public Guid OwnerUserId { get; set; }

    public string Name { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public List<RoomMember> Members { get; set; } = [];
}
