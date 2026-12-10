
namespace Komnata.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class BoardTests(KomnataApiFactory factory)
{
    [Fact]
    public async Task Sticker_CanBeMovedAndResized_AndStateSurvivesReload()
    {
        var (alice, _) = await factory.CreateRoomAsync();

        var created = await alice.CreateStickerAsync(positionX: 100, positionY: 200, width: 300, height: 200);
        Assert.Equal((100, 200, 300, 200), (created.PositionX, created.PositionY, created.Width, created.Height));

        // Перетаскивание и изменение размеров мышью.
        await alice.AssertNoContentAsync(await alice.PatchAsync(
            $"/api/boards/me/records/{created.Id}/position",
            new { positionX = 250.5, positionY = 300, width = 400, height = 250 }));

        // «Перезагрузка страницы»: доска читается заново.
        var board = await alice.SuccessAsync<BoardResponse>(await alice.GetAsync($"/api/boards/{alice.UserId}"));
        var sticker = Assert.Single(board.Records);
        Assert.Equal((250.5, 300, 400, 250), (sticker.PositionX, sticker.PositionY, sticker.Width, sticker.Height));

        // Частичное изменение: не указанные поля остаются прежними.
        await alice.AssertNoContentAsync(await alice.PatchAsync(
            $"/api/boards/me/records/{created.Id}/position", new { positionY = 310 }));
        board = await alice.SuccessAsync<BoardResponse>(await alice.GetAsync($"/api/boards/{alice.UserId}"));
        sticker = Assert.Single(board.Records);
        Assert.Equal((250.5, 310, 400, 250), (sticker.PositionX, sticker.PositionY, sticker.Width, sticker.Height));
    }

    [Fact]
    public async Task Sticker_RejectsInvalidGeometry()
    {
        var (alice, _) = await factory.CreateRoomAsync();

        var tooSmall = await alice.ProblemAsync(
            await alice.PostAsync("/api/boards/me/records", new { type = "Other", title = "Заголовок", text = "", positionX = 0, positionY = 0, width = 10, height = 200 }),
            StatusCodes.Status400BadRequest);
        Assert.Contains("width", tooSmall.Errors.Keys);

        var farAway = await alice.ProblemAsync(
            await alice.PostAsync("/api/boards/me/records", new { type = "Other", title = "Заголовок", text = "", positionX = 1e9, positionY = 0, width = 300, height = 200 }),
            StatusCodes.Status400BadRequest);
        Assert.Contains("positionX", farAway.Errors.Keys);

        var created = await alice.CreateStickerAsync();
        var resize = await alice.ProblemAsync(
            await alice.PatchAsync($"/api/boards/me/records/{created.Id}/position", new { width = -5 }),
            StatusCodes.Status400BadRequest);
        Assert.Contains("width", resize.Errors.Keys);

        var longTitle = await alice.ProblemAsync(
            await alice.PostAsync("/api/boards/me/records", new { type = "Other", title = new string('x', 201), text = "", positionX = 0, positionY = 0, width = 300, height = 200 }),
            StatusCodes.Status400BadRequest);
        Assert.Contains("title", longTitle.Errors.Keys);
    }

    [Fact]
    public async Task Sticker_Update_ReplacesContent_ButNotGeometry()
    {
        var (alice, _) = await factory.CreateRoomAsync();
        var created = await alice.CreateStickerAsync();

        var updated = await alice.SuccessAsync<BoardRecordDto>(await alice.PutAsync(
            $"/api/boards/me/records/{created.Id}",
            new { type = "Product", title = "Новый заголовок", text = "Новый текст" }));

        Assert.Equal("product", updated.Type);
        Assert.Equal("Новый заголовок", updated.Title);
        Assert.Equal("Новый текст", updated.Text);
        Assert.Equal((created.PositionX, created.PositionY, created.Width, created.Height),
            (updated.PositionX, updated.PositionY, updated.Width, updated.Height));

        await alice.AssertNoContentAsync(await alice.DeleteAsync($"/api/boards/me/records/{created.Id}"));
        Assert.Empty((await alice.SuccessAsync<BoardResponse>(await alice.GetAsync($"/api/boards/{alice.UserId}"))).Records);
    }

