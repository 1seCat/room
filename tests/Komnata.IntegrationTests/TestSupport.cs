using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DotNet.Testcontainers.Builders;
using Microsoft.AspNetCore.Http;
using DotNet.Testcontainers.Containers;
using Testcontainers.PostgreSql;
using Komnata.Infrastructure.Storage;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Komnata.IntegrationTests;

/// <summary>Поднимает API в памяти вместе с настоящими PostgreSQL 16 и MinIO (S3-совместимое хранилище).</summary>
public sealed class KomnataApiFactory : IAsyncLifetime
{
    public const string StrongPassword = "Pr7$kLm9#xQz!2026";

    private const string PostgresImage = "docker.io/library/postgres:16-alpine";

    // Официальный образ minio/minio удалён из Docker Hub; это тот же MinIO (RELEASE.2025-07-23) из архива Bitnami.
    private const string MinioImage = "docker.io/bitnamilegacy/minio:2025.7.23-debian-12-r5";

    private const string MinioUser = "minio-admin";

    private const string MinioPassword = "minio-admin";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder(PostgresImage)
        .Build();

    private readonly IContainer _minio = new ContainerBuilder(MinioImage)
        .WithEnvironment("MINIO_ROOT_USER", MinioUser)
        .WithEnvironment("MINIO_ROOT_PASSWORD", MinioPassword)
        .WithPortBinding(9000, true)
        .WithWaitStrategy(Wait.ForUnixContainer()
            .UntilHttpRequestIsSucceeded(request => request.ForPath("/minio/health/ready").ForPort(9000)))
        .Build();

    private WebApplicationFactory<Program> _factory = null!;

    public WebApplicationFactory<Program> Factory => _factory;

    /// <summary>Прямой доступ к хранилищу — чтобы проверять физическое удаление объектов.</summary>
    public IObjectStorage Storage => _factory.Services.GetRequiredService<IObjectStorage>();

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _minio.StartAsync());
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(ConfigureHost);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
        await _minio.DisposeAsync();
    }

    private void ConfigureHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Database", _postgres.GetConnectionString());
        builder.UseSetting("ObjectStorage:Endpoint", $"http://{_minio.Hostname}:{_minio.GetMappedPublicPort(9000)}");
        builder.UseSetting("ObjectStorage:AccessKey", MinioUser);
        builder.UseSetting("ObjectStorage:SecretKey", MinioPassword);
        builder.UseSetting("ObjectStorage:AutoCreateBucket", "true");
        builder.UseSetting("PasswordHashing:Iterations", "1000");
        builder.UseSetting("RateLimiting:AuthPermitLimit", "1000");
        builder.UseSetting("Jobs:Enabled", "false");
        builder.UseSetting("Jobs:InternalKey", "test-internal-key");
        builder.UseSetting("OpenApi:Enabled", "true");
    }

    /// <summary>
    /// Клиент с собственным хранилищем cookie. Адрес https, чтобы клиент отправлял Secure-cookie
    /// так же, как это делает браузер на рабочем сайте.
    /// </summary>
    public ApiClient CreateClient(Func<HttpClient, HttpClient>? customize = null)
    {
        return new ApiClient(CreateHttpClient(_factory, customize));
    }

    public static HttpClient CreateHttpClient(WebApplicationFactory<Program> factory, Func<HttpClient, HttpClient>? customize = null)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost/"),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        return customize is null ? client : customize(client);
    }

    /// <summary>Сырой клиент без обработки cookie — чтобы проверять атрибуты Set-Cookie.</summary>
    public HttpClient CreateRawClient()
    {
        return _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost/"),
            HandleCookies = false,
        });
    }

    public string NewLogin() => $"user_{Guid.NewGuid():N}";

    public static byte[] MakeImage(SKEncodedImageFormat format, int width = 64, int height = 48)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.SeaGreen);
        using var data = bitmap.Encode(format, 90);
        return data.ToArray();
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<KomnataApiFactory>
{
    public const string Name = "Komnata API";

    private ApiCollection()
    {
    }
}

// --- Контракты ответов (зеркала DTO приложения) ---

public sealed record UserDto(Guid Id, string Login, string DisplayName, string TimeZoneId, DateTime CreatedAt);

public sealed record RoomDto(Guid Id, string Name, string Role, bool IsOwner, int MemberCount);

public sealed record AuthResponse(UserDto User, RoomDto? Room, string? RoomKey, long StorageUsedBytes, long StorageLimitBytes);

public sealed record MeResponse(
    UserDto User,
    RoomDto? Room,
    long StorageUsedBytes,
    long StorageLimitBytes,
    string CsrfToken,
    string CsrfHeaderName);

public sealed record CsrfTokenResponse(string RequestToken, string HeaderName);

public sealed record RoomCreatedResponse(RoomDto Room, string RoomKey);

public sealed record RoomKeyResponse(Guid RoomId, string RoomKey);

public sealed record RoomMemberDto(Guid UserId, string DisplayName, string Login, string Role, DateTime JoinedAt);

public sealed record RoomMembersResponse(Guid RoomId, List<RoomMemberDto> Items);

public sealed record ImageDto(Guid FileId, int SortOrder, string Url, string? ThumbnailUrl, string OriginalName, int Width, int Height);

public sealed record BoardRecordDto(
    Guid Id,
    string Type,
    string Title,
    string Text,
    double PositionX,
    double PositionY,
    double Width,
    double Height,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    bool IsFavorite,
    List<ImageDto> Images);

public sealed record BoardResponse(Guid UserId, string DisplayName, List<BoardRecordDto> Records);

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
    List<ImageDto> Images);

public sealed record CalendarRecordsResponse(Guid UserId, List<CalendarRecordDto> Records);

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

