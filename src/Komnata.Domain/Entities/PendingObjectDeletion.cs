namespace Komnata.Domain.Entities;

/// <summary>
/// Задание на удаление объектов из Object Storage. Записи добавляются в той же транзакции,
/// что удаляет файл из базы: доступ закрывается сразу, а само удаление из хранилища
/// выполняется сразу же и, при сбое, повторяется фоновой задачей.
/// </summary>
public sealed class PendingObjectDeletion
{
    public Guid Id { get; set; }

    public string StorageKey { get; set; } = string.Empty;

    public string? ThumbnailStorageKey { get; set; }

    public DateTime CreatedAt { get; set; }

    public int Attempts { get; set; }

    public string? LastError { get; set; }

    public int MaxAttempts { get; set; } = 10;

    /// <summary>Все ключи задания, которые нужно удалить из хранилища.</summary>
    public IReadOnlyList<string> GetKeys()
    {
        return ThumbnailStorageKey is null ? [StorageKey] : [StorageKey, ThumbnailStorageKey];
    }
}
