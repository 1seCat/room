using Komnata.Domain;
using Komnata.Infrastructure.Storage;

namespace Komnata.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class RoomTests(KomnataApiFactory factory)
{
    private const string Strong = KomnataApiFactory.StrongPassword;

    private static object JoinBody(string login, string roomKey) => new
    {
        login,
        password = Strong,
        passwordConfirmation = Strong,
        scenario = "join",
        roomKey,
    };

    private async Task AssertJoinRejectedAsync(string roomKey)
    {
        var client = factory.CreateClient();
        var problem = await client.ProblemAsync(
            await client.PostAsync("/api/auth/register", JoinBody(factory.NewLogin(), roomKey)),
            StatusCodes.Status400BadRequest);
        Assert.True(problem.Errors.ContainsKey("roomKey"));
    }

    [Fact]
    public async Task Join_ByNormalizedKey_MakesMember()
    {
        var (alice, key) = await factory.CreateRoomAsync();

        // Ключ вводится «как удобно»: без дефисов и в нижнем регистре.
        var bob = await factory.JoinRoomAsync(key.Replace("-", string.Empty).ToLowerInvariant());

        var members = await alice.SuccessAsync<RoomMembersResponse>(await alice.GetAsync("/api/rooms/current/members"));
        Assert.Equal(2, members.Items.Count);
        Assert.Equal("owner", members.Items[0].Role);
        Assert.Equal(alice.UserId, members.Items[0].UserId);
        Assert.Equal("member", members.Items[1].Role);

        var bobMe = await bob.GetMeAsync();
        Assert.Equal("member", bobMe.Room!.Role);
        Assert.False(bobMe.Room.IsOwner);
        Assert.Equal(2, bobMe.Room.MemberCount);
    }

    [Fact]
    public async Task RegenerateKey_InvalidatesOldKeyImmediately()
    {
        var (alice, key) = await factory.CreateRoomAsync();

        var rotated = await alice.SuccessAsync<RoomKeyResponse>(await alice.PostAsync("/api/rooms/current/regenerate-key"));

        Assert.NotEqual(key, rotated.RoomKey);
        Assert.Equal((await alice.GetMeAsync()).Room!.Id, rotated.RoomId);
        await AssertJoinRejectedAsync(key);
        await factory.JoinRoomAsync(rotated.RoomKey);
    }

    [Fact]
    public async Task Owner_CannotLeave_BeforeTransferringOwnership()
    {
        var (alice, _) = await factory.CreateRoomAsync();

        var problem = await alice.ProblemAsync(await alice.PostAsync("/api/rooms/current/leave"), StatusCodes.Status409Conflict);

        Assert.Equal("owner_must_transfer", problem.Code);
        Assert.NotNull((await alice.GetMeAsync()).Room);
    }

    [Fact]
    public async Task TransferOwnership_SwapsRoles_ThenOldOwnerCanLeave()
    {
        var (alice, key) = await factory.CreateRoomAsync();
        var bob = await factory.JoinRoomAsync(key);
        var (outsider, _) = await factory.CreateRoomAsync();

        // Передать права можно только участнику своей комнаты и не самому себе.
        var outsiderProblem = await alice.ProblemAsync(
            await alice.PostAsync("/api/rooms/current/transfer-owner", new { targetUserId = outsider.UserId }),
            StatusCodes.Status400BadRequest);
        Assert.Contains("targetUserId", outsiderProblem.Errors.Keys);
        await alice.ProblemAsync(
            await alice.PostAsync("/api/rooms/current/transfer-owner", new { targetUserId = alice.UserId }),
            StatusCodes.Status400BadRequest);

        // Права владельца есть только у владельца комнаты.
        Assert.Equal(StatusCodes.Status403Forbidden, (int)(await bob.PostAsync("/api/rooms/current/transfer-owner", new { targetUserId = alice.UserId })).StatusCode);

        await alice.AssertNoContentAsync(await alice.PostAsync("/api/rooms/current/transfer-owner", new { targetUserId = bob.UserId }));

        var aliceMe = await alice.GetMeAsync();
        Assert.Equal("member", aliceMe.Room!.Role);
        var bobMe = await bob.GetMeAsync();
        Assert.Equal("owner", bobMe.Room!.Role);
        Assert.True(bobMe.Room.IsOwner);

        var members = await bob.SuccessAsync<RoomMembersResponse>(await bob.GetAsync("/api/rooms/current/members"));
        Assert.Equal("owner", members.Items.Single(member => member.UserId == bob.UserId).Role);
        Assert.Equal("member", members.Items.Single(member => member.UserId == alice.UserId).Role);

        // Прежний владелец теперь может выйти, новый — нет.
        await alice.AssertNoContentAsync(await alice.PostAsync("/api/rooms/current/leave"));
        Assert.Null((await alice.GetMeAsync()).Room);
        Assert.Equal("owner_must_transfer", (await bob.ProblemAsync(await bob.PostAsync("/api/rooms/current/leave"), StatusCodes.Status409Conflict)).Code);
    }