/// <summary>Разобранный ответ ProblemDetails.</summary>
public sealed record ApiProblem(int Status, string? Title, string? Detail, string? Code, Dictionary<string, string[]> Errors)
{
    public static ApiProblem Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var errors = new Dictionary<string, string[]>();
        if (root.TryGetProperty("errors", out var errorsElement) && errorsElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in errorsElement.EnumerateObject())
            {
                errors[property.Name] = property.Value.EnumerateArray().Select(item => item.GetString() ?? string.Empty).ToArray();
            }
        }

        return new ApiProblem(
            root.TryGetProperty("status", out var status) ? status.GetInt32() : 0,
            root.TryGetProperty("title", out var title) ? title.GetString() : null,
            root.TryGetProperty("detail", out var detail) ? detail.GetString() : null,
            root.TryGetProperty("code", out var code) ? code.GetString() : null,
            errors);
    }
}

/// <summary>Тонкий клиент API: JSON, cookie и обязательный CSRF-токен для изменяющих запросов.</summary>
public sealed class ApiClient(HttpClient http)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private string _csrfHeader = "X-CSRF-Token";

    public HttpClient Http { get; } = http;

    public string Login { get; private set; } = string.Empty;

    public Guid UserId { get; private set; }

    public string? CsrfToken { get; private set; }

    public Task<HttpResponseMessage> GetAsync(string url) => SendAsync(HttpMethod.Get, url);

    public Task<HttpResponseMessage> PostAsync(string url, object? body = null, bool withCsrf = true) => SendAsync(HttpMethod.Post, url, body, withCsrf);

    public Task<HttpResponseMessage> PutAsync(string url, object? body = null) => SendAsync(HttpMethod.Put, url, body);

    public Task<HttpResponseMessage> PatchAsync(string url, object? body = null) => SendAsync(HttpMethod.Patch, url, body);

    public Task<HttpResponseMessage> DeleteAsync(string url, object? body = null) => SendAsync(HttpMethod.Delete, url, body);

    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string url,
        object? body = null,
        bool withCsrf = true,
        string? extraHeaderName = null,
        string? extraHeaderValue = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body, body.GetType(), Json), Encoding.UTF8, "application/json");
        }

        if (withCsrf && method != HttpMethod.Get && method != HttpMethod.Head)
        {
            // Токен привязан к текущему пользователю, поэтому перед каждым изменяющим запросом берём свежий.
            request.Headers.TryAddWithoutValidation(_csrfHeader, await FetchCsrfTokenAsync());
        }

        if (extraHeaderName is not null && extraHeaderValue is not null)
        {
            request.Headers.TryAddWithoutValidation(extraHeaderName, extraHeaderValue);
        }

        return await Http.SendAsync(request);
    }

    public async Task<HttpResponseMessage> UploadAsync(string url, byte[] content, string fileName, string contentType, bool withCsrf = true)
    {
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(content);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(fileContent, "file", fileName);

        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = form };
        if (withCsrf)
        {
            request.Headers.TryAddWithoutValidation(_csrfHeader, await FetchCsrfTokenAsync());
        }

        return await Http.SendAsync(request);
    }

    public async Task<string> FetchCsrfTokenAsync()
    {
        using var response = await Http.GetAsync("/api/auth/csrf-token");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"GET /api/auth/csrf-token вернул {(int)response.StatusCode}: {body}");
        var token = JsonSerializer.Deserialize<CsrfTokenResponse>(body, Json)!;
        _csrfHeader = token.HeaderName;
        CsrfToken = token.RequestToken;
        return token.RequestToken;
    }

    public async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(body, Json)
            ?? throw new InvalidOperationException($"Не удалось разобрать ответ как {typeof(T).Name}: {body}");
    }

    public async Task<ApiProblem> ProblemAsync(HttpResponseMessage response, int expectedStatus)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(
            (int)response.StatusCode == expectedStatus,
            $"Ожидался статус {expectedStatus}, получен {(int)response.StatusCode}. Тело: {body}");
        return ApiProblem.Parse(body);
    }

    public async Task<T> SuccessAsync<T>(HttpResponseMessage response, int expectedStatus = StatusCodes.Status200OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(
            (int)response.StatusCode == expectedStatus,
            $"Ожидался статус {expectedStatus}, получен {(int)response.StatusCode}. Тело: {body}");
        return JsonSerializer.Deserialize<T>(body, Json)!;
    }

    public async Task AssertNoContentAsync(HttpResponseMessage response, int expectedStatus = StatusCodes.Status204NoContent)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(
            (int)response.StatusCode == expectedStatus,
            $"Ожидался статус {expectedStatus}, получен {(int)response.StatusCode}. Тело: {body}");
    }

    public async Task<AuthResponse> RegisterAsync(
        string login,
        string password = KomnataApiFactory.StrongPassword,
        string scenario = "create",
        string? roomKey = null,
        string? displayName = null,
        string? timeZoneId = null)
    {
        var response = await PostAsync("/api/auth/register", new
        {
            login,
            password,
            passwordConfirmation = password,
            scenario,
            displayName,
            timeZoneId,
            roomKey,
        });
        var auth = await SuccessAsync<AuthResponse>(response, StatusCodes.Status201Created);
        Login = login;
        UserId = auth.User.Id;
        return auth;
    }

    public async Task<AuthResponse> LoginAsync(string login, string password = KomnataApiFactory.StrongPassword)
    {
        var auth = await SuccessAsync<AuthResponse>(await PostAsync("/api/auth/login", new { login, password }));
        Login = login;
        UserId = auth.User.Id;
        return auth;
    }

    public async Task<MeResponse> GetMeAsync() => await SuccessAsync<MeResponse>(await GetAsync("/api/me"));
}
