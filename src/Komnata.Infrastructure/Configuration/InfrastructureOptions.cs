namespace Komnata.Infrastructure.Configuration;

/// <summary>Параметры хеширования паролей (PBKDF2-HMAC-SHA256).</summary>
public sealed class PasswordHashingOptions
{
    public const string SectionName = "PasswordHashing";

    /// <summary>
    /// Число итераций для новых хешей (рекомендация OWASP — 600 000). Число итераций сохраняется
    /// в самом хеше, поэтому его можно повышать со временем, не сбрасывая существующие пароли.
    /// </summary>
    public int Iterations { get; set; } = 600_000;
}

/// <summary>Проверка пароля по сервису Have I Been Pwned (k-anonymity: передаются первые 5 hex-символов хеша SHA-1).</summary>
public sealed class HibpOptions
{
    public const string SectionName = "Auth:HaveIBeenPwned";

    public bool Enabled { get; set; }

    public string BaseUrl { get; set; } = "https://api.pwnedpasswords.com/";

    public int TimeoutSeconds { get; set; } = 3;
}

/// <summary>Обработка изображений: проверка фактического формата и миниатюры.</summary>
public sealed class ImageProcessingOptions
{
    public const string SectionName = "Images";

    /// <summary>Максимальная сторона миниатюры в пикселях; пропорции сохраняются.</summary>
    public int ThumbnailMaxDimension { get; set; } = 640;

    public int ThumbnailQuality { get; set; } = 80;

    /// <summary>Максимальное число пикселей оригинала (защита от «декомпрессионной бомбы»).</summary>
    public long MaxPixels { get; set; } = 50_000_000;
}

/// <summary>Работа с базой данных.</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>
    /// Применять миграции EF Core при запуске. Плюс — база в приватной подсети и миграции попадают
    /// в тот же деплой, что и код. При запуске нескольких экземпляров миграции сериализуются advisory-блокировкой.
    /// </summary>
    public bool ApplyMigrationsAtStartup { get; set; } = true;
}
