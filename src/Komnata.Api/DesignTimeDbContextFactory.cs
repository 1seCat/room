using Komnata.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Design;

namespace Komnata.Api;

/// <summary>
/// Создаёт контекст для инструментов EF Core времени разработки (dotnet ef migrations add).
/// Подключение к базе при этом не требуется.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        return new AppDbContext(AppDbContextOptions.Build("Host=localhost;Database=komnata;Username=komnata;Password=komnata"));
    }
}