    [Fact]
    public async Task Leave_DisconnectsFromRoom_WithoutJoiningAnother_AndKeepsPersonalData()
    {
        var (alice, key) = await factory.CreateRoomAsync();
        var bob = await factory.JoinRoomAsync(key);
        await bob.CreateStickerAsync(title: "Личный стикер Боба");
        Assert.Equal(StatusCodes.Status200OK, (int)(await bob.GetAsync($"/api/boards/{alice.UserId}")).StatusCode);

        // Пустое поле ключа и «Подключиться» → вызов этой операции.
        await bob.AssertNoContentAsync(await bob.PostAsync("/api/rooms/current/leave"));

        var me = await bob.GetMeAsync();
        Assert.Null(me.Room);

        // Личные данные сохраняются, данные бывшей комнаты больше не видны.
        var ownBoard = await bob.SuccessAsync<BoardResponse>(await bob.GetAsync($"/api/boards/{bob.UserId}"));
        Assert.Single(ownBoard.Records);
        await bob.ProblemAsync(await bob.GetAsync($"/api/boards/{alice.UserId}"), StatusCodes.Status404NotFound);

        // После выхода можно присоединиться к другой комнате.
        var (_, otherKey) = await factory.CreateRoomAsync();
        await bob.SuccessAsync<RoomMembersResponse>(await bob.PostAsync("/api/rooms/join", new { roomKey = otherKey }));
        Assert.Equal("member", (await bob.GetMeAsync()).Room!.Role);
    }

    [Fact]
    public async Task User_BelongsToAtMostOneRoom()
    {
        var (alice, _) = await factory.CreateRoomAsync();
        var (_, otherKey) = await factory.CreateRoomAsync();

        Assert.Equal("already_in_room", (await alice.ProblemAsync(await alice.PostAsync("/api/rooms/join", new { roomKey = otherKey }), StatusCodes.Status409Conflict)).Code);
        Assert.Equal("already_in_room", (await alice.ProblemAsync(await alice.PostAsync("/api/rooms", new { name = "Вторая" }), StatusCodes.Status409Conflict)).Code);
    }

    [Fact]
    public async Task DeleteRoom_RequiresConfirmation_AndKeepsOtherUsersPersonalData()
    {
        var (alice, key) = await factory.CreateRoomAsync();
        var bob = await factory.JoinRoomAsync(key);
        await bob.CreateStickerAsync(title: "Стикер Боба");

        var unconfirmed = await alice.ProblemAsync(await alice.DeleteAsync("/api/rooms/current", new { confirm = false }), StatusCodes.Status400BadRequest);
        Assert.Contains("confirm", unconfirmed.Errors.Keys);
        Assert.Equal(StatusCodes.Status403Forbidden, (int)(await bob.DeleteAsync("/api/rooms/current", new { confirm = true })).StatusCode);

        await alice.AssertNoContentAsync(await alice.DeleteAsync("/api/rooms/current", new { confirm = true }));

        // Членство всех участников прекращается.
        Assert.Null((await alice.GetMeAsync()).Room);
        Assert.Null((await bob.GetMeAsync()).Room);
        Assert.Equal(StatusCodes.Status404NotFound, (int)(await bob.GetAsync("/api/rooms/current/members")).StatusCode);

        // Аккаунты и личные данные остальных участников сохраняются.
        var bobBoard = await bob.SuccessAsync<BoardResponse>(await bob.GetAsync($"/api/boards/{bob.UserId}"));
        Assert.Single(bobBoard.Records);

        // Ключ удалённой комнаты больше не действует.
        await AssertJoinRejectedAsync(key);

        // После удаления можно создать новую комнату.
        var created = await alice.SuccessAsync<RoomCreatedResponse>(await alice.PostAsync("/api/rooms", new { name = "Новая комната" }), StatusCodes.Status201Created);
        Assert.Equal("Новая комната", created.Room.Name);
        Assert.True(created.Room.IsOwner);
    }
}

