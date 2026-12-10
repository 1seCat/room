using Komnata.Api;
using Komnata.Api.Auth;
using Komnata.Api.Common;
using Komnata.Api.Features.Account;
using Komnata.Api.Features.Auth;
using Komnata.Api.Features.Boards;
using Komnata.Api.Features.Calendar;
using Komnata.Api.Features.Files;
using Komnata.Api.Features.Internal;
using Komnata.Api.Features.Rooms;
using Komnata.Api.Health;
using Komnata.Api.Middleware;
using Komnata.Domain;
using Komnata.Infrastructure;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Serilog;
using Serilog.Events;

var builder = WebApplication.CreateBuilder(args);

// Логи Serilog пишутся в stdout в структурированном виде; в Yandex Cloud они попадают в Cloud Logging.
// Пароли, ключи комнат, cookie и токены в логи не пишутся ни при каких настройках.
builder.Host.UseSerilog((context, _, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Application", "Komnata.Api"));

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApiServices(builder.Configuration, builder.Environment);

// Тело запроса больше «размер файла + запас на multipart» отклоняется самим сервером (413),
// не попадая в обработчик.
builder.WebHost.ConfigureKestrel(options =>
    options.Limits.MaxRequestBodySize = Limits.MaxFileSizeBytes + 512 * 1024);

var app = builder.Build();

// Миграции базы данных и бакет хранилища — до начала приёма запросов.
await app.InitializeAsync();

var documentationEnabled = builder.Configuration.GetValue($"{ApiDocumentationOptions.SectionName}:{nameof(ApiDocumentationOptions.Enabled)}", false);

// Порядок посредников:
// 1. Заголовки безопасности — на все ответы, включая ошибки.
// 2. CORS — до обработки ошибок, чтобы браузер видел тела ответов 4xx/5xx.
// 3. Логирование запросов — фиксирует итоговый статус ответа.
// 4. Обработчик исключений — превращает исключения в ответы ProblemDetails.
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseCors(ApiServiceCollectionExtensions.CorsPolicyName);
app.UseSerilogRequestLogging(options =>
{
    options.GetLevel = (httpContext, _, exception) => exception is not null
        ? exception is DomainException
            ? LogEventLevel.Warning
            : LogEventLevel.Error
        : httpContext.Response.StatusCode >= StatusCodes.Status500InternalServerError
            ? LogEventLevel.Error
            : httpContext.Response.StatusCode >= StatusCodes.Status400BadRequest
                ? LogEventLevel.Warning
                : LogEventLevel.Information;
});
app.UseExceptionHandler();

if (builder.Configuration.GetValue($"{ProxyOptions.SectionName}:{nameof(ProxyOptions.TrustForwardedHeaders)}", true))
{
    app.UseForwardedHeaders();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseRateLimiter();

// Swagger UI — посредник, а не эндпоинт, поэтому размещаем его до проверки прав:
// интерфейс документации должен открываться без входа в аккаунт.
if (documentationEnabled)
{
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "Komnata API v1");
        options.DocumentTitle = "Komnata API";
    });
}

app.UseAuthentication();
// CSRF: каждый изменяющий запрос к /api обязан содержать валидный токен.
app.UseMiddleware<CsrfProtectionMiddleware>();
app.UseAuthorization();

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false })
    .AllowAnonymous()
    .WithTags("Проверки состояния");
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResponseWriter = HealthReportWriter.WriteJsonAsync,
})
    .AllowAnonymous()
    .WithTags("Проверки состояния");

app.MapAuthEndpoints();
app.MapMeEndpoints();
app.MapRoomEndpoints();
app.MapBoardEndpoints();
app.MapCalendarEndpoints();
app.MapFileEndpoints();
app.MapInternalEndpoints(builder.Configuration.GetSection(JobsOptions.SectionName).Get<JobsOptions>() ?? new JobsOptions());

if (documentationEnabled)
{
    app.MapOpenApi().AllowAnonymous();
}

app.Run();

/// <summary>Точка входа приложения. Открытый тип нужен интеграционным тестам (WebApplicationFactory).</summary>
public partial class Program;
