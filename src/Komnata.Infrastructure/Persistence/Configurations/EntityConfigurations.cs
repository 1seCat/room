using Komnata.Domain;
using Komnata.Domain.Entities;
using Komnata.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Komnata.Infrastructure.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users");
        builder.HasKey(user => user.Id);

        builder.Property(user => user.Login).HasMaxLength(Limits.LoginMaxLength).IsRequired();
        // После приведения к верхнему регистру строка может стать длиннее («ß» → «SS»), поэтому запас.
        builder.Property(user => user.LoginNormalized).HasMaxLength(Limits.LoginMaxLength * 3).IsRequired();
        builder.HasIndex(user => user.LoginNormalized).IsUnique();

        builder.Property(user => user.PasswordHash).IsRequired();
        builder.Property(user => user.DisplayName).HasMaxLength(Limits.DisplayNameMaxLength);
        builder.Property(user => user.TimeZoneId).HasMaxLength(Limits.TimeZoneIdMaxLength).IsRequired();
        builder.Property(user => user.IsActive).IsRequired();
    }
}

internal sealed class RoomConfiguration : IEntityTypeConfiguration<Room>
{
    public void Configure(EntityTypeBuilder<Room> builder)
    {
        builder.ToTable("rooms");
        builder.HasKey(room => room.Id);

        builder.Property(room => room.KeyHash).IsRequired();
        builder.HasIndex(room => room.KeyHash).IsUnique();
        builder.Property(room => room.Name).HasMaxLength(Limits.RoomNameMaxLength).IsRequired();

        // Комнату нельзя удалить «мимо» владельца: при удалении аккаунта владельца комната
        // удаляется явно, в той же транзакции.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(room => room.OwnerUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class RoomMemberConfiguration : IEntityTypeConfiguration<RoomMember>
{
    public void Configure(EntityTypeBuilder<RoomMember> builder)
    {
        builder.ToTable("room_members");
        builder.HasKey(member => new { member.RoomId, member.UserId });

        builder.Property(member => member.Role).HasConversion<string>().HasMaxLength(16).IsRequired();

        // Гарантия на уровне базы: один пользователь — не более одной комнаты.
        builder.HasIndex(member => member.UserId).IsUnique();
        builder.HasIndex(member => member.RoomId);

        // Удаление комнаты или аккаунта прекращает членство.
        builder.HasOne(member => member.Room)
            .WithMany(room => room.Members)
            .HasForeignKey(member => member.RoomId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(member => member.User)
            .WithOne(user => user.RoomMembership)
            .HasForeignKey<RoomMember>(member => member.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class BoardRecordConfiguration : IEntityTypeConfiguration<BoardRecord>
{
    public void Configure(EntityTypeBuilder<BoardRecord> builder)
    {
        builder.ToTable("board_records");
        builder.HasKey(record => record.Id);

        builder.Property(record => record.Type).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(record => record.Title).HasMaxLength(Limits.TitleMaxLength).IsRequired();
        builder.Property(record => record.Text).IsRequired();

        builder.HasIndex(record => record.UserId);
        builder.HasIndex(record => new { record.UserId, record.Type });

        // Доска принадлежит пользователю: удаление аккаунта удаляет его стикеры.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(record => record.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // Удаление стикера удаляет связи с изображениями.
        builder.HasMany(record => record.Images)
            .WithOne()
            .HasForeignKey(image => image.BoardRecordId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class BoardFavoriteConfiguration : IEntityTypeConfiguration<BoardFavorite>
{
    public void Configure(EntityTypeBuilder<BoardFavorite> builder)
    {
        builder.ToTable("board_favorites");
        builder.HasKey(favorite => new { favorite.UserId, favorite.BoardRecordId });

        builder.HasIndex(favorite => favorite.BoardRecordId);

        // Избранное исчезает вместе с пользователем или со стикером.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(favorite => favorite.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<BoardRecord>()
            .WithMany()
            .HasForeignKey(favorite => favorite.BoardRecordId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class BoardRecordImageConfiguration : IEntityTypeConfiguration<BoardRecordImage>
{
    public void Configure(EntityTypeBuilder<BoardRecordImage> builder)
    {
        builder.ToTable("board_record_images");
        builder.HasKey(image => image.Id);

        builder.HasIndex(image => image.BoardRecordId);
        // Один файл — не более чем в одной записи.
        builder.HasIndex(image => image.FileId).IsUnique();

        builder.HasOne<StoredFile>()
            .WithMany()
            .HasForeignKey(image => image.FileId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class CalendarRecordConfiguration : IEntityTypeConfiguration<CalendarRecord>
{
    public void Configure(EntityTypeBuilder<CalendarRecord> builder)
    {
        builder.ToTable("calendar_records");
        builder.HasKey(record => record.Id);

        builder.Property(record => record.TimeZoneId).HasMaxLength(Limits.TimeZoneIdMaxLength).IsRequired();
        builder.Property(record => record.Title).HasMaxLength(Limits.TitleMaxLength).IsRequired();
        builder.Property(record => record.Text).IsRequired();

        builder.HasIndex(record => new { record.UserId, record.DateTimeUtc });

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(record => record.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(record => record.Images)
            .WithOne()
            .HasForeignKey(image => image.CalendarRecordId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class CalendarRecordImageConfiguration : IEntityTypeConfiguration<CalendarRecordImage>
{
    public void Configure(EntityTypeBuilder<CalendarRecordImage> builder)
    {
        builder.ToTable("calendar_record_images");
        builder.HasKey(image => image.Id);

        builder.HasIndex(image => image.CalendarRecordId);
        builder.HasIndex(image => image.FileId).IsUnique();

        builder.HasOne<StoredFile>()
            .WithMany()
            .HasForeignKey(image => image.FileId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class StoredFileConfiguration : IEntityTypeConfiguration<StoredFile>
{
    public void Configure(EntityTypeBuilder<StoredFile> builder)
    {
        builder.ToTable("files");
        builder.HasKey(file => file.Id);

        builder.Property(file => file.StorageKey).IsRequired();
        builder.Property(file => file.OriginalName).HasMaxLength(Limits.MaxOriginalNameLength).IsRequired();
        builder.Property(file => file.ContentType).HasMaxLength(64).IsRequired();
        builder.Property(file => file.Status).HasConversion<string>().HasMaxLength(16).IsRequired();

        builder.HasIndex(file => file.OwnerUserId);
        builder.HasIndex(file => new { file.Status, file.CreatedAt });

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(file => file.OwnerUserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SessionConfiguration : IEntityTypeConfiguration<Session>
{
    public void Configure(EntityTypeBuilder<Session> builder)
    {
        builder.ToTable("sessions");
        builder.HasKey(session => session.Id);

        builder.Property(session => session.TokenHash).IsRequired();
        builder.HasIndex(session => session.TokenHash).IsUnique();
        builder.HasIndex(session => session.UserId);
        builder.HasIndex(session => session.ExpiresAt);

        // Удаление аккаунта удаляет все его сессии.
        builder.HasOne(session => session.User)
            .WithMany()
            .HasForeignKey(session => session.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PendingObjectDeletionConfiguration : IEntityTypeConfiguration<PendingObjectDeletion>
{
    public void Configure(EntityTypeBuilder<PendingObjectDeletion> builder)
    {
        builder.ToTable("pending_object_deletions");
        builder.HasKey(deletion => deletion.Id);

        builder.Property(deletion => deletion.StorageKey).IsRequired();
        builder.Property(deletion => deletion.LastError).HasMaxLength(1000);
        builder.HasIndex(deletion => deletion.CreatedAt);
    }
}
