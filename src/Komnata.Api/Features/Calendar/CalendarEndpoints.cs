using FluentValidation;
using Komnata.Api.Auth;
using Komnata.Api.Common;
using Komnata.Api.Features.Auth;
using Komnata.Api.Features.Boards;
using Komnata.Api.Jobs;
using Komnata.Api.Services;
using Komnata.Domain;
using Komnata.Domain.Entities;
using Komnata.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komnata.Api.Features.Calendar;

public sealed record CalendarRecordDto(
    Guid Id,
    DateTime DateTimeUtc,
    string TimeZoneId,
    DateTime LocalDateTime,
    int UtcOffsetMinutes,
    DateOnly LocalDate,
    string Title,
    string Text,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<ImageDto> Images);

public sealed record CalendarRecordsResponse(Guid UserId, IReadOnlyList<CalendarRecordDto> Records);

/// <summary>
/// Запись календаря: локальное время без смещения и часовой пояс IANA. Сервер сам вычисляет момент UTC,
/// поэтому неоднозначные и несуществующие локальные времена (переводы часов) обрабатываются одинаково для всех клиентов.
/// </summary>
public sealed record SaveCalendarRecordRequest(
    DateTime LocalDateTime,
    string TimeZoneId,
    string Title,
    string Text,
    IReadOnlyList<Guid>? ImageFileIds = null);

internal static class CalendarValidation
{
    public const string UnknownZone = "Неизвестный часовой пояс. Укажите идентификатор IANA, например Europe/Moscow.";

    public const string LocalTimeOnly =
        "Передавайте локальное время без смещения (например, 2026-12-01T15:30:00): часовой пояс задаётся полем timeZoneId.";

    public const string UnsupportedYear = "Дата должна находиться в диапазоне от 1900 до 2100 года.";
}

internal sealed class SaveCalendarRecordRequestValidator : AbstractValidator<SaveCalendarRecordRequest>
{
    public SaveCalendarRecordRequestValidator()
    {
        RuleFor(request => request.TimeZoneId)
            .NotEmpty().WithMessage("Укажите часовой пояс записи.")
            .Must(timeZoneId => CalendarTime.TryResolveZone(timeZoneId, out _)).WithMessage(CalendarValidation.UnknownZone);

        RuleFor(request => request.LocalDateTime)
            // Значение со смещением («+03:00») или «Z» даёт Kind != Unspecified: такой момент нельзя однозначно
            // интерпретировать как локальное время пояса, поэтому отклоняем.
            .Must(local => local.Kind == DateTimeKind.Unspecified).WithMessage(CalendarValidation.LocalTimeOnly)
            .Must(local => local.Year is >= 1900 and <= 2100).WithMessage(CalendarValidation.UnsupportedYear);

        RuleFor(request => request.Title).TitleRules();
        RuleFor(request => request.Text).TextRules();
        RuleFor(request => request.ImageFileIds).ImageListRules();
    }
}

/// <summary>Личные календари: просмотр доступен участникам одной комнаты, изменения — только владельцу.</summary>
internal static class CalendarEndpoints
{
    private const string RecordNotFound = "Запись календаря не найдена.";

    public static IEndpointRouteBuilder MapCalendarEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/calendar").WithTags("Календарь");

        group.MapGet("/users/{userId:guid}/records", ListRecords)
            .WithSummary("Записи календаря пользователя: своя или участника своей комнаты. Необязательные фильтры: fromUtc, toUtc, search")
            .Produces<CalendarRecordsResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/me/records", CreateRecord)
            .AddEndpointFilter<ValidationFilter<SaveCalendarRecordRequest>>()
            .WithSummary("Создать запись: локальное время + часовой пояс IANA + изображения")
            .Produces<CalendarRecordDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem();

        group.MapPut("/me/records/{recordId:guid}", UpdateRecord)
            .AddEndpointFilter<ValidationFilter<SaveCalendarRecordRequest>>()
            .WithSummary("Изменить запись и список изображений")
            .Produces<CalendarRecordDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/me/records/{recordId:guid}", DeleteRecord)
            .WithSummary("Удалить запись вместе с изображениями")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> ListRecords(
        Guid userId,
        CurrentUser user,
        AppDbContext db,
        FileUrlBuilder urls,
        DateTime? fromUtc,
        DateTime? toUtc,
        string? search,
        CancellationToken cancellationToken)
    {
        await SharedAccess.RequireCanViewAsync(db, user, userId, cancellationToken);

        var from = fromUtc is { } fromValue ? ToUtc(fromValue) : (DateTime?)null;
        var to = toUtc is { } toValue ? ToUtc(toValue) : (DateTime?)null;
        if (from is not null && to is not null && from >= to)
        {
            throw new InvalidInputException("toUtc", "Конец диапазона должен быть позже его начала.");
        }

        var query = db.CalendarRecords.AsNoTracking().Where(entry => entry.UserId == userId);
        if (from is { } rangeStart)
        {
            query = query.Where(entry => entry.DateTimeUtc >= rangeStart);
        }

        if (to is { } rangeEnd)
        {
            query = query.Where(entry => entry.DateTimeUtc < rangeEnd);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = ImageMappings.ToLikePattern(search);
            query = query.Where(entry => EF.Functions.ILike(entry.Title, pattern) || EF.Functions.ILike(entry.Text, pattern));
        }

        var entries = await query
            .OrderBy(entry => entry.DateTimeUtc)
            .ThenBy(entry => entry.Id)
            .Include(entry => entry.Images)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        var files = await ImageMappings.LoadFilesAsync(db, entries.SelectMany(entry => entry.Images).Select(image => image.FileId), cancellationToken);
        return TypedResults.Ok(new CalendarRecordsResponse(
            userId,
            entries.Select(entry => ToDto(entry, files, urls)).ToList()));
    }

