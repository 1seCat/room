using FluentValidation;
using Komnata.Api.Auth;
using Komnata.Api.Common;
using Komnata.Api.Services;
using Komnata.Domain;
using Komnata.Infrastructure.Persistence;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Komnata.Api.Features.Auth;

/// <summary>Сценарий регистрации: создать новую комнату или подключиться к существующей по ключу.</summary>
public enum RegistrationScenario
{
    Create,
    Join,
}

public sealed record RegisterRequest(
    string Login,
    string Password,
    string PasswordConfirmation,
    RegistrationScenario Scenario,
    string? DisplayName = null,
    string? TimeZoneId = null,
    string? RoomName = null,
    string? RoomKey = null);

public sealed record LoginRequest(string Login, string Password);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword, string PasswordConfirmation);

public sealed record DeleteAccountRequest(string Password);

/// <summary>Токен, который нужно передавать в заголовке при изменяющих запросах.</summary>
public sealed record CsrfTokenResponse(string RequestToken, string HeaderName);

public sealed record AuthResponse(UserDto User, RoomDto? Room, string? RoomKey, long StorageUsedBytes, long StorageLimitBytes);

internal sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(request => request.Login)
            .NotEmpty().WithMessage("Введите логин.")
            .Must(login => login is not null && login.Trim().Length is >= Limits.LoginMinLength and <= Limits.LoginMaxLength)
            .WithMessage($"Логин — от {Limits.LoginMinLength} до {Limits.LoginMaxLength} символов.")
            .Must(login => LoginRules.IsValid(login))
            .WithMessage("Логин может содержать только буквы, цифры и символы «_», «-», «.».");

        RuleFor(request => request.Password)
            .NotEmpty().WithMessage("Введите пароль.")
            .Must(password => PasswordRules.IsValidLength(password))
            .WithMessage($"Пароль — от {Limits.PasswordMinLength} до {Limits.PasswordMaxLength} символов.");

        // Подтверждение пароля проверяется на сервере, а не только в интерфейсе.
        RuleFor(request => request.PasswordConfirmation)
            .Equal(request => request.Password).WithMessage("Пароли не совпадают.");

        RuleFor(request => request.DisplayName)
            .Must(name => name is null || name.Trim().Length <= Limits.DisplayNameMaxLength)
            .WithMessage($"Отображаемое имя — не более {Limits.DisplayNameMaxLength} символов.");

        RuleFor(request => request.TimeZoneId)
            .Must(timeZoneId => timeZoneId is null || CalendarTime.TryResolveZone(timeZoneId, out _))
            .WithMessage("Неизвестный часовой пояс. Укажите идентификатор IANA, например Europe/Moscow.");

        RuleFor(request => request.RoomName)
            .Must(name => name is null || name.Trim().Length <= Limits.RoomNameMaxLength)
            .WithMessage($"Название комнаты — не более {Limits.RoomNameMaxLength} символов.");

        RuleFor(request => request.RoomKey)
            .NotEmpty().WithMessage("Введите ключ комнаты.")
            .When(request => request.Scenario == RegistrationScenario.Join);

        RuleFor(request => request.RoomKey)
            .Must(roomKey => RoomKey.IsValid(RoomKey.Normalize(roomKey!)))
            .WithMessage("Ключ комнаты должен содержать от 6 до 32 символов.")
            .When(request => request.Scenario == RegistrationScenario.Join && !string.IsNullOrEmpty(request.RoomKey));
    }
}

internal sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(request => request.Login).NotEmpty().WithMessage("Введите логин.");
        RuleFor(request => request.Password).NotEmpty().WithMessage("Введите пароль.");
    }
}

internal sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(request => request.CurrentPassword).NotEmpty().WithMessage("Введите текущий пароль.");

        RuleFor(request => request.NewPassword)
            .NotEmpty().WithMessage("Введите новый пароль.")
            .Must(password => PasswordRules.IsValidLength(password))
            .WithMessage($"Пароль — от {Limits.PasswordMinLength} до {Limits.PasswordMaxLength} символов.");

        RuleFor(request => request.PasswordConfirmation)
            .Equal(request => request.NewPassword).WithMessage("Пароли не совпадают.");
    }
}

internal static class AuthEndpoints
{
    public const string CsrfHeaderName = "X-CSRF-Token";

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("Аутентификация");

        group.MapGet("/csrf-token", GetCsrfToken)
            .AllowAnonymous()
            .WithSummary("CSRF-токен для изменяющих запросов")
            .WithDescription(
                "Возвращает токен и запоминает его в cookie. Передавайте значение в заголовке X-CSRF-Token " +
                "во всех запросах, кроме GET. Токен привязан к текущему пользователю: после входа, регистрации и выхода получите его заново.");

        group.MapPost("/register", Register)
            .AllowAnonymous()
            .RequireRateLimiting(ApiServiceCollectionExtensions.AuthRateLimitPolicy)
            .AddEndpointFilter<ValidationFilter<RegisterRequest>>()
            .WithSummary("Регистрация: сразу создать комнату или подключиться по ключу")
            .Produces<AuthResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/login", Login)
            .AllowAnonymous()
            .RequireRateLimiting(ApiServiceCollectionExtensions.AuthRateLimitPolicy)
            .AddEndpointFilter<ValidationFilter<LoginRequest>>()
            .WithSummary("Вход по логину и паролю")
            .Produces<AuthResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapPost("/logout", Logout)
            .WithSummary("Выход: завершает текущую сессию")
            .Produces(StatusCodes.Status204NoContent);

