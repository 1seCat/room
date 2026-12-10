using System.Security.Claims;
using System.Text.Encodings.Web;
using Komnata.Domain;
using Komnata.Domain.Entities;
using Komnata.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Komnata.Api.Auth;

public sealed class KomnataAuthOptions : AuthenticationSchemeOptions;

/// <summary>Текущий пользователь запроса: заполняется из утверждений, которые сервер получает при каждом запросе.</summary>
public sealed record CurrentUser(Guid Id, string Login, Guid SessionId, Guid? RoomId, RoomRole? Role)
{
    public bool IsOwnerOfCurrentRoom => Role == RoomRole.Owner;

    public static CurrentUser From(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true)
        {
            throw new UnauthorizedException();
        }

        return new CurrentUser(
            Id: Parse(principal, KomnataAuthHandler.UserIdClaimType),
            Login: principal.FindFirstValue(KomnataAuthHandler.LoginClaimType) ?? string.Empty,
            SessionId: Parse(principal, KomnataAuthHandler.SessionClaimType),
            RoomId: TryParse(principal, KomnataAuthHandler.RoomClaimType),
            Role: Enum.TryParse<RoomRole>(principal.FindFirstValue(KomnataAuthHandler.RoomRoleClaimType), out var role) ? role : null);
    }

    private static Guid Parse(ClaimsPrincipal principal, string claimType)
    {
        return TryParse(principal, claimType) ?? throw new UnauthorizedException();
    }

    private static Guid? TryParse(ClaimsPrincipal principal, string claimType)
    {
        return Guid.TryParse(principal.FindFirstValue(claimType), out var value) ? value : null;
    }
}

/// <summary>
/// Аутентификация по cookie сессии. При каждом запросе сессия проверяется по базе:
/// вышедшая, истёкшая, отозванная сессия и заблокированный аккаунт перестают действовать
/// с первого же следующего запроса. Членство в комнате тоже берётся из базы на каждом запросе,
/// поэтому после выхода из комнаты или передачи прав доступ меняется сразу.
/// </summary>
public sealed class KomnataAuthHandler(
    IOptionsMonitor<KomnataAuthOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    AppDbContext db,
    TimeProvider clock,
    AuthCookies cookies,
    SessionService sessions)
    : AuthenticationHandler<KomnataAuthOptions>(options, logger, encoder)
{
    public const string SchemeName = "Komnata.Cookies";

    public const string UserIdClaimType = ClaimTypes.NameIdentifier;

    public const string LoginClaimType = ClaimTypes.Name;

    public const string SessionClaimType = "komnata:session";

    public const string RoomClaimType = "komnata:room";

    public const string RoomRoleClaimType = "komnata:room_role";

    private sealed record SessionSnapshot(
        Guid Id,
        Guid UserId,
        DateTime ExpiresAt,
        DateTime? RevokedAt,
        bool IsActive,
        string Login,
        Guid? RoomId,
        RoomRole? Role);

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Cookies.TryGetValue(cookies.Name, out var token)
            || string.IsNullOrWhiteSpace(token)
            || token.Length > 128)
        {
            return AuthenticateResult.NoResult();
        }

        var tokenHash = SessionTokens.Hash(token);
        var now = clock.GetUtcNow().UtcDateTime;

        var session = await db.Sessions
            .AsNoTracking()
            .Where(candidate => candidate.TokenHash == tokenHash)
            .Select(candidate => new SessionSnapshot(
                candidate.Id,
                candidate.UserId,
                candidate.ExpiresAt,
                candidate.RevokedAt,
                candidate.User.IsActive,
                candidate.User.Login,
                candidate.User.RoomMembership != null ? candidate.User.RoomMembership!.RoomId : null,
                candidate.User.RoomMembership != null ? (RoomRole?)candidate.User.RoomMembership!.Role : null))
            .FirstOrDefaultAsync(Context.RequestAborted);

        if (session is null
            || !session.IsActive
            || session.RevokedAt is not null
            || session.ExpiresAt <= now)
        {
            return AuthenticateResult.NoResult();
        }

        // Скользящий срок: сессия продлевается, когда прошла половина срока жизни.
        if (session.ExpiresAt - now < sessions.Lifetime / 2)
        {
            var expiresAt = now.Add(sessions.Lifetime);
            await db.Sessions
                .Where(candidate => candidate.Id == session.Id && candidate.RevokedAt == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(candidate => candidate.ExpiresAt, expiresAt), Context.RequestAborted);
            cookies.Write(Context, token, new DateTimeOffset(expiresAt, TimeSpan.Zero));
        }

        var claims = new List<Claim>
        {
            new System.Security.Claims.Claim(UserIdClaimType, session.UserId.ToString("D")),
            new System.Security.Claims.Claim(LoginClaimType, session.Login),
            new System.Security.Claims.Claim(SessionClaimType, session.Id.ToString("D")),
        };
        if (session.RoomId is { } roomId)
        {
            claims.Add(new System.Security.Claims.Claim(RoomClaimType, roomId.ToString("D")));
        }

        if (session.Role is { } role)
        {
            claims.Add(new System.Security.Claims.Claim(RoomRoleClaimType, role.ToString()));
        }

        var identity = new ClaimsIdentity(claims, SchemeName, LoginClaimType, ClaimTypes.Role);
        return AuthenticateResult.Success(new AuthenticationTicket(new System.Security.Claims.ClaimsPrincipal(identity), properties: null, SchemeName));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        // Истёкшую или отозванную сессию убираем из браузера.
        if (Request.Cookies.ContainsKey(cookies.Name))
        {
            cookies.Delete(Context);
        }

        await WriteProblemAsync(
            StatusCodes.Status401Unauthorized,
            "unauthorized",
            "Требуется вход в аккаунт",
            "Сессия отсутствует, истекла или была завершена. Выполните вход снова.");
    }

    protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        await WriteProblemAsync(
            StatusCodes.Status403Forbidden,
            "forbidden",
            "Недостаточно прав",
            "У вашего аккаунта нет прав на это действие.");
    }

    private async Task WriteProblemAsync(int statusCode, string code, string title, string detail)
    {
        Response.StatusCode = statusCode;
        if (Response.HasStarted)
        {
            return;
        }

        await Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Extensions = { ["code"] = code },
        }, CancellationToken.None);
    }
}
