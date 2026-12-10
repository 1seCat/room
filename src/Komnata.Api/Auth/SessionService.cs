using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Komnata.Domain.Entities;
using Komnata.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Komnata.Api.Auth;

public static class SessionTokens
{
    private const int TokenBytes = 32;

    /// <summary>Случайный токен на 256 бит (base64url) — то, что попадает в cookie.</summary>
    public static string Generate() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));

    /// <summary>Хеш токена — то, что хранится в базе.</summary>
    public static byte[] Hash(string token) => SHA256.HashData(Encoding.ASCII.GetBytes(token));
}

public sealed record IssuedSession(Guid Id, string Token, DateTime ExpiresAt);

/// <summary>Создание и завершение серверных сессий.</summary>
public sealed class SessionService(AppDbContext db, TimeProvider clock, IOptions<AuthOptions> options)
{
    public TimeSpan Lifetime => TimeSpan.FromDays(options.Value.SessionLifetimeDays);

    /// <summary>Добавляет новую сессию в контекст; вызывающий код сохраняет изменения.</summary>
    public IssuedSession Issue(Guid userId)
    {
        var token = SessionTokens.Generate();
        var now = clock.GetUtcNow().UtcDateTime;
        var session = new Session
        {
            Id = Guid.CreateVersion7(),
            TokenHash = SessionTokens.Hash(token),
            UserId = userId,
            CreatedAt = now,
            ExpiresAt = now.Add(Lifetime),
        };
        db.Sessions.Add(session);
        return new IssuedSession(session.Id, token, session.ExpiresAt);
    }

    public Task RevokeAsync(Guid sessionId, Guid userId, DateTime now)
    {
        return db.Sessions
            .Where(session => session.Id == sessionId && session.UserId == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(session => session.RevokedAt, now));
    }

    /// <summary>Завершает все сессии пользователя, кроме текущей (после смены пароля).</summary>
    public Task RevokeAllExceptAsync(Guid userId, Guid keepSessionId, DateTime now)
    {
        return db.Sessions
            .Where(session => session.UserId == userId && session.Id != keepSessionId && session.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(session => session.RevokedAt, now));
    }
}
