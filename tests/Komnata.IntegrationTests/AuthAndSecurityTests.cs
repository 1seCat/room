using System.Text;
using System.Text.Json;
using Komnata.Domain;
using Komnata.Domain.Entities;
using Komnata.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Komnata.IntegrationTests;

/// <summary>Типовые сценарии регистрации в комнате.</summary>
internal static class TestFlow
{
    /// <summary>Создаёт комнату и возвращает клиента владельца вместе с ключом (ключ показывается только при создании).</summary>
    public static async Task<(ApiClient Owner, string RoomKey)> CreateRoomAsync(this KomnataApiFactory factory)
    {
        var owner = factory.CreateClient();
        var auth = await owner.RegisterAsync(factory.NewLogin());
        return (owner, auth.RoomKey!);
    }

    public static async Task<ApiClient> JoinRoomAsync(this KomnataApiFactory factory, string roomKey)
    {
        var member = factory.CreateClient();
        await member.RegisterAsync(factory.NewLogin(), scenario: "join", roomKey: roomKey);
        return member;
    }

    public static async Task<FileDto> UploadPngAsync(this ApiClient client, int width = 64, int height = 48)
    {
        return await client.SuccessAsync<FileDto>(
            await client.UploadAsync("/api/files", KomnataApiFactory.MakeImage(SKEncodedImageFormat.Png, width, height), "photo.png", "image/png"),
            StatusCodes.Status201Created);
    }

    public static async Task<BoardRecordDto> CreateStickerAsync(
        this ApiClient client,
        string type = "Tactility",
        string title = "Мягкий плед",
        string text = "Тактильная игрушка",
        double positionX = 100,
        double positionY = 200,
        double width = 300,
        double height = 200,
        Guid[]? imageFileIds = null)
    {
        return await client.SuccessAsync<BoardRecordDto>(
            await client.PostAsync("/api/boards/me/records", new
            {
                type,
                title,
                text,
                positionX,
                positionY,
                width,
                height,
                imageFileIds,
            }),
            StatusCodes.Status201Created);
    }

    public static async Task<Dictionary<Guid, string>> StorageKeysAsync(this KomnataApiFactory factory, params Guid[] fileIds)
    {
        using var scope = factory.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Files
            .AsNoTracking()
            .Where(file => fileIds.Contains(file.Id))
            .ToDictionaryAsync(file => file.Id, file => file.StorageKey);
    }
}

[Collection(ApiCollection.Name)]
public sealed class AuthTests(KomnataApiFactory factory)
{
    private const string Strong = KomnataApiFactory.StrongPassword;

