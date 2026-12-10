using Komnata.Api.Health;
using Komnata.Domain;
using Microsoft.Extensions.Logging.Abstractions;

namespace Komnata.IntegrationTests;

/// <summary>Стартовая подготовка хранилища. Контейнеры не нужны — проверяется только логика повторов.</summary>
public sealed class StartupInitializationTests
{
    [Fact]
    public async Task StorageStartupCheck_IsRetriedWhileStorageIsUnavailable()
    {
        var calls = 0;
        Task Check(CancellationToken cancellationToken)
        {
            calls++;
            // Первые обращения попадают в перезапуск MinIO, четвёртое — уже в работающий сервер.
            return calls <= 3 ? Task.FromException(new StorageUnavailableException("Object Storage недоступен")) : Task.CompletedTask;
        }

        await AppInitialization.RetryWhileStorageUnavailableAsync(Check, NullLogger.Instance, attempts: 5, delay: TimeSpan.Zero, CancellationToken.None);

        Assert.Equal(4, calls);
    }

    [Fact]
    public async Task StorageStartupCheck_OtherErrorsAreNotRetried()
    {
        var calls = 0;
        Task Check(CancellationToken cancellationToken)
        {
            calls++;
            return Task.FromException(new InvalidOperationException("не ошибка хранилища"));
        }

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => AppInitialization.RetryWhileStorageUnavailableAsync(Check, NullLogger.Instance, attempts: 5, delay: TimeSpan.Zero, CancellationToken.None));

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task StorageStartupCheck_FailsAfterLastAttempt()
    {
        var calls = 0;
        Task Check(CancellationToken cancellationToken)
        {
            calls++;
            return Task.FromException(new StorageUnavailableException("Object Storage недоступен"));
        }

        await Assert.ThrowsAsync<StorageUnavailableException>(
            () => AppInitialization.RetryWhileStorageUnavailableAsync(Check, NullLogger.Instance, attempts: 3, delay: TimeSpan.Zero, CancellationToken.None));

        Assert.Equal(3, calls);
    }
}
