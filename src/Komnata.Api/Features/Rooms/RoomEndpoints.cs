using FluentValidation;
using Komnata.Api.Auth;
using Komnata.Api.Common;
using Komnata.Api.Features.Auth;
using Komnata.Api.Services;
using Komnata.Domain;
using Komnata.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Komnata.Api.Features.Rooms;

public sealed record CreateRoomRequest(string? Name);

public sealed record JoinRoomRequest(string RoomKey);

public sealed record TransferOwnerRequest(Guid TargetUserId);

/// <summary>Подтверждение удаления комнаты.</summary>
public sealed record DeleteRoomRequest(bool Confirm);

public sealed record RoomCreatedResponse(RoomDto Room, string RoomKey);

public sealed record RoomKeyResponse(Guid RoomId, string RoomKey);

public sealed record RoomMemberDto(Guid UserId, string DisplayName, string Login, RoomRole Role, DateTime JoinedAt);

public sealed record RoomMembersResponse(Guid RoomId, IReadOnlyList<RoomMemberDto> Items);

internal static class RoomValidators
{
    internal static IRuleBuilderOptions<T, string> RoomKeyRules<T>(this IRuleBuilder<T, string> rule)
    {
        return rule
            .NotEmpty().WithMessage("Введите ключ комнаты.")
            .Must(key => RoomKey.IsValid(RoomKey.Normalize(key)))
            .WithMessage("Ключ комнаты должен содержать от 6 до 32 символов латиницей и цифрами.");
    }
}

internal sealed class CreateRoomRequestValidator : AbstractValidator<CreateRoomRequest>
{
    public CreateRoomRequestValidator()
    {
        RuleFor(request => request.Name)
            .Must(name => name is null || name.Trim().Length <= Limits.RoomNameMaxLength)
            .WithMessage($"Название комнаты — не более {Limits.RoomNameMaxLength} символов.");
    }
}

internal sealed class JoinRoomRequestValidator : AbstractValidator<JoinRoomRequest>
{
    public JoinRoomRequestValidator()
    {
        RuleFor(request => request.RoomKey).RoomKeyRules();
    }
}

internal sealed class TransferOwnerRequestValidator : AbstractValidator<TransferOwnerRequest>
{
    public TransferOwnerRequestValidator()
    {
        RuleFor(request => request.TargetUserId)
            .NotEqual(Guid.Empty).WithMessage("Выберите участника, которому передаются права.");
    }
}

internal sealed class DeleteRoomRequestValidator : AbstractValidator<DeleteRoomRequest>
{
    public DeleteRoomRequestValidator()
    {
        RuleFor(request => request.Confirm)
            .Equal(true).WithMessage("Для удаления комнаты подтвердите действие (confirm = true).");
    }
}

internal static class RoomEndpoints
{
    public static IEndpointRouteBuilder MapRoomEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/rooms").WithTags("Комнаты");

        group.MapPost("/", Create)
            .AddEndpointFilter<ValidationFilter<CreateRoomRequest>>()
            .WithSummary("Создать комнату; пользователь становится владельцем. Ключ возвращается только здесь")
            .Produces<RoomCreatedResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/join", Join)
            .AddEndpointFilter<ValidationFilter<JoinRoomRequest>>()
            .WithSummary("Подключиться к комнате по ключу")
            .Produces<RoomMembersResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/current/members", GetMembers)
            .WithSummary("Участники текущей комнаты")
            .Produces<RoomMembersResponse>();

        group.MapPost("/current/leave", Leave)
            .WithSummary("Выйти из комнаты. Владелец сначала передаёт права или удаляет комнату")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/current/regenerate-key", RegenerateKey)
            .WithSummary("Перегенерировать ключ комнаты; старый ключ сразу перестаёт действовать")
            .Produces<RoomKeyResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/current/transfer-owner", TransferOwner)
            .AddEndpointFilter<ValidationFilter<TransferOwnerRequest>>()
            .WithSummary("Передать права владельца участнику комнаты; прежний владелец становится участником")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem();

