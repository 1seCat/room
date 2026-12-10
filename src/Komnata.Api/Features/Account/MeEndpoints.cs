using FluentValidation;
using Komnata.Api.Auth;
using Komnata.Api.Common;
using Komnata.Api.Features.Auth;
using Komnata.Api.Jobs;
using Komnata.Api.Services;
using Komnata.Domain;
using Komnata.Infrastructure.Persistence;
using Komnata.Infrastructure.Security;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Komnata.Api.Features.Account;

public sealed record MeResponse(
    UserDto User,
    RoomDto? Room,
    long StorageUsedBytes,
    long StorageLimitBytes,
    string CsrfToken,
    string CsrfHeaderName);

/// <summary>Поля, равные null, не изменяются. Пустое отображаемое имя ("") сбрасывает его до логина.</summary>
public sealed record UpdateProfileRequest(string? DisplayName, string? TimeZoneId);

internal sealed class UpdateProfileRequestValidator : AbstractValidator<UpdateProfileRequest>
{
    public UpdateProfileRequestValidator()
    {
        RuleFor(request => request.DisplayName)
            .Must(name => name is null || name.Trim().Length <= Limits.DisplayNameMaxLength)
            .WithMessage($"Отображаемое имя — не более {Limits.DisplayNameMaxLength} символов.");

        RuleFor(request => request.TimeZoneId)
            .Must(timeZoneId => string.IsNullOrWhiteSpace(timeZoneId) || CalendarTime.TryResolveZone(timeZoneId, out _))
            .WithMessage("Неизвестный часовой пояс. Укажите идентификатор IANA, например Europe/Moscow.");
    }
}

internal sealed class DeleteAccountRequestValidator : AbstractValidator<DeleteAccountRequest>
{
    public DeleteAccountRequestValidator()
    {
        // Явное подтверждение: пользователь вводит пароль ещё раз.
        RuleFor(request => request.Password).NotEmpty().WithMessage("Для подтверждения удаления аккаунта введите пароль.");
    }
}

internal static class MeEndpoints
{
    public static IEndpointRouteBuilder MapMeEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/me").WithTags("Профиль и аккаунт");

        group.MapGet("/", Get)
            .WithSummary("Текущий пользователь, его комната, занятое хранилище и свежий CSRF-токен")
            .Produces<MeResponse>();

        group.MapPatch("/profile", UpdateProfile)
            .AddEndpointFilter<ValidationFilter<UpdateProfileRequest>>()
            .WithSummary("Изменить отображаемое имя и (или) часовой пояс")
            .Produces<MeResponse>()
            .ProducesValidationProblem();

        group.MapDelete("/", Delete)
            .AddEndpointFilter<ValidationFilter<DeleteAccountRequest>>()
            .WithSummary("Удалить аккаунт вместе с личными данными; у владельца удаляется и комната")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem();

        return app;
    }

    private static async Task<IResult> Get(
        CurrentUser user,
        AppDbContext db,
        HttpContext httpContext,
        IAntiforgery antiforgery,
        CancellationToken cancellationToken)
    {
        var account = await db.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == user.Id, cancellationToken)
            ?? throw new UnauthorizedException();

        var room = await RoomQueries.GetCurrentAsync(db, user.Id, cancellationToken);
        var used = await RoomQueries.GetStorageUsedAsync(db, user.Id, cancellationToken);
        var tokens = antiforgery.GetAndStoreTokens(httpContext);
        return TypedResults.Ok(new MeResponse(
            account.ToDto(),
            room,
            used,
            Limits.MaxUserStorageBytes,
            tokens.RequestToken!,
            AuthEndpoints.CsrfHeaderName));
    }

    private static async Task<IResult> UpdateProfile(
        UpdateProfileRequest request,
        CurrentUser user,
        AppDbContext db,
        HttpContext httpContext,
        IAntiforgery antiforgery,
        IAuditLog audit,
        CancellationToken cancellationToken)
    {
        var account = await db.Users.SingleAsync(candidate => candidate.Id == user.Id, cancellationToken);
        var changedFields = new List<string>();

        if (request.DisplayName is not null)
        {
            var name = request.DisplayName.Trim();
            account.DisplayName = name.Length == 0 ? null : name;
            changedFields.Add("displayName");
        }

        if (!string.IsNullOrWhiteSpace(request.TimeZoneId))
        {
            if (!CalendarTime.TryResolveZone(request.TimeZoneId, out var zone))
            {
                throw new InvalidInputException("timeZoneId", "Неизвестный часовой пояс. Укажите идентификатор IANA, например Europe/Moscow.");
            }

            account.TimeZoneId = zone.Id;
            changedFields.Add("timeZoneId");
        }

        if (changedFields.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
            audit.Write("user.profile_updated", user.Id, details: new { fields = changedFields });
        }

        return await Get(user, db, httpContext, antiforgery, cancellationToken);
    }

    private static async Task<IResult> Delete(
        [FromBody] DeleteAccountRequest request,
        CurrentUser user,
        AppDbContext db,
        IPasswordHasher passwordHasher,
        AccountService account,
        AuthCookies cookies,
        IAuditLog audit,
        PendingDeletionProcessor deletionProcessor,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var passwordHash = await db.Users
            .Where(candidate => candidate.Id == user.Id)
            .Select(candidate => candidate.PasswordHash)
            .SingleAsync(cancellationToken);
        if (!passwordHasher.Verify(request.Password, passwordHash))
        {
            throw new InvalidInputException("password", "Неверный пароль.");
        }

        var result = await account.DeleteAsync(user.Id, cancellationToken);
        audit.Write("user.deleted", user.Id, details: new { roomDeleted = result.OwnedRoom, files = result.Files });
        cookies.Delete(httpContext);

        // Доступ закрыт уже транзакцией удаления; сами объекты убираем сразу, при сбое — фоновой задачей.
        await deletionProcessor.TryProcessAsync(CancellationToken.None);
        return TypedResults.NoContent();
    }
}
