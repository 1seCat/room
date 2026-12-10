using Komnata.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Komnata.Infrastructure.Persistence;

/// <summary>
/// Контекст базы данных PostgreSQL. Имена таблиц и столбцов — в snake_case
/// (см. <c>UseSnakeCaseNamingConvention</c>), правила удаления заданы в конфигурациях сущностей.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public const string TimeStampWithTimeZone = "timestamp with time zone";

    public DbSet<User> Users => Set<User>();

    public DbSet<Room> Rooms => Set<Room>();

    public DbSet<RoomMember> RoomMembers => Set<RoomMember>();

    public DbSet<BoardRecord> BoardRecords => Set<BoardRecord>();

    public DbSet<BoardFavorite> BoardFavorites => Set<BoardFavorite>();

    public DbSet<BoardRecordImage> BoardRecordImages => Set<BoardRecordImage>();

    public DbSet<CalendarRecord> CalendarRecords => Set<CalendarRecord>();

    public DbSet<CalendarRecordImage> CalendarRecordImages => Set<CalendarRecordImage>();

    public DbSet<StoredFile> Files => Set<StoredFile>();

    public DbSet<Session> Sessions => Set<Session>();

    public DbSet<PendingObjectDeletion> PendingObjectDeletions => Set<PendingObjectDeletion>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Все моменты времени хранятся как timestamptz: PostgreSQL приводит их к UTC.
        configurationBuilder.Properties<DateTime>().HaveColumnType(TimeStampWithTimeZone);
        configurationBuilder.Properties<DateTime?>().HaveColumnType(TimeStampWithTimeZone);
    }
}