    [Fact]
    public async Task Board_SupportsSearchByTitleAndText_FilterByTypeAndFavoritesOnly()
    {
        var (alice, key) = await factory.CreateRoomAsync();
        var bob = await factory.JoinRoomAsync(key);
        var quilt = await alice.CreateStickerAsync("Tactility", "Мягкий плед", "уютная текстура");
        await alice.CreateStickerAsync("Activity", "Рисование", "краски и кисти");
        await alice.CreateStickerAsync("Product", "Мягкая подушка", "для сна");

        async Task<BoardResponse> BoardAsync(string query) => await alice.SuccessAsync<BoardResponse>(await alice.GetAsync($"/api/boards/{alice.UserId}{query}"));

        Assert.Equal(quilt.Id, Assert.Single((await BoardAsync($"?search={Uri.EscapeDataString("ПЛЕД")}")).Records).Id);
        Assert.Equal(2, (await BoardAsync($"?search={Uri.EscapeDataString("мягк")}")).Records.Count);
        Assert.Equal("Рисование", Assert.Single((await BoardAsync($"?search={Uri.EscapeDataString("краски")}")).Records).Title);
        Assert.Equal("Рисование", Assert.Single((await BoardAsync("?type=Activity")).Records).Title);
        Assert.Equal(quilt.Id, Assert.Single((await BoardAsync("?type=Tactility")).Records).Id);
        Assert.Empty((await BoardAsync("?favoritesOnly=true")).Records);

        // Избранное персонально: отметка видна только тому, кто её поставил.
        await bob.AssertNoContentAsync(await bob.PutAsync($"/api/boards/records/{quilt.Id}/favorite", null));
        var bobView = await bob.SuccessAsync<BoardResponse>(await bob.GetAsync($"/api/boards/{alice.UserId}"));
        Assert.True(bobView.Records.Single(record => record.Id == quilt.Id).IsFavorite);
        Assert.False(bobView.Records.Single(record => record.Title == "Рисование").IsFavorite);
        var onlyFavorites = await bob.SuccessAsync<BoardResponse>(await bob.GetAsync($"/api/boards/{alice.UserId}?favoritesOnly=true"));
        Assert.Equal(quilt.Id, Assert.Single(onlyFavorites.Records).Id);

        var aliceView = await alice.SuccessAsync<BoardResponse>(await alice.GetAsync($"/api/boards/{alice.UserId}"));
        Assert.All(aliceView.Records, record => Assert.False(record.IsFavorite));

        // Добавление в избранное не меняет сам стикер.
        var unchanged = aliceView.Records.Single(record => record.Id == quilt.Id);
        Assert.Equal((quilt.PositionX, quilt.PositionY, quilt.Width, quilt.Height, quilt.Type), (unchanged.PositionX, unchanged.PositionY, unchanged.Width, unchanged.Height, unchanged.Type));

        await bob.AssertNoContentAsync(await bob.DeleteAsync($"/api/boards/records/{quilt.Id}/favorite"));
        bobView = await bob.SuccessAsync<BoardResponse>(await bob.GetAsync($"/api/boards/{alice.UserId}"));
        Assert.False(bobView.Records.Single(record => record.Id == quilt.Id).IsFavorite);
    }
}

[Collection(ApiCollection.Name)]
public sealed class CalendarTests(KomnataApiFactory factory)
{
    private static async Task<CalendarRecordDto> CreateAsync(ApiClient client, string localDateTime, string zone, string title = "Встреча", string text = "")
    {
        return await client.SuccessAsync<CalendarRecordDto>(
            await client.PostAsync("/api/calendar/me/records", new { localDateTime, timeZoneId = zone, title, text }),
            StatusCodes.Status201Created);
    }

    private static async Task<List<CalendarRecordDto>> ListAsync(ApiClient client, Guid userId, string query = "")
    {
        return (await client.SuccessAsync<CalendarRecordsResponse>(await client.GetAsync($"/api/calendar/users/{userId}/records{query}"))).Records;
    }

    [Fact]
    public async Task Record_StoresMomentInUtc_WithIanaZone()
    {
        var (alice, _) = await factory.CreateRoomAsync();

        var created = await CreateAsync(alice, "2026-12-01T15:30:00", "Europe/Moscow", "Встреча", "обсудить плед");

        Assert.Equal(new DateTime(2026, 12, 1, 12, 30, 0, DateTimeKind.Utc), created.DateTimeUtc);
        Assert.Equal("Europe/Moscow", created.TimeZoneId);
        Assert.Equal(180, created.UtcOffsetMinutes);
        Assert.Equal(new DateTime(2026, 12, 1, 15, 30, 0), created.LocalDateTime);
        Assert.Equal(new DateOnly(2026, 12, 1), created.LocalDate);

        var record = Assert.Single(await ListAsync(alice, alice.UserId));
        Assert.Equal(created.Id, record.Id);
        Assert.Equal(created.DateTimeUtc, record.DateTimeUtc);

        // Обновление: тот же момент, другой заголовок и текст.
        var updated = await alice.SuccessAsync<CalendarRecordDto>(await alice.PutAsync(
            $"/api/calendar/me/records/{created.Id}",
            new { localDateTime = "2026-12-01T15:30:00", timeZoneId = "Europe/Moscow", title = "Встреча перенесена", text = "новый текст" }));
        Assert.Equal(created.DateTimeUtc, updated.DateTimeUtc);
        Assert.Equal("Встреча перенесена", updated.Title);

        await alice.AssertNoContentAsync(await alice.DeleteAsync($"/api/calendar/me/records/{created.Id}"));
        Assert.Empty(await ListAsync(alice, alice.UserId));
    }

