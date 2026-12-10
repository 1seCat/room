using FluentValidation;
using Komnata.Api.Auth;
using Komnata.Api.Common;
using Komnata.Api.Features.Auth;
using Komnata.Api.Jobs;
using Komnata.Api.Services;
using Komnata.Domain;
using Komnata.Domain.Entities;
using Komnata.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komnata.Api.Features.Boards;

public sealed record ImageDto(Guid FileId, int SortOrder, string Url, string? ThumbnailUrl, string OriginalName, int Width, int Height);

/// <summary>Общий для доски и календаря маппинг прикреплённых изображений.</summary>
internal static class ImageMappings
{
    public static async Task<IReadOnlyDictionary<Guid, StoredFile>> LoadFilesAsync(
        AppDbContext db,
        IEnumerable<Guid> fileIds,
        CancellationToken cancellationToken)
    {
        var ids = fileIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, StoredFile>();
        }

        return await db.Files
            .AsNoTracking()
            .Where(file => ids.Contains(file.Id))
            .ToDictionaryAsync(file => file.Id, cancellationToken);
    }

    public static List<ImageDto> ToDtoList<TImage>(
        IEnumerable<TImage> images,
        Func<TImage, Guid> fileIdSelector,
        Func<TImage, int> sortOrderSelector,
        IReadOnlyDictionary<Guid, StoredFile> files,
        FileUrlBuilder urls)
    {
        return images
            .OrderBy(sortOrderSelector)
            .Where(image => files.ContainsKey(fileIdSelector(image)))
            .Select(image => ToDto(files[fileIdSelector(image)], sortOrderSelector(image), urls))
            .ToList();
    }

    private static ImageDto ToDto(StoredFile file, int sortOrder, FileUrlBuilder urls)
    {
        var addresses = urls.Build(file);
        return new ImageDto(file.Id, sortOrder, addresses.Url, addresses.ThumbnailUrl, file.OriginalName, file.Width, file.Height);
    }

    /// <summary>Экранирует символы LIKE, чтобы «%» и «_» в поисковом запросе воспринимались буквально.</summary>
    public static string ToLikePattern(string search)
    {
        var escaped = search.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
        return $"%{escaped}%";
    }
}

public sealed record BoardRecordDto(
    Guid Id,
    BoardRecordType Type,
    string Title,
    string Text,
    double PositionX,
    double PositionY,
    double Width,
    double Height,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    bool IsFavorite,
    IReadOnlyList<ImageDto> Images);

public sealed record BoardResponse(Guid UserId, string DisplayName, IReadOnlyList<BoardRecordDto> Records);

public sealed record CreateBoardRecordRequest(
    BoardRecordType Type,
    string Title,
    string Text,
    double PositionX,
    double PositionY,
    double Width,
    double Height,
    IReadOnlyList<Guid>? ImageFileIds = null);

/// <summary>Полная замена содержимого стикера и списка изображений (в заданном порядке). Положение и размер не меняются.</summary>
public sealed record UpdateBoardRecordRequest(BoardRecordType Type, string Title, string Text, IReadOnlyList<Guid>? ImageFileIds = null);

/// <summary>Изменение положения и (или) размеров. Поля, равные null, не меняются.</summary>
public sealed record UpdateBoardRecordPositionRequest(double? PositionX, double? PositionY, double? Width, double? Height);

internal static class BoardValidation
{
    public const string UnknownType = "Неизвестный тип стикера. Допустимы: Tactility, Activity, Product, Other.";

    public static readonly string InvalidCoordinates =
        $"Координаты стикера должны быть конечными числами от {BoardGeometry.MinCoordinate} до {BoardGeometry.MaxCoordinate}.";

    public static readonly string InvalidSize =
        $"Недопустимый размер стикера: ширина от {BoardGeometry.MinWidth} до {BoardGeometry.MaxWidth}, "
        + $"высота от {BoardGeometry.MinHeight} до {BoardGeometry.MaxHeight}.";
}

