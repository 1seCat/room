using Microsoft.Extensions.Options;

namespace Komnata.Api.Auth;

/// <summary>Параметры сессии и cookie.</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>Целевой срок сессии в днях; продлевается при активности.</summary>
    public int SessionLifetimeDays { get; set; } = 30;

    public string CookieName { get; set; } = "komnata_session";

    /// <summary>
    /// По умолчанию cookie помечается атрибутом Secure. Значение <c>false</c> имеет смысл
    /// только для локальной разработки по HTTP (например, открытие с телефона по IP локальной сети)
    /// и игнорируется вне окружения Development.
    /// </summary>
    public bool SecureCookies { get; set; } = true;
}

/// <summary>Устанавливает и удаляет cookie сессии (HttpOnly, Secure, SameSite=Lax).</summary>
public sealed class AuthCookies(IOptions<AuthOptions> options, IHostEnvironment environment)
{
    public string Name => options.Value.CookieName;

    private bool Secure => options.Value.SecureCookies || !environment.IsDevelopment();

    public void Write(HttpContext httpContext, string token, DateTimeOffset expires)
    {
        httpContext.Response.Cookies.Append(Name, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = Secure,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            IsEssential = true,
            Expires = expires,
        });
    }

    public void Delete(HttpContext httpContext)
    {
        httpContext.Response.Cookies.Delete(Name, new CookieOptions
        {
            HttpOnly = true,
            Secure = Secure,
            SameSite = SameSiteMode.Lax,
            Path = "/",
        });
    }
}