        group.MapPost("/change-password", ChangePassword)
            .AddEndpointFilter<ValidationFilter<ChangePasswordRequest>>()
            .WithSummary("Смена пароля: остальные сессии пользователя завершаются")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem();

        return app;
    }

    private static IResult GetCsrfToken(HttpContext httpContext, IAntiforgery antiforgery)
    {
        var tokens = antiforgery.GetAndStoreTokens(httpContext);
        return TypedResults.Ok(new CsrfTokenResponse(tokens.RequestToken!, CsrfHeaderName));
    }

    private static async Task<IResult> Register(
        RegisterRequest request,
        AuthService auth,
        AuthCookies cookies,
        AppDbContext db,
        IAuditLog audit,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var result = await auth.RegisterAsync(request, cancellationToken);
        audit.Write("user.registered", result.User.Id, result.Room?.Id, new { scenario = request.Scenario.ToString() });
        audit.Write("auth.login", result.User.Id, details: new { via = "registration" });

        // Ключ комнаты показывается один раз — только в этом ответе.
        cookies.Write(httpContext, result.Session.Token, new DateTimeOffset(result.Session.ExpiresAt, TimeSpan.Zero));
        var room = await RoomQueries.GetCurrentAsync(db, result.User.Id, cancellationToken);
        return TypedResults.Created("/api/me", new AuthResponse(
            result.User.ToDto(),
            room,
            result.RoomKey,
            StorageUsedBytes: 0,
            StorageLimitBytes: Limits.MaxUserStorageBytes));
    }

    private static async Task<IResult> Login(
        LoginRequest request,
        AuthService auth,
        AuthCookies cookies,
        AppDbContext db,
        IAuditLog audit,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        AuthResult result;
        try
        {
            result = await auth.LoginAsync(request.Login, request.Password, cancellationToken);
        }
        catch (UnauthorizedException)
        {
            // В лог — только попытка входа, без пароля.
            audit.Write("auth.login_failed", details: new { login = LoginRules.Normalize(request.Login) });
            throw;
        }

        audit.Write("auth.login", result.User.Id);
        cookies.Write(httpContext, result.Session.Token, new DateTimeOffset(result.Session.ExpiresAt, TimeSpan.Zero));

        var room = await RoomQueries.GetCurrentAsync(db, result.User.Id, cancellationToken);
        var used = await RoomQueries.GetStorageUsedAsync(db, result.User.Id, cancellationToken);
        return TypedResults.Ok(new AuthResponse(result.User.ToDto(), room, null, used, Limits.MaxUserStorageBytes));
    }

    private static async Task<IResult> Logout(
        CurrentUser user,
        SessionService sessions,
        AuthCookies cookies,
        IAuditLog audit,
        TimeProvider clock,
        HttpContext httpContext)
    {
        await sessions.RevokeAsync(user.SessionId, user.Id, clock.GetUtcNow().UtcDateTime);
        audit.Write("auth.logout", user.Id);
        cookies.Delete(httpContext);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> ChangePassword(
        ChangePasswordRequest request,
        CurrentUser user,
        AuthService auth,
        IAuditLog audit,
        CancellationToken cancellationToken)
    {
        await auth.ChangePasswordAsync(
            user.Id, user.SessionId, request.CurrentPassword, request.NewPassword, cancellationToken);
        audit.Write("user.password_changed", user.Id, details: new { otherSessionsRevoked = true });
        return TypedResults.NoContent();
    }
}

/// <summary>Правила проверки для общих полей форм.</summary>
internal static class CommonValidationRules
{
    public static IRuleBuilderOptions<T, string> TitleRules<T>(this IRuleBuilder<T, string> rule)
    {
        return rule
            .Must(title => !string.IsNullOrWhiteSpace(title)).WithMessage("Введите заголовок.")
            .MaximumLength(Limits.TitleMaxLength).WithMessage($"Заголовок — не более {Limits.TitleMaxLength} символов.");
    }

    public static IRuleBuilderOptions<T, string> TextRules<T>(this IRuleBuilder<T, string> rule)
    {
        return rule
            .NotNull().WithMessage("Текст должен быть строкой (допускается пустая).")
            .MaximumLength(Limits.TextMaxLength).WithMessage($"Текст — не более {Limits.TextMaxLength} символов.");
    }

    public static IRuleBuilderOptions<T, IReadOnlyList<Guid>?> ImageListRules<T>(this IRuleBuilder<T, IReadOnlyList<Guid>?> rule)
    {
        return rule
            .Must(files => files is null || files.Count <= Limits.MaxImagesPerRecord)
            .WithMessage($"К одной записи можно прикрепить не более {Limits.MaxImagesPerRecord} изображений.")
            .Must(files => files is null || files.All(fileId => fileId != Guid.Empty))
            .WithMessage("Список изображений содержит пустой идентификатор файла.");
    }
}