internal sealed class CreateBoardRecordRequestValidator : AbstractValidator<CreateBoardRecordRequest>
{
    public CreateBoardRecordRequestValidator()
    {
        RuleFor(request => request.Type).IsInEnum().WithMessage(BoardValidation.UnknownType);
        RuleFor(request => request.Title).TitleRules();
        RuleFor(request => request.Text).TextRules();
        RuleFor(request => request.ImageFileIds).ImageListRules();
        RuleFor(request => request.PositionX).Must(BoardGeometry.IsValidCoordinate).WithMessage(BoardValidation.InvalidCoordinates);
        RuleFor(request => request.PositionY).Must(BoardGeometry.IsValidCoordinate).WithMessage(BoardValidation.InvalidCoordinates);
        RuleFor(request => request.Width).Must(BoardGeometry.IsValidWidth).WithMessage(BoardValidation.InvalidSize);
        RuleFor(request => request.Height).Must(BoardGeometry.IsValidHeight).WithMessage(BoardValidation.InvalidSize);
    }
}

internal sealed class UpdateBoardRecordRequestValidator : AbstractValidator<UpdateBoardRecordRequest>
{
    public UpdateBoardRecordRequestValidator()
    {
        RuleFor(request => request.Type).IsInEnum().WithMessage(BoardValidation.UnknownType);
        RuleFor(request => request.Title).TitleRules();
        RuleFor(request => request.Text).TextRules();
        RuleFor(request => request.ImageFileIds).ImageListRules();
    }
}

internal sealed class UpdateBoardRecordPositionRequestValidator : AbstractValidator<UpdateBoardRecordPositionRequest>
{
    public UpdateBoardRecordPositionRequestValidator()
    {
        RuleFor(request => request.PositionX)
            .Must(value => value is null || BoardGeometry.IsValidCoordinate(value.Value)).WithMessage(BoardValidation.InvalidCoordinates);
        RuleFor(request => request.PositionY)
            .Must(value => value is null || BoardGeometry.IsValidCoordinate(value.Value)).WithMessage(BoardValidation.InvalidCoordinates);
        RuleFor(request => request.Width)
            .Must(value => value is null || BoardGeometry.IsValidWidth(value.Value)).WithMessage(BoardValidation.InvalidSize);
        RuleFor(request => request.Height)
            .Must(value => value is null || BoardGeometry.IsValidHeight(value.Value)).WithMessage(BoardValidation.InvalidSize);
    }
}

/// <summary>
/// Визуальная доска. Доска принадлежит пользователю: перемещать, менять размер, редактировать и удалять
/// стикеры может только он, остальные участники комнаты видят доску в режиме просмотра.
/// </summary>
internal static class BoardEndpoints
{
    private const string StickerNotFound = "Стикер не найден.";

    public static IEndpointRouteBuilder MapBoardEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/boards").WithTags("Доска");

        group.MapGet("/{userId:guid}", GetBoard)
            .WithSummary("Доска пользователя: своя или участника своей комнаты. Поиск по заголовку и тексту, фильтр по типу, «только избранное»")
            .Produces<BoardResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/me/records", CreateRecord)
            .AddEndpointFilter<ValidationFilter<CreateBoardRecordRequest>>()
            .WithSummary("Создать стикер с положением, размером и изображениями")
            .Produces<BoardRecordDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem();

