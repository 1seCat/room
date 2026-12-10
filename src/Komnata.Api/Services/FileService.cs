using System.Text;
using Komnata.Api.Common;
using Komnata.Domain;
using Komnata.Domain.Entities;
using Komnata.Infrastructure.Configuration;
using Komnata.Infrastructure.Images;
using Komnata.Infrastructure.Persistence;
using Komnata.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Komnata.Api.Services;

/// <summary>Загрузка и удаление файлов: проверка содержимого, миниатюра, квота 2 ГБ, хранилище.</summary>
public sealed class FileService(
    AppDbContext db,
    IObjectStorage storage,
    IImageProcessor imageProcessor,
    IOptions<ImageProcessingOptions> imageOptions,
    TimeProvider clock)
{
    /// <summary>
    /// Порядок: проверка содержимого и миниатюра → резервирование квоты в транзакции → загрузка в хранилище.
    /// Если хранилище недоступно, резервирование отменяется и квота не «зависает».
    /// </summary>
    public async Task<StoredFile> UploadAsync(Guid ownerId, string originalName, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        if (content.Length == 0)
        {
            throw new InvalidImageException("Файл пуст.");
        }

        if (content.Length > Limits.MaxFileSizeBytes)
        {
            throw TooLarge();
        }

        var inspected = imageProcessor.Inspect(content.Span);
        if ((long)inspected.Width * inspected.Height > imageOptions.Value.MaxPixels)
        {
            throw new InvalidImageException(
                $"Изображение слишком большое: {inspected.Width}×{inspected.Height}. Допустимо не более {imageOptions.Value.MaxPixels / 1_000_000} мегапикселей.");
        }

        // Полное декодирование: оборванный или повреждённый файл здесь будет отклонён.
        var thumbnail = imageProcessor.CreateThumbnail(content.Span, imageOptions.Value.ThumbnailMaxDimension, imageOptions.Value.ThumbnailQuality);

        var fileId = Guid.CreateVersion7();
        var file = new StoredFile
        {
            Id = fileId,
            OwnerUserId = ownerId,
            StorageKey = StorageKeys.Original(ownerId, fileId, inspected.Kind.FileExtension()),
            ThumbnailStorageKey = StorageKeys.Thumbnail(ownerId, fileId),
            OriginalName = SanitizeOriginalName(originalName),
            ContentType = inspected.Kind.ContentType(),
            Size = content.Length,
            Width = inspected.Width,
            Height = inspected.Height,
            Status = StoredFileStatus.Pending,
            CreatedAt = clock.GetUtcNow().UtcDateTime,
        };

        await using (var reservation = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            // Блокировка строки пользователя делает проверку квоты атомарной при параллельных загрузках.
            await db.LockUserAsync(ownerId, cancellationToken);
            var used = await RoomQueries.GetStorageUsedAsync(db, ownerId, cancellationToken);
            if (!StorageQuota.HasRoomFor(used, content.Length))
            {
                throw QuotaExceeded(used);
            }

            db.Files.Add(file);
            await db.SaveChangesAsync(cancellationToken);
            await reservation.CommitAsync(cancellationToken);
            db.Entry(file).State = EntityState.Detached;
        }

        try
        {
            using var original = new MemoryStream(content.ToArray(), writable: false);
            using var thumb = new MemoryStream(thumbnail, writable: false);
            await storage.PutAsync(file.StorageKey, original, file.ContentType, cancellationToken);
            await storage.PutAsync(file.ThumbnailStorageKey, thumb, StorageKeys.ThumbnailContentType, cancellationToken);
        }
        catch
        {
            await db.Files.Where(candidate => candidate.Id == fileId).ExecuteDeleteAsync(CancellationToken.None);
            throw;
        }

        return file;
    }

    /// <summary>Удаляет загруженный, но ещё не прикреплённый к записи файл.</summary>
    public async Task DeletePendingUploadAsync(
        Guid ownerId,
        Guid fileId,
        PendingObjectDeletionQueue deletionQueue,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var file = (await db.LockFilesAsync(ownerId, [fileId], cancellationToken)).SingleOrDefault()
            ?? throw new NotFoundException("Файл не найден.");
        if (file.Status != StoredFileStatus.Pending)
        {
            throw new ConflictException("Файл прикреплён к записи. Удалите его через редактирование записи.", "file_attached");
        }

        RecordFiles.DeleteWithContent(db, deletionQueue, [file]);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static PayloadTooLargeException TooLarge()
    {
        return new PayloadTooLargeException("file_too_large",
            $"Файл больше допустимого размера {Limits.MaxFileSizeBytes / 1024 / 1024} МБ.");
    }

    private static PayloadTooLargeException QuotaExceeded(long usedBytes)
    {
        const double megabyte = 1024 * 1024;
        return new PayloadTooLargeException("storage_quota_exceeded",
            $"Достигнут лимит хранилища {Limits.MaxUserStorageBytes / 1024 / 1024 / 1024} ГБ: занято {usedBytes / megabyte:F0} МБ, " +
            $"свободно {StorageQuota.Remaining(usedBytes) / megabyte:F0} МБ. Удалите часть изображений и повторите попытку.");
    }

    private static string SanitizeOriginalName(string? originalName)
    {
        // Храним только имя файла без пути и без управляющих символов — оно показывается в интерфейсе.
        var name = originalName?.Replace('\\', '/');
        name = name is null ? string.Empty : Path.GetFileName(name);
        var builder = new StringBuilder(name.Length);
        foreach (var symbol in name)
        {
            if (!char.IsControl(symbol))
            {
                builder.Append(symbol);
            }
        }

        var trimmed = builder.ToString().Trim();
        return trimmed.Length == 0
            ? "image"
            : trimmed.Length <= Limits.MaxOriginalNameLength ? trimmed : trimmed[..Limits.MaxOriginalNameLength];
    }
}
