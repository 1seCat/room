using Komnata.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Komnata.Infrastructure.Persistence;

/// <summary>
/// Построчные блокировки PostgreSQL. Берутся в коротких транзакциях там, где решение
/// принимается на основе текущего состояния (членство в комнате, квота хранилища, список изображений),
/// чтобы два одновременных запроса не прошли проверку одновременно.
/// </summary>
public static class AppDbContextLocks
{
    /// <summary>Блокирует строку пользователя: сериализует join/leave/create и резервирование квоты.</summary>
    public static Task<User> LockUserAsync(this AppDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        return db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {userId} FOR UPDATE").SingleAsync(cancellationToken);
    }

    /// <summary>Блокирует строку комнаты; <c>null</c>, если комната уже удалена.</summary>
    public static Task<Room?> LockRoomAsync(this AppDbContext db, Guid roomId, CancellationToken cancellationToken)
    {
        return db.Rooms.FromSqlInterpolated($"SELECT * FROM rooms WHERE id = {roomId} FOR UPDATE").SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// Блокирует строки файлов владельца в устойчивом порядке (по id), чтобы не создавать взаимных блокировок.
    /// Возвращает только файлы, принадлежащие владельцу.
    /// </summary>
    public static Task<List<StoredFile>> LockFilesAsync(this AppDbContext db, Guid ownerId, IReadOnlyCollection<Guid> fileIds, CancellationToken cancellationToken)
    {
        var ids = fileIds.ToArray();
        return db.Files
            .FromSqlInterpolated($"SELECT * FROM files WHERE owner_user_id = {ownerId} AND id = ANY({ids}) ORDER BY id FOR UPDATE")
            .ToListAsync(cancellationToken);
    }
}
