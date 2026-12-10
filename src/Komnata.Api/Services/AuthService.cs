using Komnata.Api.Auth;
using Komnata.Api.Features.Auth;
using Komnata.Domain;
using Komnata.Domain.Entities;
using Komnata.Infrastructure.Persistence;
using Komnata.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Komnata.Api.Services;

public sealed record AuthResult(IssuedSession Session, User User, Room? Room, RoomRole Role, string? RoomKey);

/// <summary>Регистрация, вход и смена пароля.</summary>
public sealed class AuthService(
    AppDbContext db,
    IPasswordHasher passwordHasher,
    IPasswordBreachChecker passwordBreachChecker,
    SessionService sessions,
    TimeProvider clock)
{
    public const string InvalidRoomKeyMessage = "Неверный ключ комнаты. Проверьте ключ и повторите попытку.";
    public const string InvalidCredentialsMessage = "Неверный логин или пароль.";
    public const string DefaultRoomName = "Комната";

    public async Task<AuthResult> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        await EnsureAcceptablePasswordAsync(request.Password, cancellationToken);

        var now = clock.GetUtcNow().UtcDateTime;
        var login = LoginRules.Normalize(request.Login);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        Room? room = null;
        var role = RoomRole.Member;
        var roomKey = (string?)null;

        if (request.Scenario == RegistrationScenario.Join)
        {
            // Неверный ключ не должен приводить к созданию аккаунта: комната проверяется до создания пользователя.
            room = await FindRoomByKeyAsync(request.RoomKey!, cancellationToken)
                ?? throw new InvalidInputException("roomKey", InvalidRoomKeyMessage);
            role = RoomRole.Member;
        }

        var user = new User
        {
            Id = Guid.CreateVersion7(),
            Login = login,
            LoginNormalized = LoginRules.NormalizeForComparison(login),
            PasswordHash = passwordHasher.Hash(request.Password),
            DisplayName = NormalizeDisplayName(request.DisplayName),
            TimeZoneId = request.TimeZoneId ?? TimeZoneInfo.Utc.Id,
            CreatedAt = now,
            IsActive = true,
        };
        db.Users.Add(user);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Два одновременных запроса с одним логином: база гарантирует уникальность без учёта регистра.
            throw new ConflictException("Такой логин уже занят.", "login_taken");
        }

        if (request.Scenario == RegistrationScenario.Create)
        {
            roomKey = RoomKey.Format(RoomKey.Generate());
            room = new Room
            {
                Id = Guid.CreateVersion7(),
                KeyHash = RoomKey.Hash(RoomKey.Normalize(roomKey)),
                OwnerUserId = user.Id,
                Name = NormalizeRoomName(request.RoomName),
                CreatedAt = now,
            };
            role = RoomRole.Owner;
            db.Rooms.Add(room);
        }

        db.RoomMembers.Add(new RoomMember
        {
            RoomId = room!.Id,
            UserId = user.Id,
            Role = role,
            JoinedAt = now,
        });
        var session = sessions.Issue(user.Id);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new AuthResult(session, user, room, role, roomKey);
    }

    public async Task<AuthResult> LoginAsync(string login, string password, CancellationToken cancellationToken)
    {
        var loginNormalized = LoginRules.NormalizeForComparison(login);
        var user = await db.Users.SingleOrDefaultAsync(candidate => candidate.LoginNormalized == loginNormalized, cancellationToken);

        // Для несуществующего логина выполняем такую же дорогую проверку хеша,
        // чтобы по времени ответа нельзя было понять, существует ли логин.
        var activeUser = user is { IsActive: true } ? user : null;
        var verified = passwordHasher.Verify(password, activeUser?.PasswordHash ?? passwordHasher.DummyHash);
        if (activeUser is null || !verified)
        {
            throw new UnauthorizedException(InvalidCredentialsMessage);
        }

        var membership = await db.RoomMembers
            .AsNoTracking()
            .Include(member => member.Room)
            .SingleOrDefaultAsync(member => member.UserId == activeUser.Id, cancellationToken);
        var session = sessions.Issue(activeUser.Id);
        await db.SaveChangesAsync(cancellationToken);

        return new AuthResult(session, activeUser, membership?.Room, membership?.Role ?? RoomRole.Member, null);
    }

    public async Task ChangePasswordAsync(
        Guid userId,
        Guid currentSessionId,
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.SingleAsync(candidate => candidate.Id == userId, cancellationToken);
        if (!passwordHasher.Verify(currentPassword, user.PasswordHash))
        {
            throw new InvalidInputException("currentPassword", "Неверный текущий пароль.");
        }

        if (passwordHasher.Verify(newPassword, user.PasswordHash))
        {
            throw new InvalidInputException("newPassword", "Новый пароль должен отличаться от текущего.");
        }

        await EnsureAcceptablePasswordAsync(newPassword, cancellationToken);

        user.PasswordHash = passwordHasher.Hash(newPassword);
        await db.SaveChangesAsync(cancellationToken);

        // После смены пароля остальные сессии завершаются; текущая продолжает работать.
        await sessions.RevokeAllExceptAsync(userId, currentSessionId, clock.GetUtcNow().UtcDateTime);
    }

    private async Task EnsureAcceptablePasswordAsync(string password, CancellationToken cancellationToken)
    {
        if (PasswordRules.IsTrivial(password))
        {
            throw new InvalidInputException("password", "Пароль слишком простой: повторяющиеся символы, идущие подряд цифры или клавиатурная последовательность.");
        }

        var rejection = await passwordBreachChecker.CheckAsync(password, cancellationToken);
        if (rejection is not null)
        {
            throw new InvalidInputException("password", rejection.Reason);
        }
    }

    private async Task<Room?> FindRoomByKeyAsync(string rawKey, CancellationToken cancellationToken)
    {
        var normalized = RoomKey.Normalize(rawKey);
        if (!RoomKey.IsValid(normalized))
        {
            return null;
        }

        var keyHash = RoomKey.Hash(normalized);
        var room = await db.Rooms.SingleOrDefaultAsync(candidate => candidate.KeyHash == keyHash, cancellationToken);
        if (room is null)
        {
            return null;
        }

        // Блокируем комнату до конца транзакции, чтобы её не удалили параллельным запросом.
        return await db.LockRoomAsync(room.Id, cancellationToken);
    }

    private static string? NormalizeDisplayName(string? displayName)
    {
        var trimmed = displayName?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static string NormalizeRoomName(string? name)
    {
        var trimmed = name?.Trim();
        return string.IsNullOrEmpty(trimmed) ? DefaultRoomName : trimmed;
    }
}
