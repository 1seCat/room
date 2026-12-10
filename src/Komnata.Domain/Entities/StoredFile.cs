namespace Komnata.Domain.Entities;

/// <summary>
/// Загруженный файл: метаданные в базе, само изображение и миниатюра — в приватном бакете Object Storage.
/// </summary>
public sealed class StoredFile
{
    public Guid Id { get; set; }

    public Guid OwnerUserId { get; set; }

    /// <summary>Ключ оригинала в Object Storage.</summary>
    public string StorageKey { get; set; } = string.Empty;

    /// <summary>Ключ миниатюры (WebP) в Object Storage.</summary>
    public string? ThumbnailStorageKey { get; set; }

    public string OriginalName { get; set; } = string.Empty;

    /// <summary>Тип содержимого, определённый по фактическому формату файла.</summary>
    public string ContentType { get; set; } = string.Empty;

    /// <summary>Размер оригинала в байтах; учитывается в квоте 2 ГБ.</summary>
    public long Size { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    public StoredFileStatus Status { get; set; }

    public DateTime CreatedAt { get; set; }
}
