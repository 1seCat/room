using Komnata.Api.Common;
using Komnata.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komnata.Api.Services;

/// <summary>Запросы о текущей комнате пользователя.</summary>
public static class RoomQueries
{
    public static async Task<RoomDto?> GetCurrentAsync(AppDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        var row = await (
                from member in db.RoomMembers.AsNoTracking()
                join room in db.Rooms.AsNoTracking() on member.RoomId equals room.Id
                where member.UserId == userId
                select new { room.Id, room.Name, member.Role, room.OwnerUserId })
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var memberCount = await db.RoomMembers.CountAsync(member => member.RoomId == row.Id, cancellationToken);
        return new RoomDto(row.Id, row.Name, row.Role, row.OwnerUserId == userId, memberCount);
    }

    public static async Task<long> GetStorageUsedAsync(AppDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        return await db.Files
            .Where(file => file.OwnerUserId == userId)
            .SumAsync(file => (long?)file.Size, cancellationToken) ?? 0;
    }
}