        group.MapDelete("/current", Delete)
            .AddEndpointFilter<ValidationFilter<DeleteRoomRequest>>()
            .WithSummary("Удалить комнату. Личные данные участников сохраняются")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return app;
    }

    private static async Task<IResult> Create(
        CreateRoomRequest request,
        CurrentUser user,
        RoomService rooms,
        IAuditLog audit,
        CancellationToken cancellationToken)
    {
        var name = string.IsNullOrWhiteSpace(request.Name) ? AuthService.DefaultRoomName : request.Name.Trim();
        var created = await rooms.CreateAsync(user.Id, name, cancellationToken);
        audit.Write("room.created", user.Id, created.Room.Id);
        return TypedResults.Created($"/api/rooms/current/members", new RoomCreatedResponse(
            new RoomDto(created.Room.Id, created.Room.Name, RoomRole.Owner, true, 1),
            RoomKey.Format(created.Key)));
    }

    private static async Task<IResult> Join(
        JoinRoomRequest request,
        CurrentUser user,
        RoomService rooms,
        AppDbContext db,
        IAuditLog audit,
        CancellationToken cancellationToken)
    {
        var room = await rooms.JoinAsync(user.Id, request.RoomKey, cancellationToken);
        audit.Write("room.joined", user.Id, room.Id);
        var members = await LoadMembersAsync(db, room.Id, cancellationToken);
        return TypedResults.Ok(new RoomMembersResponse(room.Id, members));
    }

    private static async Task<IResult> GetMembers(CurrentUser user, AppDbContext db, CancellationToken cancellationToken)
    {
        var roomId = user.RoomId ?? throw new NotFoundException("Вы не состоите в комнате.");
        var members = await LoadMembersAsync(db, roomId, cancellationToken);
        return TypedResults.Ok(new RoomMembersResponse(roomId, members));
    }

    private static async Task<IResult> Leave(
        CurrentUser user,
        RoomService rooms,
        IAuditLog audit,
        CancellationToken cancellationToken)
    {
        var roomId = user.RoomId;
        await rooms.LeaveAsync(user.Id, cancellationToken);
        audit.Write("room.left", user.Id, roomId);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> RegenerateKey(
        CurrentUser user,
        RoomService rooms,
        IAuditLog audit,
        CancellationToken cancellationToken)
    {
        var key = await rooms.RegenerateKeyAsync(user.Id, cancellationToken);
        var roomId = user.RoomId!.Value;
        // Сам ключ в аудит не пишем — только факт перегенерации.
        audit.Write("room.key_regenerated", user.Id, roomId);
        return TypedResults.Ok(new RoomKeyResponse(roomId, RoomKey.Format(key)));
    }

    private static async Task<IResult> TransferOwner(
        TransferOwnerRequest request,
        CurrentUser user,
        RoomService rooms,
        IAuditLog audit,
        CancellationToken cancellationToken)
    {
        var room = await rooms.TransferOwnershipAsync(user.Id, request.TargetUserId, cancellationToken);
        audit.Write("room.owner_transferred", user.Id, room.Id, new { newOwnerUserId = request.TargetUserId });
        return TypedResults.NoContent();
    }

    private static async Task<IResult> Delete(
        [FromBody] DeleteRoomRequest request,
        CurrentUser user,
        RoomService rooms,
        IAuditLog audit,
        CancellationToken cancellationToken)
    {
        var room = await rooms.DeleteAsync(user.Id, cancellationToken);
        audit.Write("room.deleted", user.Id, room.Id);
        return TypedResults.NoContent();
    }

    private static Task<List<RoomMemberDto>> LoadMembersAsync(AppDbContext db, Guid roomId, CancellationToken cancellationToken)
    {
        return db.RoomMembers
            .AsNoTracking()
            .Where(member => member.RoomId == roomId)
            .OrderByDescending(member => member.Role == RoomRole.Owner)
            .ThenBy(member => member.JoinedAt)
            .Select(member => new RoomMemberDto(
                member.UserId,
                member.User.DisplayName ?? member.User.Login,
                member.User.Login,
                member.Role,
                member.JoinedAt))
            .ToListAsync(cancellationToken);
    }
}
