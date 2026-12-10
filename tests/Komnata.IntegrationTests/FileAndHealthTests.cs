using System.Text;
using System.Text.Json;
using Komnata.Domain;
using Komnata.Domain.Entities;
using Komnata.Infrastructure.Persistence;
using Komnata.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Komnata.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class FileTests(KomnataApiFactory factory)
{
    private const string Gigabyte = " ГБ";

    // Прозрачный GIF 1×1: SkiaSharp не умеет кодировать GIF, поэтому байты взяты готовыми.
    private const string TinyGifBase64 = "R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7";

    [Fact]
    public async Task Upload_Png_ReturnsMetadata_OriginalAndThumbnail()
    {
        var (alice, _) = await factory.CreateRoomAsync();
        var png = KomnataApiFactory.MakeImage(SKEncodedImageFormat.Png, 300, 200);

        var file = await alice.SuccessAsync<FileDto>(await alice.UploadAsync("/api/files", png, "плед.png", "image/png"), StatusCodes.Status201Created);

        Assert.Equal("image/png", file.ContentType);
        Assert.Equal(png.Length, file.Size);
        Assert.Equal(300, file.Width);
        Assert.Equal(200, file.Height);
        Assert.Equal("плед.png", file.OriginalName);
        Assert.NotNull(file.ThumbnailUrl);

        using var original = await alice.GetAsync(file.Url);
        Assert.Equal(StatusCodes.Status200OK, (int)original.StatusCode);
        Assert.Equal("image/png", original.Content.Headers.ContentType?.MediaType);
        Assert.Equal(png, await original.Content.ReadAsByteArrayAsync());
        Assert.Equal("inline", original.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("плед.png", original.Content.Headers.ContentDisposition?.FileNameStar);

        using var thumbnail = await alice.GetAsync(file.ThumbnailUrl!);
        Assert.Equal(StatusCodes.Status200OK, (int)thumbnail.StatusCode);
        Assert.Equal("image/webp", thumbnail.Content.Headers.ContentType?.MediaType);
        Assert.True((await thumbnail.Content.ReadAsByteArrayAsync()).Length > 0);

        // Кэширование по ETag: повторный запрос с тем же ETag даёт 304 без тела.
        var etag = original.Headers.ETag?.Tag;
        Assert.False(string.IsNullOrEmpty(etag));
        using var conditional = new HttpRequestMessage(HttpMethod.Get, file.Url);
        conditional.Headers.TryAddWithoutValidation("If-None-Match", etag);
        using var notModified = await alice.Http.SendAsync(conditional);
        Assert.Equal(StatusCodes.Status304NotModified, (int)notModified.StatusCode);
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Jpeg, "image/jpeg", "photo.jpg")]
    [InlineData(SKEncodedImageFormat.Webp, "image/webp", "photo.webp")]
    public async Task Upload_AcceptsJpegAndWebp(SKEncodedImageFormat format, string contentType, string fileName)
    {
        var (alice, _) = await factory.CreateRoomAsync();

        var file = await alice.SuccessAsync<FileDto>(
            await alice.UploadAsync("/api/files", KomnataApiFactory.MakeImage(format), fileName, contentType),
            StatusCodes.Status201Created);

        Assert.Equal(contentType, file.ContentType);
    }

    [Fact]
    public async Task Upload_RejectsGif_AlthoughItIsAnImage()
    {
        var (alice, _) = await factory.CreateRoomAsync();

        var problem = await alice.ProblemAsync(
            await alice.UploadAsync("/api/files", Convert.FromBase64String(TinyGifBase64), "anim.gif", "image/gif"),
            StatusCodes.Status400BadRequest);

        Assert.Equal("invalid_image", problem.Code);
    }

    [Fact]
    public async Task Upload_RejectsTextDisguisedAsPng()
    {
        var (alice, _) = await factory.CreateRoomAsync();
        var text = Encoding.UTF8.GetBytes("это текст, а не изображение");

        var problem = await alice.ProblemAsync(
            await alice.UploadAsync("/api/files", text, "fake.png", "image/png"),
            StatusCodes.Status400BadRequest);

        Assert.Equal("invalid_image", problem.Code);
    }

    [Fact]
    public async Task Upload_RejectsTruncatedImage()
    {
        var (alice, _) = await factory.CreateRoomAsync();
        var png = KomnataApiFactory.MakeImage(SKEncodedImageFormat.Png, 400, 300);

        var problem = await alice.ProblemAsync(
            await alice.UploadAsync("/api/files", png[..^60], "broken.png", "image/png"),
            StatusCodes.Status400BadRequest);

        Assert.Equal("invalid_image", problem.Code);
    }

    [Fact]
    public async Task Upload_RejectsOversizedFile()
    {
        var (alice, _) = await factory.CreateRoomAsync();

        var problem = await alice.ProblemAsync(
            await alice.UploadAsync("/api/files", new byte[Limits.MaxFileSizeBytes + 1], "big.png", "image/png"),
            StatusCodes.Status413PayloadTooLarge);

        Assert.Equal("file_too_large", problem.Code);
    }

    [Fact]
    public async Task Upload_WithoutFile_IsRejected()
    {
        var (alice, _) = await factory.CreateRoomAsync();

        // Запрос без multipart отклоняется самой платформой до обработчика — пустым ответом 400.
        using var response = await alice.SendAsync(HttpMethod.Post, "/api/files");
        Assert.Equal(StatusCodes.Status400BadRequest, (int)response.StatusCode);
    }

    [Fact]
    public async Task Upload_WhenUserQuotaExceeded_IsRejectedWithClearMessage()
    {
        var (alice, _) = await factory.CreateRoomAsync();
        var seededSize = Limits.MaxUserStorageBytes - 100;
        using (var scope = factory.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Files.Add(new StoredFile
            {
                Id = Guid.CreateVersion7(),
                OwnerUserId = alice.UserId,
                StorageKey = $"users/{alice.UserId:N}/seed/original.png",
                OriginalName = "seed.png",
                ContentType = "image/png",
                Size = seededSize,
                Width = 1,
                Height = 1,
                Status = StoredFileStatus.Attached,
                CreatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var me = await alice.GetMeAsync();
        Assert.Equal(seededSize, me.StorageUsedBytes);
        Assert.Equal(Limits.MaxUserStorageBytes, me.StorageLimitBytes);

        var problem = await alice.ProblemAsync(
            await alice.UploadAsync("/api/files", KomnataApiFactory.MakeImage(SKEncodedImageFormat.Png), "photo.png", "image/png"),
            StatusCodes.Status413PayloadTooLarge);

        Assert.Equal("storage_quota_exceeded", problem.Code);
        Assert.Contains(Gigabyte, problem.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StickerImages_AreAttachedInOrder_CanBeReorderedAndRemoved_ObjectsAreDeleted()
    {
        var (alice, _) = await factory.CreateRoomAsync();
        var first = await alice.UploadPngAsync();
        var second = await alice.UploadPngAsync();
        var third = await alice.UploadPngAsync();
        var keys = await factory.StorageKeysAsync(first.Id, second.Id, third.Id);

        var sticker = await alice.CreateStickerAsync(imageFileIds: new[] { first.Id, second.Id });
        Assert.Equal(new[] { first.Id, second.Id }, sticker.Images.Select(image => image.FileId).ToArray());
        Assert.Equal(new[] { 0, 1 }, sticker.Images.Select(image => image.SortOrder).ToArray());

        // Новый порядок: third, first. Второй файл удалён.
        var updated = await alice.SuccessAsync<BoardRecordDto>(await alice.PutAsync(
            $"/api/boards/me/records/{sticker.Id}",
            new { type = "Tactility", title = "Мягкий плед", text = "Тактильная игрушка", imageFileIds = new[] { third.Id, first.Id } }));
        Assert.Equal(new[] { third.Id, first.Id }, updated.Images.Select(image => image.FileId).ToArray());

        await AssertObjectDeletedAsync(keys[second.Id]);
        await AssertObjectDeletedAsync(keys[second.Id].Replace("original.png", "thumbnail.webp"));
        await alice.ProblemAsync(await alice.GetAsync(second.Url), StatusCodes.Status404NotFound);

        // Удаление стикера удаляет оставшиеся изображения.
        await alice.AssertNoContentAsync(await alice.DeleteAsync($"/api/boards/me/records/{sticker.Id}"));
        await AssertObjectDeletedAsync(keys[first.Id]);
        await AssertObjectDeletedAsync(keys[third.Id].Replace("original.png", "thumbnail.webp"));

        // Квота освобождена.
        Assert.Equal(0, (await alice.GetMeAsync()).StorageUsedBytes);
    }

    [Fact]
    public async Task Record_RejectsMoreThanTenImages()
    {
        var (alice, _) = await factory.CreateRoomAsync();
        var fileIds = new List<Guid>();
        for (var index = 0; index < Limits.MaxImagesPerRecord + 1; index++)
        {
            fileIds.Add((await alice.UploadPngAsync()).Id);
        }

        var problem = await alice.ProblemAsync(await alice.PostAsync("/api/boards/me/records", StickerBody(fileIds.ToArray())), StatusCodes.Status400BadRequest);

        Assert.Contains("imageFileIds", problem.Errors.Keys);

        // Десять изображений — норма.
        var sticker = await alice.CreateStickerAsync(imageFileIds: fileIds.Take(Limits.MaxImagesPerRecord).ToArray());
        Assert.Equal(Limits.MaxImagesPerRecord, sticker.Images.Count);
    }

    [Fact]
    public async Task File_CannotBeAttachedToTwoRecords()
    {
        var (alice, _) = await factory.CreateRoomAsync();
        var file = await alice.UploadPngAsync();
        await alice.CreateStickerAsync(imageFileIds: new[] { file.Id });

        var problem = await alice.ProblemAsync(await alice.PostAsync("/api/boards/me/records", StickerBody([file.Id])), StatusCodes.Status400BadRequest);
        Assert.Contains("imageFileIds", problem.Errors.Keys);

        // Чужой файл прикрепить нельзя.
        var (other, _) = await factory.CreateRoomAsync();
        var foreignFile = await other.UploadPngAsync();
        var foreign = await alice.ProblemAsync(await alice.PostAsync("/api/boards/me/records", StickerBody([foreignFile.Id])), StatusCodes.Status400BadRequest);
        Assert.Contains("imageFileIds", foreign.Errors.Keys);
    }

    [Fact]
    public async Task PendingUpload_CanBeDeletedByOwner_ButAttachedCannot()
    {
        var (alice, _) = await factory.CreateRoomAsync();
        var pending = await alice.UploadPngAsync();
        var keys = await factory.StorageKeysAsync(pending.Id);

        await alice.AssertNoContentAsync(await alice.DeleteAsync($"/api/files/{pending.Id}"));
        await AssertObjectDeletedAsync(keys[pending.Id]);
        await alice.ProblemAsync(await alice.GetAsync(pending.Url), StatusCodes.Status404NotFound);

        var attached = await alice.UploadPngAsync();
        await alice.CreateStickerAsync(imageFileIds: new[] { attached.Id });
        var conflict = await alice.ProblemAsync(await alice.DeleteAsync($"/api/files/{attached.Id}"), StatusCodes.Status409Conflict);
        Assert.Equal("file_attached", conflict.Code);
    }

    [Fact]
    public async Task StalePendingUpload_IsRemovedByCleanup()
    {
        var (alice, _) = await factory.CreateRoomAsync();
        var key = $"users/{alice.UserId:N}/{Guid.NewGuid():N}/original.png";
        using (var content = new MemoryStream(KomnataApiFactory.MakeImage(SKEncodedImageFormat.Png, 20, 20)))
        {
            await factory.Storage.PutAsync(key, content, "image/png", CancellationToken.None);
        }

        var fileId = Guid.CreateVersion7();
        using (var scope = factory.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Files.Add(new StoredFile
            {
                Id = fileId,
                OwnerUserId = alice.UserId,
                StorageKey = key,
                OriginalName = "old.png",
                ContentType = "image/png",
                Size = 100,
                Width = 20,
                Height = 20,
                Status = StoredFileStatus.Pending,
                CreatedAt = DateTime.UtcNow.AddDays(-3),
            });
            await db.SaveChangesAsync();
        }

        // Служебный эндпоинт доступен только с секретом.
        using (var wrongKey = await factory.CreateRawClient().PostAsync("/api/internal/cleanup", new StringContent(string.Empty)))
        {
            Assert.Equal(StatusCodes.Status404NotFound, (int)wrongKey.StatusCode);
        }

        using (var client = factory.CreateRawClient())
        using (var request = new HttpRequestMessage(HttpMethod.Post, "/api/internal/cleanup"))
        {
            request.Headers.Add("X-Internal-Key", "test-internal-key");
            using var response = await client.SendAsync(request);
            Assert.Equal(StatusCodes.Status204NoContent, (int)response.StatusCode);
        }

        await AssertObjectDeletedAsync(key);
        using (var scope = factory.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await db.Files.AnyAsync(file => file.Id == fileId));
        }
    }

    private static object StickerBody(Guid[] imageFileIds) => new
    {
        type = "Other",
        title = "С изображениями",
        text = "",
        positionX = 0,
        positionY = 0,
        width = 300,
        height = 200,
        imageFileIds,
    };

    private async Task AssertObjectDeletedAsync(string key)
    {
        await Assert.ThrowsAsync<NotFoundException>(() => factory.Storage.OpenReadAsync(key, CancellationToken.None));
    }
}

[Collection(ApiCollection.Name)]
public sealed class HealthAndDocumentationTests(KomnataApiFactory factory)
{
    [Fact]
    public async Task HealthEndpoints_ReportLivenessAndReadiness()
    {
        using var client = factory.CreateRawClient();

        using var live = await client.GetAsync("/health/live");
        Assert.Equal(StatusCodes.Status200OK, (int)live.StatusCode);

        using var ready = await client.GetAsync("/health/ready");
        Assert.Equal(StatusCodes.Status200OK, (int)ready.StatusCode);
        using var document = JsonDocument.Parse(await ready.Content.ReadAsStringAsync());
        var entries = document.RootElement.GetProperty("entries");
        Assert.Equal("Healthy", document.RootElement.GetProperty("status").GetString());
        Assert.Equal("Healthy", entries.GetProperty("postgres").GetProperty("status").GetString());
        Assert.Equal("Healthy", entries.GetProperty("object-storage").GetProperty("status").GetString());
    }

    [Fact]
    public async Task OpenApiDocument_DescribesEndpointsAuthAndCsrf()
    {
        using var client = factory.CreateRawClient();

        using var openApi = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(StatusCodes.Status200OK, (int)openApi.StatusCode);
        var json = await openApi.Content.ReadAsStringAsync();
        foreach (var path in new[]
                 {
                     "/api/auth/register", "/api/auth/login", "/api/me", "/api/rooms/current/leave",
                     "/api/rooms/current/regenerate-key", "/api/rooms/current/transfer-owner", "/api/boards/{userId}",
                     "/api/boards/me/records/{recordId}/position", "/api/calendar/users/{userId}/records", "/api/files/{fileId}",
                 })
        {
            Assert.Contains(path, json, StringComparison.Ordinal);
        }

        Assert.Contains("X-CSRF-Token", json, StringComparison.Ordinal);
        Assert.Contains("cookieAuth", json, StringComparison.Ordinal);

        using var swagger = await client.GetAsync("/swagger/index.html");
        Assert.Equal(StatusCodes.Status200OK, (int)swagger.StatusCode);
    }

    [Fact]
    public async Task ApiResponses_AreNotCacheable_AndCarrySecurityHeaders()
    {
        var (alice, _) = await factory.CreateRoomAsync();

        using var response = await alice.GetAsync("/api/me");

        // Antiforgery при выдаче токена добавляет «no-cache»; главное — кэширование запрещено хранилищем.
        Assert.Contains("no-store", string.Join(string.Empty, response.Headers.GetValues("Cache-Control")), StringComparison.Ordinal);
        Assert.Equal("DENY", string.Join(string.Empty, response.Headers.GetValues("X-Frame-Options")));
        Assert.Equal("nosniff", string.Join(string.Empty, response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("no-referrer", string.Join(string.Empty, response.Headers.GetValues("Referrer-Policy")));
    }
}
