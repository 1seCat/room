namespace Komnata.Domain.Entities;

/// <summary>Членство пользователя в комнате. Уникальный индекс по UserId исключает членство в нескольких комнатах.</summary>
public sealed class RoomMember
{
    public Guid RoomId { get; set; }

    public Guid UserId { get; set; }

    public RoomRole Role { get; set; }

    public DateTime JoinedAt { get; set; }

    public Room Room { get; set; } = null!;

    public User User { get; set; } = null!;
}
