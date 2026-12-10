namespace Komnata.Domain;

/// <summary>
/// Ограничения раздела 9 ТЗ. Проверяются на сервере; интерфейс может дублировать их для удобства,
/// но не заменяет серверную проверку.
/// </summary>
public static class Limits
{
    public const int LoginMinLength = 3;
    public const int LoginMaxLength = 50;

    public const int PasswordMinLength = 12;
    public const int PasswordMaxLength = 128;

    public const int DisplayNameMaxLength = 100;
    public const int TimeZoneIdMaxLength = 64;
    public const int RoomNameMaxLength = 100;

    /// <summary>Допустимая длина нормализованного ключа комнаты (без дефисов и пробелов).</summary>
    public const int RoomKeyMinLength = 6;
    public const int RoomKeyMaxLength = 32;

    public const int TitleMaxLength = 200;
    public const int TextMaxLength = 10_000;

    public const int MaxImagesPerRecord = 10;

    public const long MaxFileSizeBytes = 10L * 1024 * 1024;
    public const long MaxUserStorageBytes = 2L * 1024 * 1024 * 1024;

    public const int MaxOriginalNameLength = 255;
}
