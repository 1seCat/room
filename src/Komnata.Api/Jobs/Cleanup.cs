using Komnata.Api.Common;
using Komnata.Domain;
using Komnata.Domain.Entities;
using Komnata.Infrastructure.Persistence;
using Komnata.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Komnata.Api.Jobs;

/// <summary>
/// Удаляет объекты, поставленные в очередь на удаление, и сами задания.
/// Вызывается сразу после удаления записи или файла и повторяется фоновой задачей при сбое.
/// </summary>
public sealed class PendingDeletionProcessor(
    AppDbContext db,
    IObjectStorage storage,
    ILogger<PendingDeletionProcessor> logger)
{
    private const int BatchSize = 500;

    public async Task<bool> TryProcessAsync(CancellationToken cancellationToken)
    {
        try
        {
            await ProcessAsync(cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Не удалось удалить объекты из Object Storage; удаление будет повторено фоновой задачей.");
            return false;
        }
    }

    private async Task ProcessAsync(CancellationToken cancellationToken)
    {
        var batch = await db.PendingObjectDeletions
            .OrderBy(deletion => deletion.CreatedAt)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);
        if (batch.Count == 0)
        {
            return;
        }

        var keys = batch.SelectMany(deletion => deletion.GetKeys()).Distinct(StringComparer.Ordinal).ToList();
        var ids = batch.Select(deletion => deletion.Id).ToList();
        try
        {
            await storage.DeleteAsync(keys, cancellationToken);
            await db.PendingObjectDeletions
                .Where(deletion => ids.Contains(deletion.Id))
                .ExecuteDeleteAsync(cancellationToken);
            logger.LogInformation("Удалено объектов из Object Storage: {Count}", keys.Count);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var description = exception.Message.Length <= 1000 ? exception.Message : exception.Message[..1000];
            await db.PendingObjectDeletions
                .Where(deletion => ids.Contains(deletion.Id))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(deletion => deletion.Attempts, deletion => deletion.Attempts + 1)
                    .SetProperty(deletion => deletion.LastError, description), cancellationToken);
            throw;
        }
    }
}

/// <summary>Периодическая очистка: очередь удалений, незакреплённые загрузки, старые сессии.</summary>
public sealed class CleanupService(
    AppDbContext db,
    PendingDeletionProcessor deletionProcessor,
    PendingObjectDeletionQueue deletionQueue,
    IOptions<JobsOptions> options,
    TimeProvider clock,
    ILogger<CleanupService> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await deletionProcessor.TryProcessAsync(cancellationToken);
        var removedUploads = await RemoveStalePendingUploadsAsync(cancellationToken);
        await deletionProcessor.TryProcessAsync(cancellationToken);
        var removedSessions = await RemoveExpiredSessionsAsync(cancellationToken);
        logger.LogInformation(
            "Очистка завершена: незакреплённых загрузок {Uploads}, сессий {Sessions}",
            removedUploads, removedSessions);
    }

    // Строковое представление StoredFileStatus.Pending в базе (см. HasConversion<string>()).
    private const string PendingStatus = nameof(StoredFileStatus.Pending);

    private async Task<int> RemoveStalePendingUploadsAsync(CancellationToken cancellationToken)
    {
        var threshold = clock.GetUtcNow().UtcDateTime.AddHours(-Math.Max(1, options.Value.PendingUploadHours));
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // SKIP LOCKED: файл, который в этот момент прикрепляют к записи, не трогаем.
        var stale = await db.Files
            .FromSqlInterpolated($"SELECT * FROM files WHERE status = {PendingStatus} AND created_at < {threshold} ORDER BY id LIMIT 500 FOR UPDATE SKIP LOCKED")
            .ToListAsync(cancellationToken);
        foreach (var file in stale)
        {
            deletionQueue.Enqueue(file);
            db.Files.Remove(file);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return stale.Count;
    }

    private Task<int> RemoveExpiredSessionsAsync(CancellationToken cancellationToken)
    {
        var threshold = clock.GetUtcNow().UtcDateTime.AddDays(-7);
        return db.Sessions
            .Where(session => session.ExpiresAt < threshold || (session.RevokedAt != null && session.RevokedAt < threshold))
            .ExecuteDeleteAsync(cancellationToken);
    }
}

/// <summary>Фоновая задача очистки для постоянно работающего процесса (локальная разработка, always-on).</summary>
internal sealed class CleanupBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<JobsOptions> options,
    TimeProvider clock,
    ILogger<CleanupBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var period = TimeSpan.FromMinutes(Math.Clamp(options.Value.CleanupIntervalMinutes, 1, 1440));
        using var timer = new PeriodicTimer(period, clock);
        try
        {
            do
            {
                try
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<CleanupService>().RunAsync(stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "Ошибка фоновой очистки; следующая попытка через {Period}.", period);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Нормальное завершение при остановке приложения.
        }
    }
}