    private static async Task<IResult> CreateRecord(
        SaveCalendarRecordRequest request,
        CurrentUser user,
        AppDbContext db,
        IAuditLog audit,
        FileUrlBuilder urls,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        RecordFiles.EnsureNoDuplicates(request.ImageFileIds);
        var zone = RequireZone(request.TimeZoneId);
        // Несуществующее локальное время (весенний перевод часов) здесь получит 400 с пояснением.
        var resolution = CalendarTime.Resolve(request.LocalDateTime, zone);
        IReadOnlyList<Guid> fileIds = request.ImageFileIds ?? [];

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var files = await RecordFiles.LockAttachableFilesAsync(db, user.Id, fileIds, cancellationToken);

        var now = clock.GetUtcNow().UtcDateTime;
        var entry = new CalendarRecord
        {
            Id = Guid.CreateVersion7(),
            UserId = user.Id,
            DateTimeUtc = resolution.UtcDateTime,
            TimeZoneId = zone.Id,
            Title = request.Title.Trim(),
            Text = request.Text ?? string.Empty,
            CreatedAt = now,
            UpdatedAt = now,
        };
        ApplyDesiredImages(db, entry, fileIds, files);
        db.CalendarRecords.Add(entry);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        audit.Write("calendar_record.created", user.Id, entry.Id, new { zone = entry.TimeZoneId, ambiguous = resolution.IsAmbiguous });
        return TypedResults.Created($"/api/calendar/me/records/{entry.Id:D}", await ToDtoAsync(entry, db, urls, cancellationToken));
    }

    private static async Task<IResult> UpdateRecord(
        Guid recordId,
        SaveCalendarRecordRequest request,
        CurrentUser user,
        AppDbContext db,
        PendingObjectDeletionQueue deletionQueue,
        PendingDeletionProcessor deletionProcessor,
        IAuditLog audit,
        FileUrlBuilder urls,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        RecordFiles.EnsureNoDuplicates(request.ImageFileIds);
        var zone = RequireZone(request.TimeZoneId);
        var resolution = CalendarTime.Resolve(request.LocalDateTime, zone);
        IReadOnlyList<Guid> desiredFileIds = request.ImageFileIds ?? [];

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var entry = await LockOwnRecordAsync(db, user.Id, recordId, cancellationToken);

        var removed = entry.Images.Where(image => !desiredFileIds.Contains(image.FileId)).ToList();
        var removedFileIds = removed.Select(image => image.FileId).ToList();
        await DetachImagesAsync(db.CalendarRecordImages, removed, cancellationToken);
        List<StoredFile> removedFiles = removedFileIds.Count == 0
            ? []
            : await db.Files.Where(file => removedFileIds.Contains(file.Id)).ToListAsync(cancellationToken);
        RecordFiles.DeleteWithContent(db, deletionQueue, removedFiles);
        entry.Images.RemoveAll(removed.Contains);

        var keptFileIds = entry.Images.Select(image => image.FileId).ToHashSet();
        var newFileIds = desiredFileIds.Distinct().Where(fileId => !keptFileIds.Contains(fileId)).ToList();
        var newFiles = await RecordFiles.LockAttachableFilesAsync(db, user.Id, newFileIds, cancellationToken);
        ApplyDesiredImages(db, entry, desiredFileIds, newFiles);

        entry.DateTimeUtc = resolution.UtcDateTime;
        entry.TimeZoneId = zone.Id;
        entry.Title = request.Title.Trim();
        entry.Text = request.Text ?? string.Empty;
        entry.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        audit.Write("calendar_record.updated", user.Id, entry.Id, new { images = entry.Images.Count });
        await deletionProcessor.TryProcessAsync(cancellationToken);
        return TypedResults.Ok(await ToDtoAsync(entry, db, urls, cancellationToken));
    }

