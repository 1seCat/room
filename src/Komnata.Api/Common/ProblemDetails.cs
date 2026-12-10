using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using FluentValidation.Results;
using Komnata.Domain;
using Komnata.Infrastructure.Images;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace Komnata.Api.Common;

/// <summary>
/// Проверяет модель запроса зарегистрированным валидатором до входа в обработчик
/// и возвращает 400 с перечнем ошибок по полям (ключи в camelCase).
/// </summary>
public sealed class ValidationFilter<T>(IValidator<T> validator) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var model = context.Arguments.OfType<T>().FirstOrDefault();
        if (model is null)
        {
            return await next(context);
        }

        var result = await validator.ValidateAsync(model, context.HttpContext.RequestAborted);
        if (result.IsValid)
        {
            return await next(context);
        }

        return TypedResults.ValidationProblem(ProblemDetailsFactory.ToErrorDictionary(result));
    }
}

/// <summary>Создаёт ответы об ошибках в едином формате ProblemDetails (RFC 9457).</summary>
public static class ProblemDetailsFactory
{
    public static IDictionary<string, string[]> ToErrorDictionary(ValidationResult result)
    {
        return result.Errors
            .GroupBy(error => JsonNamingPolicy.CamelCase.ConvertName(error.PropertyName))
            .ToDictionary(
                group => group.Key,
                group => group.Select(error => error.ErrorMessage).Distinct().ToArray(),
                StringComparer.Ordinal);
    }

    public static ProblemDetails Validation(IReadOnlyDictionary<string, string[]> errors)
    {
        var camelCaseErrors = errors.ToDictionary(
            pair => JsonNamingPolicy.CamelCase.ConvertName(pair.Key),
            pair => pair.Value,
            StringComparer.Ordinal);
        return new ValidationProblemDetails(camelCaseErrors)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Переданные данные не прошли проверку",
            Extensions = { ["code"] = "validation_error" },
        };
    }

    public static ProblemDetails Error(int statusCode, string code, string title, string? detail = null)
    {
        return new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Extensions = { ["code"] = code },
        };
    }
}

/// <summary>
/// Превращает исключения в ответы ProblemDetails: ошибки предметной области — с их статусом,
/// непредвиденные — в 500 без раскрытия деталей (подробности только в логе).
/// </summary>
internal sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<GlobalExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // Клиент оборвал запрос — отвечать уже некому.
        if (exception is OperationCanceledException
            && (httpContext.RequestAborted.IsCancellationRequested || cancellationToken.IsCancellationRequested))
        {
            return true;
        }

        if (exception is DbUpdateConcurrencyException concurrency)
        {
            // Указываем, какая именно сущность не обновилась: без этого такую ошибку почти невозможно диагностировать.
            logger.LogError(
                "Конфликт конкурентности при записи: {Entries}",
                string.Join("; ", concurrency.Entries.Select(entry => $"{entry.Metadata.Name} ({entry.State})")));
        }

        var problem = Map(exception);
        var status = problem.Status ?? StatusCodes.Status500InternalServerError;
        if (status >= StatusCodes.Status500InternalServerError)
        {
            logger.LogError(exception, "Необработанная ошибка при {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        }
        else
        {
            logger.LogWarning("Запрос {Method} {Path} отклонён: {Status} {Title} ({ExceptionType})",
                httpContext.Request.Method, httpContext.Request.Path, status, problem.Title, exception.GetType().Name);
        }

        httpContext.Response.StatusCode = status;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = problem,
        });
    }

    private static ProblemDetails Map(Exception exception)
    {
        return exception switch
        {
            NotFoundException notFound => ProblemDetailsFactory.Error(
                StatusCodes.Status404NotFound, "not_found", "Объект не найден", notFound.Message),
            ForbiddenException forbidden => ProblemDetailsFactory.Error(
                StatusCodes.Status403Forbidden, "forbidden", "Недостаточно прав", forbidden.Message),
            UnauthorizedException unauthorized => ProblemDetailsFactory.Error(
                StatusCodes.Status401Unauthorized, "unauthorized", "Требуется вход в аккаунт", unauthorized.Message),
            ConflictException conflict => ProblemDetailsFactory.Error(
                StatusCodes.Status409Conflict, conflict.Code ?? "conflict", "Конфликт с текущим состоянием данных", conflict.Message),
            InvalidInputException invalidInput => ProblemDetailsFactory.Validation(invalidInput.Errors),
            PayloadTooLargeException tooLarge => ProblemDetailsFactory.Error(
                StatusCodes.Status413PayloadTooLarge, tooLarge.Code, "Превышен допустимый размер", tooLarge.Message),
            StorageUnavailableException => ProblemDetailsFactory.Error(
                StatusCodes.Status503ServiceUnavailable, "storage_unavailable", "Хранилище файлов временно недоступно", "Повторите попытку позже."),
            InvalidImageException invalidImage => ProblemDetailsFactory.Error(
                StatusCodes.Status400BadRequest, "invalid_image", "Файл не прошёл проверку", invalidImage.Message),
            AntiforgeryValidationException => ProblemDetailsFactory.Error(
                StatusCodes.Status400BadRequest, "csrf_token_invalid", "Недействительный CSRF-токен",
                "Запрос отклонён. Получите новый токен (GET /api/auth/csrf-token) и повторите запрос."),
            BadHttpRequestException badRequest => ProblemDetailsFactory.Error(
                badRequest.StatusCode is >= 400 and < 500 ? badRequest.StatusCode : StatusCodes.Status400BadRequest,
                "bad_request", "Некорректный запрос", "Проверьте формат и размер запроса."),
            DbUpdateException { InnerException: PostgresException postgres }
                when postgres.SqlState is PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation =>
                ProblemDetailsFactory.Error(
                    StatusCodes.Status409Conflict, "conflict", "Конфликт с текущим состоянием данных",
                    "Данные уже изменились. Обновите страницу и повторите попытку."),
            _ => ProblemDetailsFactory.Error(
                StatusCodes.Status500InternalServerError, "internal_error", "Внутренняя ошибка сервера",
                "Повторите попытку позже или обратитесь к администратору."),
        };
    }
}
