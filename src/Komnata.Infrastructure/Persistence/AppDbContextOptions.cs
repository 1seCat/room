using Microsoft.EntityFrameworkCore;

namespace Komnata.Infrastructure.Persistence;

/// <summary>Единая настройка параметров контекста — для приложения и для инструментов времени разработки (dotnet ef).</summary>
public static class AppDbContextOptions
{
    public static DbContextOptions<AppDbContext> Build(string connectionString)
    {
        return new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .UseSnakeCaseNamingConvention()
            .Options;
    }
}
