using Komnata.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Komnata.Api.OpenApi;

/// <summary>Описание API (OpenAPI 3) для Swagger UI и генерации клиентов.</summary>
internal static class ApiDocumentationSetup
{
    private const string CookieSchemeName = "cookieAuth";

    private const string CsrfHeaderName = "X-CSRF-Token";

    private static readonly HashSet<string> SafeMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        HttpMethod.Get.Method,
        HttpMethod.Head.Method,
        HttpMethod.Options.Method,
        HttpMethod.Trace.Method,
    };

    public static IServiceCollection AddApiDocumentation(this IServiceCollection services)
    {
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = "Komnata API";
                document.Info.Version = "v1";
                document.Info.Description =
                    "Веб-приложение «Комната»: визуальная доска со стикерами и личные календари закрытой группы пользователей. "
                    + "Аутентификация — по cookie сессии (HttpOnly, Secure, SameSite=Lax).";

                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes[CookieSchemeName] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.ApiKey,
                    In = ParameterLocation.Cookie,
                    Name = new AuthOptions().CookieName,
                    Description = "Сессия устанавливается автоматически после POST /api/auth/login или POST /api/auth/register.",
                };
                return Task.CompletedTask;
            });

            options.AddOperationTransformer((operation, context, _) =>
            {
                var metadata = context.Description.ActionDescriptor.EndpointMetadata;

                if (metadata.OfType<IAuthorizeData>().Any())
                {
                    operation.Security ??= [];
                    operation.Security.Add(new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference(CookieSchemeName, context.Document)] = [],
                    });
                }

                // Изменяющие запросы требуют CSRF-токен: показываем поле заголовка прямо в Swagger UI.
                var isSafe = metadata.OfType<IHttpMethodMetadata>()
                    .SelectMany(method => method.HttpMethods)
                    .All(SafeMethods.Contains);
                if (!isSafe)
                {
                    operation.Parameters ??= [];
                    operation.Parameters.Add(new OpenApiParameter
                    {
                        Name = CsrfHeaderName,
                        In = ParameterLocation.Header,
                        Required = true,
                        Description = "Токен из GET /api/auth/csrf-token (или из ответа GET /api/me).",
                        Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                    });
                }

                return Task.CompletedTask;
            });
        });

        return services;
    }
}
