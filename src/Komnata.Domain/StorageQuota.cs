namespace Komnata.Domain;

/// <summary>Квота хранилища: суммарный размер файлов пользователя по стикерам и календарю.</summary>
public static class StorageQuota
{
    public static bool HasRoomFor(long usedBytes, long additionalBytes, long limitBytes = Limits.MaxUserStorageBytes)
    {
        return additionalBytes >= 0 && usedBytes <= limitBytes - additionalBytes;
    }

    public static long Remaining(long usedBytes, long limitBytes = Limits.MaxUserStorageBytes)
    {
        return Math.Max(0, limitBytes - usedBytes);
    }
}
