using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using FluentValidation;
using Komnata.Api.Auth;
using Komnata.Api.Common;
using Komnata.Api.DataProtection;
using Komnata.Api.Features.Auth;
using Komnata.Api.Health;
using Komnata.Api.Jobs;
using Komnata.Api.OpenApi;
using Komnata.Api.Services;
using Komnata.Domain;
using Komnata.Infrastructure.Storage;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Komnata.Api;

public static class ApiServiceCollectionExtensions
{
    /// <summary>Имя политики rate limiting для регистрации и входа.</summary>
    public const string AuthRateLimitPolicy = "auth";

    public const string CorsPolicyName = "frontend";

    public static IServiceCollection AddApiServices(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton(TimeProvider.System);
        // Валидаторы — внутренние классы, поэтому includeInternalValidators обязателен:
        // без него они не регистрируются, и каждый запрос с проверкой тела падает с 500.
        services.AddValidatorsFromAssembly(
            typeof(ApiServiceCollectionExtensions).Assembly,
            ServiceLifetime.Scoped,
            filter: null,
            includeInternalTypes: true);

        // Единый формат ошибок ProblemDetails; идентификатор запроса помогает искать запись в логах.
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
        });
        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        });

        services.Configure<AuthOptions>(configuration.GetSection(AuthOptions.SectionName));
        services.Configure<RateLimitOptions>(configuration.GetSection(RateLimitOptions.SectionName));
        services.Configure<FrontendOptions>(configuration.GetSection(FrontendOptions.SectionName));
        services.Configure<JobsOptions>(configuration.GetSection(JobsOptions.SectionName));
        services.Configure<ApiDocumentationOptions>(configuration.GetSection(ApiDocumentationOptions.SectionName));

        // --- Аутентификация и защита запросов ---
        services.AddAuthentication(options =>
        {
            options.DefaultScheme = KomnataAuthHandler.SchemeName;
            options.DefaultChallengeScheme = KomnataAuthHandler.SchemeName;
            options.DefaultForbidScheme = KomnataAuthHandler.SchemeName;
        })
            .AddScheme<KomnataAuthOptions, KomnataAuthHandler>(KomnataAuthHandler.SchemeName, _ => { });

        // По умолчанию каждый эндпоинт требует входа; публичные помечаются AllowAnonymous явным образом.
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        services.AddAntiforgery(options =>
        {
            options.HeaderName = AuthEndpoints.CsrfHeaderName;
            options.FormFieldName = "__RequestVerificationToken";
            options.Cookie.Name = "komnata_csrf";
            options.Cookie.HttpOnly = true;
            options.Cookie.Path = "/";
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = environment.IsDevelopment() && !configuration.GetValue("Auth:SecureCookies", true)
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;
        });

        // Ключи Data Protection (защита CSRF-cookie) хранятся в Object Storage, а не в локальной папке
        // контейнера: иначе каждый экземпляр получает свой ключ и отклоняет токены, выданные другим экземпляром.
        services.AddSingleton<IXmlRepository>(provider => new ObjectStorageXmlRepository(provider.GetRequiredService<IObjectStorage>()));
        services.AddDataProtection()
            .SetApplicationName("Komnata")
            .SetDefaultKeyLifetime(TimeSpan.FromDays(365));
        services.AddOptions<KeyManagementOptions>()
            .Configure<IXmlRepository>((options, repository) => options.XmlRepository = repository);

        var rateLimit = configuration.GetSection(RateLimitOptions.SectionName).Get<RateLimitOptions>() ?? new RateLimitOptions();
        var authWindow = TimeSpan.FromSeconds(Math.Max(1, rateLimit.AuthWindowSeconds));
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // Регистрация и вход: скользящее окно на IP клиента (IP берётся с учётом X-Forwarded-For от прокси платформы).
            options.AddPolicy(AuthRateLimitPolicy, context => RateLimitPartition.GetSlidingWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = Math.Max(1, rateLimit.AuthPermitLimit),
                    Window = authWindow,
                    SegmentsPerWindow = 6,
                    QueueLimit = 0,
                }));

            options.OnRejected = async (context, cancellationToken) =>
            {
                var response = context.HttpContext.Response;
                response.StatusCode = StatusCodes.Status429TooManyRequests;

                // Метаданные есть не у всех лимитеров — тогда сообщаем длину одного сегмента окна.
                if (!context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    retryAfter = authWindow / 6;
                }

                response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                await response.WriteAsJsonAsync(new ProblemDetails
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = "Слишком много запросов",
                    Detail = "Повторите попытку позже.",
                    Extensions = { ["code"] = "rate_limited" },
                }, cancellationToken);
            };
        });

        var frontend = configuration.GetSection(FrontendOptions.SectionName).Get<FrontendOptions>() ?? new FrontendOptions();
        services.AddCors(options => options.AddPolicy(CorsPolicyName, policy =>
        {
            if (frontend.AllowedOrigins.Length > 0)
            {
                policy.WithOrigins(frontend.AllowedOrigins).AllowCredentials();
            }
            else
            {
                // Без явно перечисленных адресов фронтенда межсайтовые запросы с cookie не разрешаются.
                policy.SetIsOriginAllowed(_ => false);
            }

            policy.AllowAnyHeader().AllowAnyMethod().WithExposedHeaders("Retry-After", "Location", "ETag");
        }));

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            // Приложение доступно только через прокси платформы, поэтому доверяем всем прокси.
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

        // --- Сервисы ---
        services.AddScoped(static provider =>
        {
            var principal = provider.GetRequiredService<IHttpContextAccessor>().HttpContext?.User;
            return principal is null ? throw new UnauthorizedException() : CurrentUser.From(principal);
        });
        services.AddScoped<AuthCookies>();
        services.AddScoped<SessionService>();
        services.AddScoped<AuthService>();
        services.AddScoped<RoomService>();
        services.AddScoped<AccountService>();
        services.AddScoped<FileService>();
        services.AddScoped<PendingObjectDeletionQueue>();
        services.AddScoped<PendingDeletionProcessor>();
        services.AddScoped<CleanupService>();
        services.AddScoped<FileUrlBuilder>();
        services.AddSingleton<IAuditLog, AuditLog>();

        services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>("postgres", tags: ["ready"])
            .AddCheck<ObjectStorageHealthCheck>("object-storage", tags: ["ready"]);

        services.AddApiDocumentation();

        if (configuration.GetValue($"{JobsOptions.SectionName}:{nameof(JobsOptions.Enabled)}", true))
        {
            services.AddHostedService<CleanupBackgroundService>();
        }

        return services;
    }
}