[Collection(ApiCollection.Name)]
public sealed class AccountTests(KomnataApiFactory factory)
{
    private const string Strong = KomnataApiFactory.StrongPassword;

    [Fact]
    public async Task DeleteAccount_RequiresCorrectPassword()
    {
        var (alice, _) = await factory.CreateRoomAsync();

        var problem = await alice.ProblemAsync(await alice.DeleteAsync("/api/me", new { password = "Wrong-Password-1" }), StatusCodes.Status400BadRequest);

        Assert.Contains("password", problem.Errors.Keys);
        Assert.NotNull((await alice.GetMeAsync()).User);
    }

    [Fact]
    public async Task DeletingMemberAccount_KeepsRoomAndOtherUsersData()
    {
        var (alice, key) = await factory.CreateRoomAsync();
        var bob = await factory.JoinRoomAsync(key);
        var file = await bob.UploadPngAsync();
        await bob.CreateStickerAsync(imageFileIds: new[] { file.Id });
        var keys = await factory.StorageKeysAsync(file.Id);

        await bob.AssertNoContentAsync(await bob.DeleteAsync("/api/me", new { password = Strong }));

        // Доступ закрывается сразу.
        Assert.Equal(StatusCodes.Status401Unauthorized, (int)(await bob.GetAsync("/api/me")).StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, (int)(await factory.CreateClient().PostAsync("/api/auth/login", new { login = bob.Login, password = Strong })).StatusCode);

        // Файлы удалены из хранилища (оригинал и миниатюра).
        await Assert.ThrowsAsync<NotFoundException>(() => factory.Storage.OpenReadAsync(keys[file.Id], CancellationToken.None));
        await Assert.ThrowsAsync<NotFoundException>(
            () => factory.Storage.OpenReadAsync(keys[file.Id].Replace("original.png", "thumbnail.webp"), CancellationToken.None));

        // Комната владельца продолжает работать, а данные бывшего участника удалены.
        Assert.NotNull((await alice.GetMeAsync()).Room);
        var members = await alice.SuccessAsync<RoomMembersResponse>(await alice.GetAsync("/api/rooms/current/members"));
        Assert.Equal(alice.UserId, Assert.Single(members.Items).UserId);
        Assert.Equal(StatusCodes.Status404NotFound, (int)(await alice.GetAsync($"/api/boards/{bob.UserId}")).StatusCode);
    }

    [Fact]
    public async Task DeletingOwnerAccount_DeletesRoom_OthersKeepAccountsAndData()
    {
        var (alice, key) = await factory.CreateRoomAsync();
        var bob = await factory.JoinRoomAsync(key);
        var bobSticker = await bob.CreateStickerAsync(title: "Стикер Боба");

        await alice.AssertNoContentAsync(await alice.DeleteAsync("/api/me", new { password = Strong }));

        // Комната удалена вместе с владельцем: у Боба больше нет комнаты.
        Assert.Null((await bob.GetMeAsync()).Room);

        // Аккаунт и личные данные Боба сохраняются.
        var bobBoard = await bob.SuccessAsync<BoardResponse>(await bob.GetAsync($"/api/boards/{bob.UserId}"));
        Assert.Equal(bobSticker.Id, Assert.Single(bobBoard.Records).Id);

        var bobAgain = factory.CreateClient();
        await bobAgain.LoginAsync(bob.Login, Strong);

        var stranger = factory.CreateClient();
        var problem = await stranger.ProblemAsync(
            await stranger.PostAsync("/api/auth/register", new
            {
                login = factory.NewLogin(),
                password = Strong,
                passwordConfirmation = Strong,
                scenario = "join",
                roomKey = key,
            }),
            StatusCodes.Status400BadRequest);
        Assert.Contains("roomKey", problem.Errors.Keys);
    }
}
