using Microsoft.AspNetCore.Antiforgery;

namespace Komnata.Api.Middleware;

/// <summary>
/// Защита от CSRF для всего API: каждый запрос, изменяющий данные (не GET/HEAD/OPTIONS/TRACE)
/// под <c>/api</c>, обязан содержать валидный antiforgery-токен в заголовке.
/// Правило действует для всех эндпоинтов автоматически — новый эндпоинт нельзя забыть защитить.
/// Исключение — <c>/api/internal/*</c>, которые проверяются собственным секретом, а не cookie.
/// </summary>
public sealed class CsrfProtectionMiddleware(RequestDelegate next)
{
    private static readonly HashSet<string> SafeMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        HttpMethod.Get.Method,
        HttpMethod.Head.Method,
        HttpMethod.Options.Method,
        HttpMethod.Trace.Method,
    };

    public async Task InvokeAsync(HttpContext context, IAntiforgery antiforgery)
    {
        var path = context.Request.Path;
        if (path.StartsWithSegments("/api")
            && !path.StartsWithSegments("/api/internal")
            && !SafeMethods.Contains(context.Request.Method))
        {
            await antiforgery.ValidateRequestAsync(context);
        }

        await next(context);
    }
}

/// <summary>Заголовки безопасности и запрет кэширования персональных ответов API.</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(
            () =>
            {
                var headers = context.Response.Headers;
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY";
                headers["Referrer-Policy"] = "no-referrer";

                // Ответы API персональны (а ключ комнаты показывается один раз) — кэшировать их нельзя.
                // Файлы изображений управляют кэшированием самостоятельно.
                var path = context.Request.Path;
                if (path.StartsWithSegments("/api") && !path.StartsWithSegments("/api/files") && !headers.ContainsKey("Cache-Control"))
                {
                    headers.CacheControl = "no-store";
                }

                return Task.CompletedTask;
            });

        await next(context);
    }
}
