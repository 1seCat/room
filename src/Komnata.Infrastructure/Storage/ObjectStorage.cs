using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Komnata.Domain;
using Microsoft.Extensions.Options;

namespace Komnata.Infrastructure.Storage;

/// <summary>Параметры подключения к S3-совместимому хранилищу (Yandex Object Storage или MinIO).</summary>
public sealed class ObjectStorageOptions
{
    public const string SectionName = "ObjectStorage";

    /// <summary>Например, <c>https://storage.yandexcloud.net</c> или <c>http://minio:9000</c>.</summary>
    public string Endpoint { get; set; } = "https://storage.yandexcloud.net";

    /// <summary>Приватный бакет для изображений и миниатюр.</summary>
    public string Bucket { get; set; } = "komnata";

    public string AccessKey { get; set; } = string.Empty;

    public string SecretKey { get; set; } = string.Empty;

    /// <summary>Регион подписи: <c>ru-central1</c> для Yandex Object Storage, <c>us-east-1</c> для MinIO.</summary>
    public string Region { get; set; } = "us-east-1";

    /// <summary>Path-style (<c>host/bucket/key</c>) нужен MinIO; для Yandex Object Storage — <c>false</c> (virtual-hosted style).</summary>
    public bool ForcePathStyle { get; set; }

    /// <summary>Создать бакет при запуске, если его нет. Только для локальной разработки.</summary>
    public bool AutoCreateBucket { get; set; }
}

/// <summary>Открытый на чтение объект хранилища. Поток освобождается после отправки ответа.</summary>
public sealed record StoredObject(Stream Content, long Length, string ContentType, DateTime LastModified) : IDisposable
{
    public void Dispose() => Content.Dispose();
}

public interface IObjectStorage
{
    Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken);

    /// <summary>Открывает объект для чтения; если объекта нет — <see cref="NotFoundException"/>.</summary>
    Task<StoredObject> OpenReadAsync(string key, CancellationToken cancellationToken);

    Task DeleteAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken);

    /// <summary>Ключи объектов с заданным префиксом.</summary>
    Task<IReadOnlyList<string>> ListKeysAsync(string prefix, CancellationToken cancellationToken);

    Task<bool> BucketExistsAsync(CancellationToken cancellationToken);

    Task CreateBucketAsync(CancellationToken cancellationToken);
}

/// <summary>Схема ключей объектов в бакете: по владельцу и идентификатору файла.</summary>
public static class StorageKeys
{
    public const string ThumbnailContentType = "image/webp";

    public static string Original(Guid ownerId, Guid fileId, string extension)
    {
        return $"users/{ownerId:N}/{fileId:N}/original.{extension}";
    }

    public static string Thumbnail(Guid ownerId, Guid fileId)
    {
        return $"users/{ownerId:N}/{fileId:N}/thumbnail.webp";
    }
}

/// <summary>Реализация поверх AWS SDK for .NET: работает и с Yandex Object Storage, и с MinIO.</summary>
public sealed class S3ObjectStorage : IObjectStorage, IDisposable
{
    private readonly IAmazonS3 _client;
    private readonly string _bucket;

    public S3ObjectStorage(ObjectStorageOptions options)
    {
        _bucket = options.Bucket;
        _client = new AmazonS3Client(options.AccessKey, options.SecretKey, new AmazonS3Config
        {
            ServiceURL = options.Endpoint.TrimEnd('/'),
            ForcePathStyle = options.ForcePathStyle,
            AuthenticationRegion = options.Region,
        });
    }

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        try
        {
            await _client.PutObjectAsync(new PutObjectRequest
            {
                BucketName = _bucket,
                Key = key,
                InputStream = content,
                ContentType = contentType,
            }, cancellationToken);
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            throw new StorageUnavailableException($"Object Storage недоступен при сохранении файла: {Describe(exception)}", exception);
        }
    }

    public async Task<StoredObject> OpenReadAsync(string key, CancellationToken cancellationToken)
    {
        GetObjectResponse response;
        try
        {
            response = await _client.GetObjectAsync(new GetObjectRequest { BucketName = _bucket, Key = key }, cancellationToken);
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            throw new NotFoundException("Файл отсутствует в хранилище.");
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            throw new StorageUnavailableException($"Object Storage недоступен при чтении файла: {Describe(exception)}", exception);
        }

        return new StoredObject(
            response.ResponseStream,
            response.ContentLength,
            response.Headers.ContentType,
            response.LastModified ?? DateTime.UtcNow);
    }

    public async Task DeleteAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken)
    {
        if (keys.Count == 0)
        {
            return;
        }

        // В AWS SDK for .NET v4 коллекция не инициализирована — без этого удаление падает с NullReferenceException.
        var request = new DeleteObjectsRequest { BucketName = _bucket, Objects = new List<KeyVersion>() };
        foreach (var key in keys)
        {
            request.Objects.Add(new KeyVersion { Key = key });
        }

        try
        {
            var response = await _client.DeleteObjectsAsync(request, cancellationToken);
            var failedKeys = response.DeleteErrors?
                .Select(error => error.Key)
                .Where(failedKey => failedKey is not null)
                .ToList();
            if (failedKeys is { Count: > 0 })
            {
                throw new StorageUnavailableException(
                    $"Object Storage не удалил часть объектов: {string.Join(", ", failedKeys)}; удаление будет повторено.");
            }
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            throw new StorageUnavailableException($"Object Storage недоступен при удалении файлов: {Describe(exception)}", exception);
        }
    }

    public async Task<IReadOnlyList<string>> ListKeysAsync(string prefix, CancellationToken cancellationToken)
    {
        var keys = new List<string>();
        string? continuationToken = null;
        try
        {
            do
            {
                var request = new ListObjectsV2Request { BucketName = _bucket, Prefix = prefix };
                if (continuationToken is not null)
                {
                    request.ContinuationToken = continuationToken;
                }

                var response = await _client.ListObjectsV2Async(request, cancellationToken);
                keys.AddRange((response.S3Objects ?? []).Select(item => item.Key).Where(key => key is not null));
                continuationToken = response.IsTruncated == true ? response.NextContinuationToken : null;
            }
            while (continuationToken is not null);
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            throw new StorageUnavailableException($"Object Storage недоступен при получении списка объектов: {Describe(exception)}", exception);
        }

        return keys;
    }

    public async Task<bool> BucketExistsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _client.HeadBucketAsync(new HeadBucketRequest { BucketName = _bucket }, cancellationToken);
            return true;
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            throw new StorageUnavailableException($"Object Storage недоступен: {Describe(exception)}", exception);
        }
    }

    public async Task CreateBucketAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _client.PutBucketAsync(new PutBucketRequest { BucketName = _bucket }, cancellationToken);
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            throw new StorageUnavailableException($"Не удалось создать бакет: {Describe(exception)}", exception);
        }
    }

    public void Dispose() => _client.Dispose();

    private static bool IsStorageError(Exception exception)
    {
        return exception is AmazonServiceException or HttpRequestException or IOException;
    }

    private static string Describe(Exception exception)
    {
        return exception is AmazonServiceException serviceException
            ? $"{serviceException.StatusCode} {serviceException.ErrorCode}".Trim()
            : exception.Message;
    }
}