        group.MapPut("/me/records/{recordId:guid}", UpdateRecord)
            .AddEndpointFilter<ValidationFilter<UpdateBoardRecordRequest>>()
            .WithSummary("Изменить содержимое стикера и список изображений (порядок сохраняется)")
            .Produces<BoardRecordDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPatch("/me/records/{recordId:guid}/position", UpdatePosition)
            .AddEndpointFilter<ValidationFilter<UpdateBoardRecordPositionRequest>>()
            .WithSummary("Изменить положение и (или) размер стикера; сохраняется после перезагрузки страницы")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/me/records/{recordId:guid}", DeleteRecord)
            .WithSummary("Удалить стикер вместе с изображениями")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/records/{recordId:guid}/favorite", AddFavorite)
            .WithSummary("Добавить стикер в личное избранное")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/records/{recordId:guid}/favorite", RemoveFavorite)
            .WithSummary("Убрать стикер из личного избранного")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> GetBoard(
        Guid userId,
        CurrentUser user,
        AppDbContext db,
        FileUrlBuilder urls,
        string? type = null,
        bool favoritesOnly = false,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        await SharedAccess.RequireCanViewAsync(db, user, userId, cancellationToken);

        BoardRecordType? typeFilter = null;
        if (!string.IsNullOrWhiteSpace(type))
        {
            // Тип разбираем сами: так сообщение об ошибке понятно клиенту и не зависит от способа привязки перечислений.
            if (!Enum.TryParse<BoardRecordType>(type, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
            {
                throw new InvalidInputException("type", $"Неизвестный тип стикера: «{type}».");
            }

            typeFilter = parsed;
        }
        var owner = await db.Users
            .AsNoTracking()
            .Where(candidate => candidate.Id == userId)
            .Select(candidate => new { candidate.Login, candidate.DisplayName })
            .SingleAsync(cancellationToken);

        var query = db.BoardRecords.AsNoTracking().Where(sticker => sticker.UserId == userId);
        if (typeFilter is { } filter)
        {
            query = query.Where(sticker => sticker.Type == filter);
        }

        // Избранное персонально: фильтр и отметка относятся только к текущему пользователю.
        if (favoritesOnly)
        {
            query = query.Where(sticker => db.BoardFavorites
                .Any(favorite => favorite.BoardRecordId == sticker.Id && favorite.UserId == user.Id));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = ImageMappings.ToLikePattern(search);
            query = query.Where(sticker => EF.Functions.ILike(sticker.Title, pattern) || EF.Functions.ILike(sticker.Text, pattern));
        }

        var stickers = await query
            .OrderBy(sticker => sticker.CreatedAt)
            .ThenBy(sticker => sticker.Id)
            .Include(sticker => sticker.Images)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        var recordIds = stickers.Select(sticker => sticker.Id).ToList();
        HashSet<Guid> favoriteIds = recordIds.Count == 0
            ? []
            : (await db.BoardFavorites
                .Where(favorite => favorite.UserId == user.Id && recordIds.Contains(favorite.BoardRecordId))
                .Select(favorite => favorite.BoardRecordId)
                .ToListAsync(cancellationToken)).ToHashSet();

        var files = await ImageMappings.LoadFilesAsync(db, stickers.SelectMany(sticker => sticker.Images).Select(image => image.FileId), cancellationToken);
        var records = stickers
            .Select(sticker => ToDto(sticker, favoriteIds.Contains(sticker.Id), files, urls))
            .ToList();
        return TypedResults.Ok(new BoardResponse(userId, owner.DisplayName ?? owner.Login, records));
    }

    private static async Task<IResult> CreateRecord(
        CreateBoardRecordRequest request,
        CurrentUser user,
        AppDbContext db,
        IAuditLog audit,
        FileUrlBuilder urls,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        RecordFiles.EnsureNoDuplicates(request.ImageFileIds);
        IReadOnlyList<Guid> fileIds = request.ImageFileIds ?? [];

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var files = await RecordFiles.LockAttachableFilesAsync(db, user.Id, fileIds, cancellationToken);

        var now = clock.GetUtcNow().UtcDateTime;
        var sticker = new BoardRecord
        {
            Id = Guid.CreateVersion7(),
            UserId = user.Id,
            Type = request.Type,
            Title = request.Title.Trim(),
            Text = request.Text ?? string.Empty,
            PositionX = BoardGeometry.Round(request.PositionX),
            PositionY = BoardGeometry.Round(request.PositionY),
            Width = BoardGeometry.Round(request.Width),
            Height = BoardGeometry.Round(request.Height),
            CreatedAt = now,
            UpdatedAt = now,
        };
        ApplyDesiredImages(db, sticker, fileIds, files);
        db.BoardRecords.Add(sticker);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        audit.Write("board_record.created", user.Id, sticker.Id, new { type = sticker.Type.ToString() });
        return TypedResults.Created($"/api/boards/me/records/{sticker.Id:D}", await ToDtoAsync(sticker, user, db, urls, cancellationToken));
    }

    private static async Task<IResult> UpdateRecord(
        Guid recordId,
        UpdateBoardRecordRequest request,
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
        IReadOnlyList<Guid> desiredFileIds = request.ImageFileIds ?? [];

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var sticker = await LockOwnStickerAsync(db, user.Id, recordId, cancellationToken);

        // Убранные из списка изображения удаляются вместе с файлами.
        var removed = sticker.Images.Where(image => !desiredFileIds.Contains(image.FileId)).ToList();
        var removedFileIds = removed.Select(image => image.FileId).ToList();
        await DetachImagesAsync(db.BoardRecordImages, removed, cancellationToken);
        List<StoredFile> removedFiles = removedFileIds.Count == 0
            ? []
            : await db.Files.Where(file => removedFileIds.Contains(file.Id)).ToListAsync(cancellationToken);
        RecordFiles.DeleteWithContent(db, deletionQueue, removedFiles);
        sticker.Images.RemoveAll(removed.Contains);

        // Новые — проверяются и блокируются до конца транзакции.
        var keptFileIds = sticker.Images.Select(image => image.FileId).ToHashSet();
        var newFileIds = desiredFileIds.Distinct().Where(fileId => !keptFileIds.Contains(fileId)).ToList();
        var newFiles = await RecordFiles.LockAttachableFilesAsync(db, user.Id, newFileIds, cancellationToken);
        ApplyDesiredImages(db, sticker, desiredFileIds, newFiles);

        sticker.Type = request.Type;
        sticker.Title = request.Title.Trim();
        sticker.Text = request.Text ?? string.Empty;
        sticker.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        audit.Write("board_record.updated", user.Id, sticker.Id, new { images = sticker.Images.Count });
        await deletionProcessor.TryProcessAsync(cancellationToken);
        return TypedResults.Ok(await ToDtoAsync(sticker, user, db, urls, cancellationToken));
    }

    private static async Task<IResult> UpdatePosition(
        Guid recordId,
        UpdateBoardRecordPositionRequest request,
        CurrentUser user,
        AppDbContext db,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        // Фильтр по владельцу: чужой стикер неотличим от несуществующего.
        var ownQuery = db.BoardRecords.Where(sticker => sticker.Id == recordId && sticker.UserId == user.Id);
        var current = await ownQuery
            .AsNoTracking()
            .Select(sticker => new { sticker.PositionX, sticker.PositionY, sticker.Width, sticker.Height })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException(StickerNotFound);

        var width = request.Width ?? current.Width;
        var height = request.Height ?? current.Height;
        if (!BoardGeometry.IsValidSize(width, height))
        {
            throw new InvalidInputException("width", BoardValidation.InvalidSize);
        }

        await ownQuery.ExecuteUpdateAsync(setters => setters
            .SetProperty(sticker => sticker.PositionX, BoardGeometry.Round(request.PositionX ?? current.PositionX))
            .SetProperty(sticker => sticker.PositionY, BoardGeometry.Round(request.PositionY ?? current.PositionY))
            .SetProperty(sticker => sticker.Width, BoardGeometry.Round(width))
            .SetProperty(sticker => sticker.Height, BoardGeometry.Round(height))
            .SetProperty(sticker => sticker.UpdatedAt, clock.GetUtcNow().UtcDateTime), cancellationToken);
        return TypedResults.NoContent();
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
        var sticker = await LockOwnStickerAsync(db, user.Id, recordId, cancellationToken);

        var fileIds = sticker.Images.Select(image => image.FileId).ToList();
        List<StoredFile> files = fileIds.Count == 0
            ? []
            : await db.Files.Where(file => fileIds.Contains(file.Id)).ToListAsync(cancellationToken);
        RecordFiles.DeleteWithContent(db, deletionQueue, files);

        // Изображения и чужое избранное удаляются каскадом базы данных вместе со стикером.
        // Отслеживаемые строки изображений убираем из трекера: иначе EF попытается удалить их повторно.
        // Перебираем копию: отсоединение убирает элемент из навигационной коллекции.
        foreach (var image in sticker.Images.ToList())
        {
            db.Entry(image).State = EntityState.Detached;
        }

        sticker.Images.Clear();
        await db.BoardRecords.Where(candidate => candidate.Id == sticker.Id).ExecuteDeleteAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        audit.Write("board_record.deleted", user.Id, sticker.Id, new { images = fileIds.Count });
        await deletionProcessor.TryProcessAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> AddFavorite(
        Guid recordId,
        CurrentUser user,
        AppDbContext db,
        IAuditLog audit,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var ownerId = await RequireVisibleStickerAsync(db, user, recordId, cancellationToken);
        if (!await db.BoardFavorites.AnyAsync(
                favorite => favorite.UserId == user.Id && favorite.BoardRecordId == recordId, cancellationToken))
        {
            db.BoardFavorites.Add(new BoardFavorite
            {
                UserId = user.Id,
                BoardRecordId = recordId,
                CreatedAt = clock.GetUtcNow().UtcDateTime,
            });
            await db.SaveChangesAsync(cancellationToken);
            audit.Write("board_record.favorited", user.Id, recordId, new { ownerId });
        }

        return TypedResults.NoContent();
    }

    private static async Task<IResult> RemoveFavorite(
        Guid recordId,
        CurrentUser user,
        AppDbContext db,
        IAuditLog audit,
        CancellationToken cancellationToken)
    {
        var ownerId = await RequireVisibleStickerAsync(db, user, recordId, cancellationToken);
        var removed = await db.BoardFavorites
            .Where(favorite => favorite.UserId == user.Id && favorite.BoardRecordId == recordId)
            .ExecuteDeleteAsync(cancellationToken);
        if (removed > 0)
        {
            audit.Write("board_record.unfavorited", user.Id, recordId, new { ownerId });
        }

        return TypedResults.NoContent();
    }

    /// <summary>Блокирует стикер владельца до конца транзакции; чужой и отсутствующий стикер одинаково дают 404.</summary>
    private static async Task<BoardRecord> LockOwnStickerAsync(AppDbContext db, Guid ownerId, Guid stickerId, CancellationToken cancellationToken)
    {
        return await db.BoardRecords
                   .FromSqlInterpolated($"SELECT * FROM board_records WHERE id = {stickerId} AND user_id = {ownerId} FOR UPDATE")
                   .Include(sticker => sticker.Images)
                   .SingleOrDefaultAsync(cancellationToken)
               ?? throw new NotFoundException(StickerNotFound);
    }

    private static async Task<Guid> RequireVisibleStickerAsync(AppDbContext db, CurrentUser user, Guid stickerId, CancellationToken cancellationToken)
    {
        var ownerId = await db.BoardRecords
            .Where(sticker => sticker.Id == stickerId)
            .Select(sticker => (Guid?)sticker.UserId)
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException(StickerNotFound);
        await SharedAccess.RequireCanViewAsync(db, user, ownerId, cancellationToken);
        return ownerId;
    }

    /// <summary>
    /// Удаляет строки изображений напрямую и убирает их из трекера. При удалении через трекер вместе с файлами
    /// каскад базы данных удаляет строку раньше команды EF, и EF сообщает об ошибке конкурентности.
    /// </summary>
    private static async Task DetachImagesAsync(
        Microsoft.EntityFrameworkCore.DbSet<BoardRecordImage> set,
        List<BoardRecordImage> removed,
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

    private static void ApplyDesiredImages(AppDbContext db, BoardRecord sticker, IReadOnlyList<Guid> desiredFileIds, IReadOnlyList<StoredFile> newFiles)
    {
        foreach (var file in newFiles)
        {
            file.Status = StoredFileStatus.Attached;
        }

        var imagesByFileId = sticker.Images.ToDictionary(image => image.FileId);
        foreach (var fileId in desiredFileIds)
        {
            if (!imagesByFileId.TryGetValue(fileId, out var image))
            {
                image = new BoardRecordImage { Id = Guid.CreateVersion7(), BoardRecordId = sticker.Id, FileId = fileId };
                // Ключ задан заранее, поэтому помечаем запись как новую: иначе EF считает её уже существующей
                // и при сохранении делает UPDATE вместо INSERT.
                sticker.Images.Add(image);
                db.Entry(image).State = EntityState.Added;
                imagesByFileId[fileId] = image;
            }
        }

        for (var index = 0; index < desiredFileIds.Count; index++)
        {
            imagesByFileId[desiredFileIds[index]].SortOrder = index;
        }
    }

    private static async Task<BoardRecordDto> ToDtoAsync(
        BoardRecord sticker,
        CurrentUser user,
        AppDbContext db,
        FileUrlBuilder urls,
        CancellationToken cancellationToken)
    {
        var isFavorite = await db.BoardFavorites
            .AnyAsync(favorite => favorite.UserId == user.Id && favorite.BoardRecordId == sticker.Id, cancellationToken);
        var files = await ImageMappings.LoadFilesAsync(db, sticker.Images.Select(image => image.FileId), cancellationToken);
        return ToDto(sticker, isFavorite, files, urls);
    }

    private static BoardRecordDto ToDto(BoardRecord sticker, bool isFavorite, IReadOnlyDictionary<Guid, StoredFile> files, FileUrlBuilder urls)
    {
        return new BoardRecordDto(
            sticker.Id,
            sticker.Type,
            sticker.Title,
            sticker.Text,
            sticker.PositionX,
            sticker.PositionY,
            sticker.Width,
            sticker.Height,
            sticker.CreatedAt,
            sticker.UpdatedAt,
            isFavorite,
            ImageMappings.ToDtoList(sticker.Images, image => image.FileId, image => image.SortOrder, files, urls));
    }
}