    private static async Task<IResult> DeleteRecord(
        Guid recordId,
        CurrentUser user,
        AppDbContext db,
        PendingObjectDeletionQueue deletionQueue,
        PendingDeletionProcessor deletionProcessor,
        IAuditLog audit,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var entry = await LockOwnRecordAsync(db, user.Id, recordId, cancellationToken);

        var fileIds = entry.Images.Select(image => image.FileId).ToList();
        List<StoredFile> files = fileIds.Count == 0
            ? []
            : await db.Files.Where(file => fileIds.Contains(file.Id)).ToListAsync(cancellationToken);
        RecordFiles.DeleteWithContent(db, deletionQueue, files);

        // Изображения удаляются каскадом базы данных вместе с записью.
        // Отслеживаемые строки изображений убираем из трекера: иначе EF попытается удалить их повторно.
        // Перебираем копию: отсоединение убирает элемент из навигационной коллекции.
        foreach (var image in entry.Images.ToList())
        {
            db.Entry(image).State = EntityState.Detached;
        }

        entry.Images.Clear();
        await db.CalendarRecords.Where(candidate => candidate.Id == entry.Id).ExecuteDeleteAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        audit.Write("calendar_record.deleted", user.Id, entry.Id, new { images = fileIds.Count });
        await deletionProcessor.TryProcessAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static TimeZoneInfo RequireZone(string timeZoneId)
    {
        return CalendarTime.TryResolveZone(timeZoneId, out var zone)
            ? zone
            : throw new InvalidInputException("timeZoneId", CalendarValidation.UnknownZone);
    }

    /// <summary>Блокирует запись владельца до конца транзакции; чужая и отсутствующая запись одинаково дают 404.</summary>
    private static async Task<CalendarRecord> LockOwnRecordAsync(AppDbContext db, Guid ownerId, Guid recordId, CancellationToken cancellationToken)
    {
        return await db.CalendarRecords
                   .FromSqlInterpolated($"SELECT * FROM calendar_records WHERE id = {recordId} AND user_id = {ownerId} FOR UPDATE")
                   .Include(entry => entry.Images)
                   .SingleOrDefaultAsync(cancellationToken)
               ?? throw new NotFoundException(RecordNotFound);
    }

    /// <summary>
    /// Удаляет строки изображений напрямую и убирает их из трекера. Если удалять их через трекер
    /// вместе с файлами, каскад базы данных удаляет строку раньше команды EF, и EF сообщает об ошибке конкурентности.
    /// </summary>
    private static async Task DetachImagesAsync(
        Microsoft.EntityFrameworkCore.DbSet<CalendarRecordImage> set,
        List<CalendarRecordImage> removed,
        CancellationToken cancellationToken)
    {
        if (removed.Count == 0)
        {
            return;
        }

        var imageIds = removed.Select(image => image.Id).ToList();
        await set.Where(image => imageIds.Contains(image.Id)).ExecuteDeleteAsync(cancellationToken);
        foreach (var image in removed)
        {
            set.Entry(image).State = EntityState.Detached;
        }
    }

    private static void ApplyDesiredImages(AppDbContext db, CalendarRecord entry, IReadOnlyList<Guid> desiredFileIds, IReadOnlyList<StoredFile> newFiles)
    {
        foreach (var file in newFiles)
        {
            file.Status = StoredFileStatus.Attached;
        }

        var imagesByFileId = entry.Images.ToDictionary(image => image.FileId);
        foreach (var fileId in desiredFileIds)
        {
            if (!imagesByFileId.TryGetValue(fileId, out var image))
            {
                image = new CalendarRecordImage { Id = Guid.CreateVersion7(), CalendarRecordId = entry.Id, FileId = fileId };
                // Ключ задан заранее, поэтому помечаем запись как новую: иначе EF считает её уже существующей
                // и при сохранении делает UPDATE вместо INSERT.
                entry.Images.Add(image);
                db.Entry(image).State = EntityState.Added;
                imagesByFileId[fileId] = image;
            }
        }

        for (var index = 0; index < desiredFileIds.Count; index++)
        {
            imagesByFileId[desiredFileIds[index]].SortOrder = index;
        }
    }

    private static DateTime ToUtc(DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };
    }

    private static async Task<CalendarRecordDto> ToDtoAsync(
        CalendarRecord entry,
        AppDbContext db,
        FileUrlBuilder urls,
        CancellationToken cancellationToken)
    {
        var files = await ImageMappings.LoadFilesAsync(db, entry.Images.Select(image => image.FileId), cancellationToken);
        return ToDto(entry, files, urls);
    }

    private static CalendarRecordDto ToDto(CalendarRecord entry, IReadOnlyDictionary<Guid, StoredFile> files, FileUrlBuilder urls)
    {
        // Правило по умолчанию: запись показывается в поясе, сохранённом для неё.
        var zone = CalendarTime.TryResolveZone(entry.TimeZoneId, out var resolved) ? resolved : TimeZoneInfo.Utc;
        var local = CalendarTime.ToLocal(entry.DateTimeUtc, zone);
        return new CalendarRecordDto(
            entry.Id,
            entry.DateTimeUtc,
            zone.Id,
            local,
            (int)zone.GetUtcOffset(entry.DateTimeUtc).TotalMinutes,
            DateOnly.FromDateTime(local),
            entry.Title,
            entry.Text,
            entry.CreatedAt,
            entry.UpdatedAt,
            ImageMappings.ToDtoList(entry.Images, image => image.FileId, image => image.SortOrder, files, urls));
    }
}