    [Fact]
    public async Task Register_CreateScenario_MakesOwner_AndShowsRoomKeyOnce()
    {
        var client = factory.CreateClient();

        var auth = await client.RegisterAsync(factory.NewLogin(), displayName: "Анна", timeZoneId: "Europe/Moscow");

        Assert.NotNull(auth.RoomKey);
        Assert.Matches("^[0-9A-HJKMNP-TV-Z]{5}(-[0-9A-HJKMNP-TV-Z]{5}){3}$", auth.RoomKey);
        Assert.Equal("owner", auth.Room!.Role);
        Assert.True(auth.Room.IsOwner);
        Assert.Equal(1, auth.Room.MemberCount);
        Assert.Equal("Анна", auth.User.DisplayName);
        Assert.Equal("Europe/Moscow", auth.User.TimeZoneId);
        Assert.Equal(Limits.MaxUserStorageBytes, auth.StorageLimitBytes);

        // Ключ больше нигде не показывается: в /api/me его нет.
        var me = await client.GetMeAsync();
        Assert.Equal(auth.Room.Id, me.Room!.Id);
        Assert.False(string.IsNullOrWhiteSpace(me.CsrfToken));
        Assert.DoesNotContain("roomkey", await (await client.GetAsync("/api/me")).Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Register_JoinWithWrongKey_DoesNotCreateAccount()
    {
        var client = factory.CreateClient();
        var login = factory.NewLogin();

        var problem = await client.ProblemAsync(
            await client.PostAsync("/api/auth/register", JoinBody(login, "AAAAA-BBBBB-CCCCC-DDDDD")),
            StatusCodes.Status400BadRequest);

        Assert.Equal("validation_error", problem.Code);
        Assert.True(problem.Errors.ContainsKey("roomKey"));

        var loginAttempt = await client.PostAsync("/api/auth/login", new { login, password = Strong });
        Assert.Equal(StatusCodes.Status401Unauthorized, (int)loginAttempt.StatusCode);
    }

    [Fact]
    public async Task Register_RejectsMismatchedAndWeakPasswords()
    {
        var client = factory.CreateClient();

        var mismatch = await client.ProblemAsync(
            await client.PostAsync("/api/auth/register", RegisterBody(factory.NewLogin(), Strong, Strong + "x")),
            StatusCodes.Status400BadRequest);
        Assert.Equal(new[] { "Пароли не совпадают." }, mismatch.Errors["passwordConfirmation"]);

        var common = await client.ProblemAsync(
            await client.PostAsync("/api/auth/register", RegisterBody(factory.NewLogin(), "passwordpassword", "passwordpassword")),
            StatusCodes.Status400BadRequest);
        Assert.Contains("password", common.Errors.Keys);

        var shortPassword = await client.ProblemAsync(
            await client.PostAsync("/api/auth/register", RegisterBody(factory.NewLogin(), "Short1!", "Short1!")),
            StatusCodes.Status400BadRequest);
        Assert.Contains("password", shortPassword.Errors.Keys);
    }

    [Fact]
    public async Task Register_RejectsDuplicateLoginIgnoringCase()
    {
        var first = factory.CreateClient();
        var login = "Ivan_" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        await first.RegisterAsync(login);

        var second = factory.CreateClient();
        var problem = await second.ProblemAsync(
            await second.PostAsync("/api/auth/register", RegisterBody(login.ToLowerInvariant(), Strong, Strong)),
            StatusCodes.Status409Conflict);

        Assert.Equal("login_taken", problem.Code);
    }

    [Fact]
    public async Task Login_DoesNotRevealWhetherLoginExists()
    {
        var client = factory.CreateClient();
        var existing = await client.RegisterAsync(factory.NewLogin());

        var wrongPassword = await client.ProblemAsync(
            await client.PostAsync("/api/auth/login", new { login = existing.User.Login, password = "Wrong-Password-1" }),
            StatusCodes.Status401Unauthorized);
        var unknownLogin = await client.ProblemAsync(
            await client.PostAsync("/api/auth/login", new { login = factory.NewLogin(), password = "Wrong-Password-1" }),
            StatusCodes.Status401Unauthorized);

        Assert.Equal(unknownLogin.Title, wrongPassword.Title);
        Assert.Equal(unknownLogin.Detail, wrongPassword.Detail);
        Assert.Equal(unknownLogin.Code, wrongPassword.Code);
    }

    [Fact]
    public async Task Logout_RevokesSession()
    {
        var client = factory.CreateClient();
        await client.RegisterAsync(factory.NewLogin());

        await client.AssertNoContentAsync(await client.PostAsync("/api/auth/logout"));

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)(await client.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_KeepsCurrentSession_AndRevokesOthers()
    {
        var first = factory.CreateClient();
        var auth = await first.RegisterAsync(factory.NewLogin());
        var second = factory.CreateClient();
        await second.LoginAsync(auth.User.Login);
        const string newPassword = "New-Strong-Pass-2026!";

        var wrongCurrent = await first.ProblemAsync(
            await first.PostAsync("/api/auth/change-password", new { currentPassword = "Wrong-Password-1", newPassword, passwordConfirmation = newPassword }),
            StatusCodes.Status400BadRequest);
        Assert.Contains("currentPassword", wrongCurrent.Errors.Keys);

        await first.AssertNoContentAsync(await first.PostAsync("/api/auth/change-password", new { currentPassword = Strong, newPassword, passwordConfirmation = newPassword }));

        // Текущая сессия продолжает работать, остальные завершены.
        await first.GetMeAsync();
        Assert.Equal(StatusCodes.Status401Unauthorized, (int)(await second.GetAsync("/api/me")).StatusCode);

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)(await first.PostAsync("/api/auth/login", new { login = auth.User.Login, password = Strong })).StatusCode);
        var relogin = factory.CreateClient();
        await relogin.LoginAsync(auth.User.Login, newPassword);
    }

    [Fact]
    public async Task DisplayName_FallsBackToLogin_AndProfileCanBeUpdated()
    {
        var client = factory.CreateClient();
        var auth = await client.RegisterAsync(factory.NewLogin());
        Assert.Equal(auth.User.Login, auth.User.DisplayName);

        var updated = await client.SuccessAsync<MeResponse>(await client.PatchAsync("/api/me/profile", new { displayName = "  Боб  ", timeZoneId = "Asia/Tokyo" }));
        Assert.Equal("Боб", updated.User.DisplayName);
        Assert.Equal("Asia/Tokyo", updated.User.TimeZoneId);

        var reset = await client.SuccessAsync<MeResponse>(await client.PatchAsync("/api/me/profile", new { displayName = "" }));
        Assert.Equal(auth.User.Login, reset.User.DisplayName);
        Assert.Equal("Asia/Tokyo", reset.User.TimeZoneId);

        var invalidZone = await client.ProblemAsync(await client.PatchAsync("/api/me/profile", new { timeZoneId = "Mars/Olympus" }), StatusCodes.Status400BadRequest);
        Assert.Contains("timeZoneId", invalidZone.Errors.Keys);
    }

    private static object RegisterBody(string login, string password, string confirmation, string? roomKey = null) => new
    {
        login,
        password,
        passwordConfirmation = confirmation,
        scenario = roomKey is null ? "create" : "join",
        roomKey,
    };

    private static object JoinBody(string login, string roomKey) => RegisterBody(login, Strong, Strong, roomKey);
}

[Collection(ApiCollection.Name)]
public sealed class SecurityTests(KomnataApiFactory factory)
{
    private const string Strong = KomnataApiFactory.StrongPassword;

