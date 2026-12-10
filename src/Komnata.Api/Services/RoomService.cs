using Komnata.Api.Auth;
using Komnata.Api.Common;
using Komnata.Domain;
using Komnata.Domain.Entities;
using Komnata.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komnata.Api.Services;

public sealed record RoomWithKey(Room Room, string Key);

/// <summary>
/// Операции с комнатой. Любое решение принимается по свежему состоянию базы внутри короткой транзакции
/// с построчной блокировкой, поэтому одновременные запросы (например, join и удаление комнаты) не создают неконсистентности.
/// </summary>
public sealed class RoomService(AppDbContext db, TimeProvider clock)
{
    public const string AlreadyInRoomMessage = "Вы уже состоите в комнате. Сначала покините её.";
    public const string OwnerMustTransferMessage =
        "Владелец не может покинуть комнату. Сначала передайте права другому участнику или удалите комнату.";
    public const string OwnerOnlyMessage = "Это действие доступно только владельцу комнаты.";

    /// <summary>Создаёт комнату; пользователь становится её владельцем. Ключ возвращается в открытом виде один раз.</summary>
    public async Task<RoomWithKey> CreateAsync(Guid ownerId, string name, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Блокировка строки пользователя сериализует create/join/leave для одного пользователя.
        await db.LockUserAsync(ownerId, cancellationToken);
        if (await db.RoomMembers.AnyAsync(member => member.UserId == ownerId, cancellationToken))
        {
            throw new ConflictException(AlreadyInRoomMessage, "already_in_room");
        }

        var key = RoomKey.Generate();
        var room = new Room
        {
            Id = Guid.CreateVersion7(),
            KeyHash = RoomKey.Hash(RoomKey.Normalize(key)),
            OwnerUserId = ownerId,
            Name = name,
            CreatedAt = now,
        };
        db.Rooms.Add(room);
        db.RoomMembers.Add(new RoomMember
        {
            RoomId = room.Id,
            UserId = ownerId,
            Role = RoomRole.Owner,
            JoinedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new RoomWithKey(room, key);
    }

    /// <summary>Подключает пользователя к комнате по ключу. Неверный ключ — 400 с пояснением.</summary>
    public async Task<Room> JoinAsync(Guid userId, string rawKey, CancellationToken cancellationToken)
    {
        var normalized = RoomKey.Normalize(rawKey);
        if (!RoomKey.IsValid(normalized))
        {
            throw new InvalidInputException("roomKey", AuthService.InvalidRoomKeyMessage);
        }

        var keyHash = RoomKey.Hash(normalized);
        var now = clock.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        await db.LockUserAsync(userId, cancellationToken);
        if (await db.RoomMembers.AnyAsync(member => member.UserId == userId, cancellationToken))
        {
            throw new ConflictException(AlreadyInRoomMessage, "already_in_room");
        }

        var found = await db.Rooms.SingleOrDefaultAsync(room => room.KeyHash == keyHash, cancellationToken);
        // Блокируем комнату до конца транзакции, чтобы её не удалили и не перегенерировали ключ параллельным запросом.
        var room = found is null ? null : await db.LockRoomAsync(found.Id, cancellationToken);
        if (room is null)
        {
            throw new InvalidInputException("roomKey", AuthService.InvalidRoomKeyMessage);
        }

        db.RoomMembers.Add(new RoomMember
        {
            RoomId = room.Id,
            UserId = userId,
            Role = RoomRole.Member,
            JoinedAt = now,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // Уникальный индекс room_members.user_id — последняя линия защиты от членства в двух комнатах.
            throw new ConflictException(AlreadyInRoomMessage, "already_in_room");
        }

        await transaction.CommitAsync(cancellationToken);
        return room;
    }

    /// <summary>Выход из комнаты. Владелец сначала обязан передать права или удалить комнату.</summary>
    public async Task LeaveAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.LockUserAsync(userId, cancellationToken);

        var membership = await db.RoomMembers.SingleOrDefaultAsync(member => member.UserId == userId, cancellationToken)
            ?? throw new ConflictException("Вы не состоите в комнате.", "not_in_room");
        if (!RoomAccess.CanLeaveRoom(membership.Role))
        {
            throw new ConflictException(OwnerMustTransferMessage, "owner_must_transfer");
        }

        db.RoomMembers.Remove(membership);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Передача прав владельца другому участнику комнаты; прежний владелец становится участником.</summary>
    public async Task<Room> TransferOwnershipAsync(Guid ownerId, Guid targetUserId, CancellationToken cancellationToken)
    {
        if (targetUserId == ownerId)
        {
            throw new InvalidInputException("targetUserId", "Нельзя передать права самому себе.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var room = await LockOwnedRoomAsync(ownerId, cancellationToken);

        var target = await db.RoomMembers
            .SingleOrDefaultAsync(member => member.RoomId == room.Id && member.UserId == targetUserId, cancellationToken)
            ?? throw new InvalidInputException("targetUserId", "Этот пользователь не является участником комнаты.");

        var current = await db.RoomMembers
            .SingleAsync(member => member.RoomId == room.Id && member.UserId == ownerId, cancellationToken);

        target.Role = RoomRole.Owner;
        current.Role = RoomRole.Member;
        room.OwnerUserId = targetUserId;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return room;
    }

    /// <summary>Удаляет комнату: ключ перестаёт действовать, членство всех участников прекращается.</summary>
    public async Task<Room> DeleteAsync(Guid ownerId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var room = await LockOwnedRoomAsync(ownerId, cancellationToken);

        // Каскад базы данных удаляет все членства в этой комнате.
        await db.Rooms.Where(candidate => candidate.Id == room.Id).ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return room;
    }

    /// <summary>Перегенерирует ключ комнаты; старый ключ сразу перестаёт действовать.</summary>
    public async Task<string> RegenerateKeyAsync(Guid ownerId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var room = await LockOwnedRoomAsync(ownerId, cancellationToken);

        var key = RoomKey.Generate();
        room.KeyHash = RoomKey.Hash(RoomKey.Normalize(key));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return key;
    }

    /// <summary>Блокирует комнату текущего пользователя и проверяет, что он её владелец.</summary>
    private async Task<Room> LockOwnedRoomAsync(Guid ownerId, CancellationToken cancellationToken)
    {
        var roomId = await db.RoomMembers
            .Where(member => member.UserId == ownerId && member.Role == RoomRole.Owner)
            .Select(member => (Guid?)member.RoomId)
            .SingleOrDefaultAsync(cancellationToken);
        if (roomId is null)
        {
            throw new ForbiddenException(OwnerOnlyMessage);
        }

        return await db.LockRoomAsync(roomId.Value, cancellationToken)
            ?? throw new NotFoundException("Комната больше не существует.");
    }
}
