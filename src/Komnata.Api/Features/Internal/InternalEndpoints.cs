using System.Security.Cryptography;
using System.Text;
using Komnata.Api.Common;
using Komnata.Api.Jobs;

namespace Komnata.Api.Features.Internal;

/// <summary>
/// Служебные операции. Доступ — по секрету в заголовке X-Internal-Key, а не по cookie,
/// поэтому CSRF-проверка на них не распространяется. Если секрет не задан, эндпоинты не регистрируются.
/// </summary>
internal static class InternalEndpoints
{
    public const string CleanupPath = "/api/internal/cleanup";

    public const string HeaderName = "X-Internal-Key";

    public static IEndpointRouteBuilder MapInternalEndpoints(this IEndpointRouteBuilder app, JobsOptions jobs)
    {
        if (string.IsNullOrWhiteSpace(jobs.InternalKey))
        {
            return app;
        }

        var expectedKey = Encoding.UTF8.GetBytes(jobs.InternalKey);
        app.MapPost(CleanupPath, async Task<IResult> (HttpContext httpContext, CleanupService cleanup, CancellationToken cancellationToken) =>
            {
                if (!httpContext.Request.Headers.TryGetValue(HeaderName, out var providedKey)
                    || !SecretEquals(providedKey.ToString(), expectedKey))
                {
                    // Наличие служебного эндпоинта не раскрываем.
                    return TypedResults.NotFound();
                }

                await cleanup.RunAsync(cancellationToken);
                return TypedResults.NoContent();
            })
            .AllowAnonymous()
            .ExcludeFromDescription();

        return app;
    }

    private static bool SecretEquals(string provided, byte[] expected)
    {
        var providedBytes = Encoding.UTF8.GetBytes(provided);
        return providedBytes.Length == expected.Length && CryptographicOperations.FixedTimeEquals(providedBytes, expected);
    }
}
