using Komnata.Api.Auth;
using Komnata.Domain;
using Komnata.Domain.Entities;
using Komnata.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.EntityFrameworkCore;

namespace Komnata.Api.Common;

public sealed class RateLimitOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>Сколько запросов регистрации и входа разрешено с одного IP за окно.</summary>
    public int AuthPermitLimit { get; set; } = 10;

    public int AuthWindowSeconds { get; set; } = 60;
}

public sealed class FrontendOptions
{
    public const string SectionName = "Cors";

    /// <summary>
    /// Адреса фронтенда, которым разрешено отправлять запросы с cookie.
    /// Фронтенд и API должны быть на одном сайте (например, app.example.ru и api.example.ru),
    /// иначе браузер не отправит cookie с SameSite=Lax.
    /// </summary>
    public string[] AllowedOrigins { get; set; } = [];
}

public sealed class JobsOptions
{
    public const string SectionName = "Jobs";

    /// <summary>Фоновая очистка внутри процесса. В Serverless Containers процесс останавливается между запросами,
    /// поэтому там очистку дополнительно запускают по расписанию через POST /api/internal/cleanup.</summary>
    public bool Enabled { get; set; } = true;

    public int CleanupIntervalMinutes { get; set; } = 15;

    /// <summary>Через сколько часов удаляется загруженный, но так и не прикреплённый к записи файл.</summary>
    public int PendingUploadHours { get; set; } = 24;

    /// <summary>Секрет для POST /api/internal/cleanup. Пусто — эндпоинт выключен.</summary>
    public string InternalKey { get; set; } = string.Empty;
}

public sealed class ApiDocumentationOptions
{
    public const string SectionName = "OpenApi";

    public bool Enabled { get; set; }
}

public sealed class ProxyOptions
{
    public const string SectionName = "Proxy";

    /// <summary>
    /// Доверять заголовкам X-Forwarded-For и X-Forwarded-Proto от платформенного прокси.
    /// Нужно, чтобы корректно определять IP клиента (rate limiting) и схему запроса.
    /// Приложение должно быть доступно только через прокси платформы.
    /// </summary>
    public bool TrustForwardedHeaders { get; set; } = true;
}

/// <summary>Ставит файлы в очередь на удаление из хранилища. Строки очереди сохраняются в транзакции вызывающего кода.</summary>
public sealed class PendingObjectDeletionQueue(AppDbContext db, TimeProvider clock)
{
    public void Enqueue(StoredFile file)
    {
        db.PendingObjectDeletions.Add(new PendingObjectDeletion
        {
            Id = Guid.CreateVersion7(),
            StorageKey = file.StorageKey,
            ThumbnailStorageKey = file.ThumbnailStorageKey,
            CreatedAt = clock.GetUtcNow().UtcDateTime,
        });
    }
}

/// <summary>Общие операции с изображениями записей (стикеров и записей календаря).</summary>
public static class RecordFiles
{
    /// <summary>Отклоняет повторяющиеся идентификаторы файлов в списке.</summary>
    public static void EnsureNoDuplicates(IReadOnlyList<Guid>? fileIds)
    {
        if (fileIds is not null && fileIds.Distinct().Count() != fileIds.Count)
        {
            throw new InvalidInputException("imageFileIds", "Список изображений содержит повторы.");
        }
    }

    /// <summary>
    /// Проверяет новые для записи файлы: они должны быть загружены владельцем и ещё не прикреплены.
    /// Строки файлов блокируются до конца транзакции, чтобы параллельное сохранение не прикрепило их дважды.
    /// </summary>
    public static async Task<List<StoredFile>> LockAttachableFilesAsync(
        AppDbContext db,
        Guid ownerId,
        IReadOnlyCollection<Guid> fileIds,
        CancellationToken cancellationToken)
    {
        if (fileIds.Count == 0)
        {
            return [];
        }

        var files = await db.LockFilesAsync(ownerId, fileIds, cancellationToken);
        if (files.Count != fileIds.Count)
        {
            throw new InvalidInputException("imageFileIds", "Часть изображений не найдена среди ваших загрузок.");
        }

        if (files.Any(file => file.Status != StoredFileStatus.Pending))
        {
            throw new InvalidInputException("imageFileIds", "Некоторые изображения уже прикреплены к другой записи.");
        }

        return files;
    }

    /// <summary>Удаляет файлы вместе с содержимым: метаданные удаляются сразу, объекты хранилища — через очередь.</summary>
    public static void DeleteWithContent(AppDbContext db, PendingObjectDeletionQueue queue, IEnumerable<StoredFile> files)
    {
        foreach (var file in files)
        {
            queue.Enqueue(file);
            db.Files.Remove(file);
        }
    }
}

/// <summary>Проверки прав доступа к данным других пользователей.</summary>
public static class SharedAccess
{
    /// <summary>
    /// Данные пользователя видит он сам и участники его комнаты. Если права нет, отвечаем «не найдено»,
    /// чтобы по идентификатору нельзя было узнать о существовании пользователей другой комнаты.
    /// </summary>
    public static async Task RequireCanViewAsync(AppDbContext db, CurrentUser user, Guid targetUserId, CancellationToken cancellationToken)
    {
        if (user.Id == targetUserId)
        {
            return;
        }

        var roomId = user.RoomId;
        if (roomId is { } && await db.RoomMembers.AnyAsync(member => member.UserId == targetUserId && member.RoomId == roomId, cancellationToken))
        {
            return;
        }

        throw new NotFoundException("Пользователь не найден или не состоит в вашей комнате.");
    }
}

public sealed record UserDto(Guid Id, string Login, string DisplayName, string TimeZoneId, DateTime CreatedAt);

public sealed record RoomDto(Guid Id, string Name, RoomRole Role, bool IsOwner, int MemberCount);

public sealed record FileUrls(string Url, string? ThumbnailUrl);

public static class Mappings
{
    public static UserDto ToDto(this User user)
    {
        return new UserDto(user.Id, user.Login, user.DisplayName ?? user.Login, user.TimeZoneId, user.CreatedAt);
    }
}

/// <summary>Строит абсолютные адреса файлов для ответов API.</summary>
public sealed class FileUrlBuilder(IHttpContextAccessor httpContextAccessor)
{
    public FileUrls Build(StoredFile file)
    {
        var baseUrl = GetBaseUrl();
        var url = $"{baseUrl}/api/files/{file.Id:D}";
        return new FileUrls(url, file.ThumbnailStorageKey is null ? null : $"{url}?variant=thumbnail");
    }

    private string GetBaseUrl()
    {
        var request = httpContextAccessor.HttpContext?.Request;
        // BuildAbsolute возвращает адрес с завершающим «/» — убираем его, чтобы не получить «//api/...».
        return request is null ? string.Empty : UriHelper.BuildAbsolute(request.Scheme, request.Host, request.PathBase).TrimEnd('/');
    }
}