    [Fact]
    public async Task MutatingRequest_WithoutCsrfToken_IsRejected()
    {
        var client = factory.CreateClient();

        var problem = await client.ProblemAsync(
            await client.PostAsync("/api/auth/register", new { login = factory.NewLogin(), password = Strong, passwordConfirmation = Strong, scenario = "create" }, withCsrf: false),
            StatusCodes.Status400BadRequest);

        Assert.Equal("csrf_token_invalid", problem.Code);
    }

    [Fact]
    public async Task CsrfToken_IsBoundToCurrentUser()
    {
        var client = factory.CreateClient();
        var anonymousToken = await client.FetchCsrfTokenAsync();
        await client.RegisterAsync(factory.NewLogin());

        // Токен, полученный до входа, после входа недействителен.
        var stale = await client.SendAsync(HttpMethod.Post, "/api/rooms/current/leave", null, withCsrf: false, "X-CSRF-Token", anonymousToken);
        var staleProblem = await client.ProblemAsync(stale, StatusCodes.Status400BadRequest);
        Assert.Equal("csrf_token_invalid", staleProblem.Code);

        // Со свежим токеном запрос проходит проверку CSRF и доходит до бизнес-правила.
        var freshProblem = await client.ProblemAsync(await client.PostAsync("/api/rooms/current/leave"), StatusCodes.Status409Conflict);
        Assert.Equal("owner_must_transfer", freshProblem.Code);
    }

    [Fact]
    public async Task DevelopmentEnvironment_WorksOverPlainHttp()
    {
        // Локальная разработка (docker compose, dotnet run) идёт по HTTP без TLS.
        // Если при этом пометить CSRF-cookie как Secure, фреймворк отклонит каждый изменяющий запрос.
        var development = factory.Factory.WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        await using var _ = development;
        var client = new ApiClient(development.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://localhost/"),
            HandleCookies = true,
        }));

