using System.Text;
using Komnata.Api.Auth;
using Komnata.Api.Common;
using Komnata.Api.Jobs;
using Komnata.Api.Services;
using Komnata.Domain;
using Komnata.Domain.Entities;
using Komnata.Infrastructure.Images;
using Komnata.Infrastructure.Persistence;
using Komnata.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace Komnata.Api.Features.Files;

public sealed record FileDto(
    Guid Id,
    string OriginalName,
    string ContentType,
    long Size,
    int Width,
    int Height,
    string Url,
    string? ThumbnailUrl,
    DateTime CreatedAt);

/// <summary>
/// Изображения: загрузка с проверкой фактического формата, квотой 2 ГБ и миниатюрой;
/// выдача через API-прокси после проверки прав. Публичного доступа к бакету нет.
/// </summary>
internal static class FileEndpoints
{
    private const string ThumbnailVariant = "thumbnail";

    public static IEndpointRouteBuilder MapFileEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/files").WithTags("Файлы");

        group.MapPost("/", Upload)
            // CSRF проверяется общим посредником для всего /api, поэтому встроенную проверку формы отключаем.
            .DisableAntiforgery()
            .WithSummary("Загрузить изображение JPEG, PNG или WebP (multipart/form-data, поле file). До 10 МБ")
            .Produces<FileDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        group.MapGet("/{fileId:guid}", Download)
            .WithSummary("Получить оригинал или миниатюру (?variant=thumbnail). Доступен владельцу и участникам его комнаты")
            .Produces(StatusCodes.Status200OK, contentType: "application/octet-stream")
            .Produces(StatusCodes.Status304NotModified)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/{fileId:guid}", Delete)
            .WithSummary("Удалить файл, ещё не прикреплённый к записи")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> Upload(
        IFormFile? file,
        CurrentUser user,
        FileService files,
        IAuditLog audit,
        FileUrlBuilder urls,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            throw new InvalidImageException("Файл не передан или пуст.");
        }

        if (file.Length > Limits.MaxFileSizeBytes)
        {
            throw new PayloadTooLargeException("file_too_large",
                $"Файл больше допустимого размера {Limits.MaxFileSizeBytes / 1024 / 1024} МБ.");
        }

        using var buffer = new MemoryStream((int)file.Length);
        await file.CopyToAsync(buffer, cancellationToken);
        var stored = await files.UploadAsync(user.Id, file.FileName, buffer.ToArray(), cancellationToken);
        audit.Write("file.uploaded", user.Id, stored.Id, new { stored.Size, stored.ContentType });
        return TypedResults.Created($"/api/files/{stored.Id:D}", ToDto(stored, urls));
    }

    private static async Task<IResult> Download(
        Guid fileId,
        CurrentUser user,
        AppDbContext db,
        IObjectStorage storage,
        HttpContext httpContext,
        string? variant,
        CancellationToken cancellationToken)
    {
        var file = await db.Files
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == fileId, cancellationToken)
            ?? throw new NotFoundException("Файл не найден.");

        // Владелец видит все свои файлы, включая ещё не прикреплённые. Другим файл доступен,
        // только если он прикреплён к записи и его владелец состоит с ними в одной комнате.
        if (file.OwnerUserId != user.Id)
        {
            if (file.Status != StoredFileStatus.Attached)
            {
                throw new NotFoundException("Файл не найден.");
            }

            await SharedAccess.RequireCanViewAsync(db, user, file.OwnerUserId, cancellationToken);
        }

        var useThumbnail = string.Equals(variant, ThumbnailVariant, StringComparison.OrdinalIgnoreCase)
            && file.ThumbnailStorageKey is not null;
        var key = useThumbnail ? file.ThumbnailStorageKey! : file.StorageKey;
        var stored = await storage.OpenReadAsync(key, cancellationToken);

        var etag = useThumbnail ? $"\"{file.Id:N}-thumb\"" : $"\"{file.Id:N}\"";
        // Стандартная форма RFC 6266: ASCII-имя для старых клиентов и filename* с UTF-8 — для остальных.
        var fileName = BuildContentDisposition(file.OriginalName);

        // Заголовки выставляются в OnStarting: к этому моменту Results.Stream уже записал свои,
        // и наши гарантированно попадают в ответ.
        httpContext.Response.OnStarting(
            () =>
            {
                httpContext.Response.Headers.CacheControl = "private, max-age=86400";
                httpContext.Response.Headers.ContentDisposition = fileName;
                return Task.CompletedTask;
            });

        return Results.Stream(
            stored.Content,
            contentType: useThumbnail ? StorageKeys.ThumbnailContentType : file.ContentType,
            lastModified: new DateTimeOffset(DateTime.SpecifyKind(stored.LastModified, DateTimeKind.Utc)),
            entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue(etag),
            enableRangeProcessing: false);
    }

    private static async Task<IResult> Delete(
        Guid fileId,
        CurrentUser user,
        FileService files,
        PendingObjectDeletionQueue deletionQueue,
        PendingDeletionProcessor deletionProcessor,
        IAuditLog audit,
        CancellationToken cancellationToken)
    {
        await files.DeletePendingUploadAsync(user.Id, fileId, deletionQueue, cancellationToken);
        audit.Write("file.deleted", user.Id, fileId);
        await deletionProcessor.TryProcessAsync(CancellationToken.None);
        return TypedResults.NoContent();
    }

    private static string BuildContentDisposition(string originalName)
    {
        var asciiName = new StringBuilder(originalName.Length);
        foreach (var symbol in originalName)
        {
            asciiName.Append(symbol is >= ' ' and <= '~' && symbol is not ('"' or '\\') ? symbol : '_');
        }

        if (asciiName.Length == 0)
        {
            asciiName.Append("image");
        }

        return $"inline; filename=\"{asciiName}\"; filename*=UTF-8''{Uri.EscapeDataString(originalName)}";
    }

    private static FileDto ToDto(StoredFile file, FileUrlBuilder urls)
    {
        var addresses = urls.Build(file);
        return new FileDto(
            file.Id,
            file.OriginalName,
            file.ContentType,
            file.Size,
            file.Width,
            file.Height,
            addresses.Url,
            addresses.ThumbnailUrl,
            file.CreatedAt);
    }
}