    [Fact]
    public async Task Record_RejectsNonexistentLocalTime_AndResolvesAmbiguousToLaterInstant()
    {
        var (alice, _) = await factory.CreateRoomAsync();

        // В Нью-Йорке 8 марта 2026 года в 02:00 часы переводят вперёд: 02:30 не существует.
        var gap = await alice.ProblemAsync(
            await alice.PostAsync("/api/calendar/me/records", new { localDateTime = "2026-03-08T02:30:00", timeZoneId = "America/New_York", title = "Встреча", text = "" }),
            StatusCodes.Status400BadRequest);
        Assert.Contains("localDateTime", gap.Errors.Keys);

        // 1 ноября 2026 года часы переводят назад: 01:30 существует дважды, берётся поздний момент.
        var ambiguous = await CreateAsync(alice, "2026-11-01T01:30:00", "America/New_York");
        Assert.Equal(new DateTime(2026, 11, 1, 6, 30, 0, DateTimeKind.Utc), ambiguous.DateTimeUtc);
        Assert.Equal(-300, ambiguous.UtcOffsetMinutes);
        Assert.Equal(new DateOnly(2026, 11, 1), ambiguous.LocalDate);

        // Смещение в localDateTime не принимается: пояс задаётся отдельно.
        var withOffset = await alice.ProblemAsync(
            await alice.PostAsync("/api/calendar/me/records", new { localDateTime = "2026-12-01T15:30:00+03:00", timeZoneId = "Europe/Moscow", title = "Встреча", text = "" }),
            StatusCodes.Status400BadRequest);
        Assert.Contains("localDateTime", withOffset.Errors.Keys);

        var unknownZone = await alice.ProblemAsync(
            await alice.PostAsync("/api/calendar/me/records", new { localDateTime = "2026-12-01T15:30:00", timeZoneId = "Mars/Olympus", title = "Встреча", text = "" }),
            StatusCodes.Status400BadRequest);
        Assert.Contains("timeZoneId", unknownZone.Errors.Keys);
    }

    [Fact]
    public async Task SameInstant_FallsOnDifferentCalendarDaysInDifferentZones()
    {
        var (alice, _) = await factory.CreateRoomAsync();

        var moscow = await CreateAsync(alice, "2026-12-02T02:30:00", "Europe/Moscow", "Ночь в Москве");
        var utc = await CreateAsync(alice, "2026-12-01T23:30:00", "UTC", "Вечер в UTC");

        Assert.Equal(moscow.DateTimeUtc, utc.DateTimeUtc);
        Assert.Equal(new DateOnly(2026, 12, 2), moscow.LocalDate);
        Assert.Equal(new DateOnly(2026, 12, 1), utc.LocalDate);

        // Фильтр диапазона работает по моменту UTC: обе записи — один и тот же момент.
        Assert.Equal(2, (await ListAsync(alice, alice.UserId, "?fromUtc=2026-12-01T00:00:00Z&toUtc=2026-12-02T00:00:00Z")).Count);
        Assert.Empty(await ListAsync(alice, alice.UserId, "?fromUtc=2026-12-02T00:00:00Z&toUtc=2026-12-03T00:00:00Z"));
    }

    [Fact]
    public async Task Calendar_SupportsSearchByTitleAndText()
    {
        var (alice, _) = await factory.CreateRoomAsync();
        var dentist = await CreateAsync(alice, "2026-05-10T10:00:00", "Europe/Moscow", "Стоматолог", "проверить пломбу");
        await CreateAsync(alice, "2026-05-12T10:00:00", "Europe/Moscow", "Йога", "коврик");
        await CreateAsync(alice, "2026-06-01T10:00:00", "Europe/Moscow", "Отпуск", "зубная щётка в чемодан");

        Assert.Equal(dentist.Id, Assert.Single(await ListAsync(alice, alice.UserId, $"?search={Uri.EscapeDataString("стоматолог")}")).Id);
        Assert.Equal(dentist.Id, Assert.Single(await ListAsync(alice, alice.UserId, $"?search={Uri.EscapeDataString("пломб")}")).Id);
        Assert.Equal("Отпуск", Assert.Single(await ListAsync(alice, alice.UserId, $"?search={Uri.EscapeDataString("ЗУБ")}")).Title);
        Assert.Equal("Отпуск", Assert.Single(await ListAsync(alice, alice.UserId, "?fromUtc=2026-05-20T00:00:00Z")).Title);
    }

    [Fact]
    public async Task Member_CanReadButNotModifyAnotherUsersCalendar()
    {
        var (alice, key) = await factory.CreateRoomAsync();
        var bob = await factory.JoinRoomAsync(key);
        var record = await CreateAsync(alice, "2026-12-01T15:30:00", "Europe/Moscow");

        var bobView = await bob.SuccessAsync<CalendarRecordsResponse>(await bob.GetAsync($"/api/calendar/users/{alice.UserId}/records"));
        Assert.Equal(record.Id, Assert.Single(bobView.Records).Id);

        var attempt = new { localDateTime = "2027-01-01T00:00:00", timeZoneId = "UTC", title = "взлом", text = "" };
        await bob.ProblemAsync(await bob.PutAsync($"/api/calendar/me/records/{record.Id}", attempt), StatusCodes.Status404NotFound);
        await bob.ProblemAsync(await bob.DeleteAsync($"/api/calendar/me/records/{record.Id}"), StatusCodes.Status404NotFound);

        Assert.Equal(record.Id, Assert.Single(await ListAsync(alice, alice.UserId)).Id);
    }
}
