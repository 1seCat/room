using Komnata.Domain;
using Komnata.Infrastructure.Configuration;
using Komnata.Infrastructure.Persistence;
using Komnata.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Komnata.Api.Health;

internal sealed class DatabaseHealthCheck(AppDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            return await db.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : new HealthCheckResult(context.Registration.FailureStatus, "База данных недоступна.");
        }
        catch (Exception exception)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "База данных недоступна.", exception);
        }
    }
}

internal sealed class ObjectStorageHealthCheck(IObjectStorage storage) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            return await storage.BucketExistsAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : new HealthCheckResult(context.Registration.FailureStatus, "Бакет Object Storage не существует.");
        }
        catch (Exception exception)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "Object Storage недоступен.", exception);
        }
    }
}

/// <summary>Ответ health checks в виде JSON: статус и состояние каждой проверки.</summary>
internal static class HealthReportWriter
{
    public static Task WriteJsonAsync(HttpContext httpContext, HealthReport report)
    {
        var payload = new
        {
            status = report.Status.ToString(),
            totalDurationMs = Math.Round(report.TotalDuration.TotalMilliseconds, 1),
            entries = report.Entries.ToDictionary(
                entry => entry.Key,
                entry => new
                {
                    status = entry.Value.Status.ToString(),
                    durationMs = Math.Round(entry.Value.Duration.TotalMilliseconds, 1),
                    description = entry.Value.Description,
                    error = entry.Value.Exception?.Message,
                },
                StringComparer.OrdinalIgnoreCase),
        };
        return httpContext.Response.WriteAsJsonAsync(payload, httpContext.RequestAborted);
    }
}

/// <summary>Подготовка при запуске: миграции базы данных и бакет хранилища.</summary>
public static class AppInitialization
{
    /// <summary>Произвольный постоянный номер advisory-блокировки PostgreSQL для миграций.</summary>
    private const long MigrationLockId = 411_927_003_125;

    /// <summary>Обращения к хранилищу при запуске повторяются: оно может быть ещё не готово, хотя уже сообщает о готовности.</summary>
    private const int StorageStartupAttempts = 15;
    private static readonly TimeSpan StorageStartupDelay = TimeSpan.FromSeconds(1);

    public static async Task InitializeAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var services = scope.ServiceProvider;
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Komnata.Startup");

        if (services.GetRequiredService<IOptions<DatabaseOptions>>().Value.ApplyMigrationsAtStartup)
        {
            await ApplyMigrationsAsync(services.GetRequiredService<AppDbContext>(), logger);
        }

        if (services.GetRequiredService<IOptions<ObjectStorageOptions>>().Value.AutoCreateBucket)
        {
            var storage = services.GetRequiredService<IObjectStorage>();
            var bucket = services.GetRequiredService<IOptions<ObjectStorageOptions>>().Value.Bucket;
            await RetryWhileStorageUnavailableAsync(async cancellationToken =>
            {
                if (!await storage.BucketExistsAsync(cancellationToken))
                {
                    await storage.CreateBucketAsync(cancellationToken);
                    logger.LogInformation("Создан бакет Object Storage: {Bucket}", bucket);
                }
            }, logger, StorageStartupAttempts, StorageStartupDelay, CancellationToken.None);
        }
    }

    /// <summary>
    /// Повторяет действие, пока хранилище отвечает <see cref="StorageUnavailableException"/>;
    /// после последней попытки исключение выходит наружу. Нужно при запуске рядом с MinIO:
    /// например, обёртка Bitnami сначала поднимает временный сервер, через несколько секунд
    /// останавливает его и запускает постоянный — проверка готовности при этом уже зелёная.
    /// </summary>
    internal static async Task RetryWhileStorageUnavailableAsync(
        Func<CancellationToken, Task> action,
        ILogger logger,
        int attempts,
        TimeSpan delay,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await action(cancellationToken);
                return;
            }
            catch (StorageUnavailableException exception) when (attempt < attempts)
            {
                logger.LogWarning(
                    "Хранилище недоступно при запуске (попытка {Attempt} из {Attempts}): {Message}",
                    attempt, attempts, exception.Message);
                await Task.Delay(delay, cancellationToken);
            }
        }
    }

    private static async Task ApplyMigrationsAsync(AppDbContext db, ILogger logger)
    {
        // Несколько экземпляров могут запускаться одновременно: advisory-блокировка выстраивает их в очередь.
        var connection = db.Database.GetDbConnection();
        await connection.OpenAsync(CancellationToken.None);
        await using var command = connection.CreateCommand();
        var parameter = command.CreateParameter();
        parameter.ParameterName = "lock";
        parameter.Value = MigrationLockId;
        command.Parameters.Add(parameter);

        try
        {
            command.CommandText = "SELECT pg_advisory_lock(@lock)";
            await command.ExecuteNonQueryAsync(CancellationToken.None);

            // Таблицу истории создаём заранее и идемпотентно: иначе первая же проверка миграций
            // на пустой базе завершается ошибкой «отношение не существует» и попадает в лог как ошибка.
            var historyRepository = db.GetService<IHistoryRepository>();
            await db.Database.ExecuteSqlRawAsync(historyRepository.GetCreateIfNotExistsScript(), CancellationToken.None);

            var pending = await db.Database.GetPendingMigrationsAsync(CancellationToken.None);
            if (pending.Any())
            {
                logger.LogInformation("Применяются миграции: {Migrations}", string.Join(", ", pending));
            }

            await db.Database.MigrateAsync(CancellationToken.None);
        }
        finally
        {
            command.CommandText = "SELECT pg_advisory_unlock(@lock)";
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }
}
