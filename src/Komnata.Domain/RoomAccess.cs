namespace Komnata.Domain;

/// <summary>Права доступа к данным участников комнаты.</summary>
public static class RoomAccess
{
    /// <summary>
    /// Пользователь видит свои данные и данные участников своей комнаты.
    /// Отсутствие комнаты у просматривающего означает, что чужие данные ему недоступны.
    /// </summary>
    public static bool CanViewUserData(bool isSelf, Guid? viewerRoomId, Guid? targetRoomId)
    {
        return isSelf || (viewerRoomId is not null && viewerRoomId == targetRoomId);
    }

    /// <summary>Владелец не может покинуть комнату: сначала нужно передать права или удалить её.</summary>
    public static bool CanLeaveRoom(RoomRole role)
    {
        return role != RoomRole.Owner;
    }
}
