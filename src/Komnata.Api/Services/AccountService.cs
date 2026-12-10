using Komnata.Api.Common;
using Komnata.Domain.Entities;
using Komnata.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komnata.Api.Services;

/// <summary>Удаление аккаунта.</summary>
public sealed class AccountService(AppDbContext db, PendingObjectDeletionQueue deletionQueue)
{
    public sealed record DeletionResult(bool OwnedRoom, int Files);

    /// <summary>
    /// Удаляет аккаунт и все личные данные. Если пользователь — владелец комнаты, комната удаляется тоже,
    /// а аккаунты и личные данные остальных участников сохраняются.
    /// </summary>
    public async Task<DeletionResult> DeleteAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.LockUserAsync(userId, cancellationToken);

        var files = await db.Files.Where(file => file.OwnerUserId == userId).ToListAsync(cancellationToken);
        foreach (var file in files)
        {
            deletionQueue.Enqueue(file);
        }

        var ownedRooms = await db.Rooms.Where(room => room.OwnerUserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.Users.Where(user => user.Id == userId).ExecuteDeleteAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new DeletionResult(OwnedRoom: ownedRooms > 0, Files: files.Count);
    }
}