        await client.RegisterAsync(factory.NewLogin());
        var me = await client.GetMeAsync();
        Assert.NotNull(me.Room);
    }

    [Fact]
    public async Task CsrfToken_IssuedByOneInstance_IsAcceptedByAnother()
    {
        var login = factory.NewLogin();
        var registered = factory.CreateClient();
        await registered.RegisterAsync(login);

        // «Второй экземпляр» — отдельный хост приложения с теми же базой и хранилищем.
        var secondInstance = factory.Factory.WithWebHostBuilder(_ => { });
        await using var _ = secondInstance;
        using var firstRaw = factory.CreateRawClient();
        using var secondRaw = secondInstance.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost/"),
            HandleCookies = false,
        });

        // Первый экземпляр выдаёт CSRF-cookie и токен.
        using var tokenResponse = await firstRaw.GetAsync("/api/auth/csrf-token");
        var token = JsonSerializer.Deserialize<CsrfTokenResponse>(await tokenResponse.Content.ReadAsStringAsync(), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var cookies = string.Join("; ", tokenResponse.Headers.GetValues("Set-Cookie").Select(header => header.Split(';')[0]));

        // Ключи защиты должны быть общими — лежат в хранилище, а не в папке контейнера.
        var storedKeys = await factory.Storage.ListKeysAsync("data-protection/keys/", CancellationToken.None);
        Assert.NotEmpty(storedKeys);

        // Второй экземпляр принимает этот токен: он расшифровывает чужой CSRF-cookie общим ключом.
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { login, password = Strong }), Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Cookie", cookies);
        request.Headers.TryAddWithoutValidation(token.HeaderName, token.RequestToken);
        using var response = await secondRaw.SendAsync(request);

        Assert.Equal(StatusCodes.Status200OK, (int)response.StatusCode);
    }

    [Fact]
    public async Task SessionCookie_HasHttpOnlySecureAndLaxAttributes()
    {
        var login = factory.NewLogin();
        var registered = factory.CreateClient();
        await registered.RegisterAsync(login);

        using var raw = factory.CreateRawClient();
        using var tokenResponse = await raw.GetAsync("/api/auth/csrf-token");
        var token = JsonSerializer.Deserialize<CsrfTokenResponse>(await tokenResponse.Content.ReadAsStringAsync(), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var cookies = string.Join("; ", tokenResponse.Headers.GetValues("Set-Cookie").Select(header => header.Split(';')[0]));

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { login, password = Strong }), Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation(token.HeaderName, token.RequestToken);
        request.Headers.TryAddWithoutValidation("Cookie", cookies);
        using var response = await raw.SendAsync(request);

        Assert.Equal(StatusCodes.Status200OK, (int)response.StatusCode);
        var setCookie = string.Join(" | ", response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("komnata_session=", setCookie);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Strong, setCookie, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Anonymous_Requests_ToProtectedEndpoints_Get401()
    {
        var client = factory.CreateClient();

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)(await client.GetAsync("/api/me")).StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, (int)(await client.GetAsync("/api/rooms/current/members")).StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, (int)(await client.GetAsync($"/api/boards/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, (int)(await client.GetAsync($"/api/files/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Login_IsRateLimitedPerClientIp()
    {
        var limited = factory.Factory.WithWebHostBuilder(builder => builder.UseSetting("RateLimiting:AuthPermitLimit", "3"));
        await using var _ = limited;
        var client = new ApiClient(KomnataApiFactory.CreateHttpClient(limited));
        client.Http.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.77");
        var body = new { login = factory.NewLogin(), password = "Wrong-Password-1" };

        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.Equal(StatusCodes.Status401Unauthorized, (int)(await client.PostAsync("/api/auth/login", body)).StatusCode);
        }

        var rejected = await client.PostAsync("/api/auth/login", body);
        var problem = await client.ProblemAsync(rejected, StatusCodes.Status429TooManyRequests);

        Assert.Equal("rate_limited", problem.Code);
        Assert.False(string.IsNullOrEmpty(rejected.Headers.RetryAfter?.ToString()));
    }

    [Fact]
    public async Task User_SeesOnlyDataOfMembersOfOwnRoom()
    {
        var (alice, key) = await factory.CreateRoomAsync();
        var bob = await factory.JoinRoomAsync(key);
        var (carol, _) = await factory.CreateRoomAsync();

        // Участник той же комнаты видит данные.
        Assert.Equal(StatusCodes.Status200OK, (int)(await bob.GetAsync($"/api/boards/{alice.UserId}")).StatusCode);
        Assert.Equal(StatusCodes.Status200OK, (int)(await bob.GetAsync($"/api/calendar/users/{alice.UserId}/records")).StatusCode);

        // Участник другой комнаты не видит — даже зная идентификаторы.
        Assert.Equal("not_found", (await carol.ProblemAsync(await carol.GetAsync($"/api/boards/{alice.UserId}"), StatusCodes.Status404NotFound)).Code);
        Assert.Equal("not_found", (await carol.ProblemAsync(await carol.GetAsync($"/api/calendar/users/{alice.UserId}/records"), StatusCodes.Status404NotFound)).Code);

        // Ещё не прикреплённый файл виден только владельцу.
        var pending = await alice.UploadPngAsync();
        Assert.Equal(StatusCodes.Status200OK, (int)(await alice.GetAsync(pending.Url)).StatusCode);
        Assert.Equal("not_found", (await bob.ProblemAsync(await bob.GetAsync(pending.Url), StatusCodes.Status404NotFound)).Code);

        // Прикреплённый к стикеру файл виден участникам комнаты, но не чужим.
        var sticker = await alice.CreateStickerAsync(imageFileIds: new[] { pending.Id });
        Assert.Equal(pending.Id, Assert.Single(sticker.Images).FileId);
        Assert.Equal(StatusCodes.Status200OK, (int)(await bob.GetAsync(pending.Url)).StatusCode);
        Assert.Equal("not_found", (await carol.ProblemAsync(await carol.GetAsync(pending.Url), StatusCodes.Status404NotFound)).Code);
        Assert.Equal("not_found", (await carol.ProblemAsync(await carol.GetAsync(pending.ThumbnailUrl!), StatusCodes.Status404NotFound)).Code);
    }

    [Fact]
    public async Task Member_CannotModifyAnotherUsersSticker_ByDirectApiRequest()
    {
        var (alice, key) = await factory.CreateRoomAsync();
        var bob = await factory.JoinRoomAsync(key);
        var sticker = await alice.CreateStickerAsync();

        await bob.ProblemAsync(
            await bob.PutAsync($"/api/boards/me/records/{sticker.Id}", new { type = "Other", title = "взлом", text = "" }),
            StatusCodes.Status404NotFound);
        await bob.ProblemAsync(
            await bob.PatchAsync($"/api/boards/me/records/{sticker.Id}/position", new { positionX = 9999 }),
            StatusCodes.Status404NotFound);
        await bob.ProblemAsync(await bob.DeleteAsync($"/api/boards/me/records/{sticker.Id}"), StatusCodes.Status404NotFound);

        var board = await alice.SuccessAsync<BoardResponse>(await alice.GetAsync($"/api/boards/{alice.UserId}"));
        var record = Assert.Single(board.Records);
        Assert.Equal(sticker.Id, record.Id);
        Assert.Equal(sticker.Title, record.Title);
        Assert.Equal(sticker.PositionX, record.PositionX);
    }

    [Fact]
    public async Task DeactivatedUser_LosesAccessImmediately()
    {
        var client = factory.CreateClient();
        await client.RegisterAsync(factory.NewLogin());
        await client.GetMeAsync();

        using (var scope = factory.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Users.Where(user => user.Id == client.UserId).ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsActive, false));
        }

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)(await client.GetAsync("/api/me")).StatusCode);
    }
}
