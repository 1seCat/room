using System.Text;
using System.Xml.Linq;
using Komnata.Infrastructure.Storage;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace Komnata.Api.DataProtection;

/// <summary>
/// Хранит ключи Data Protection в приватном бакете Object Storage (префикс <c>data-protection/keys/</c>).
/// </summary>
/// <remarks>
/// Data Protection защищает, в частности, cookie с CSRF-токеном. По умолчанию ключи лежат
/// в локальной папке контейнера: тогда при масштабировании каждый экземпляр получает свой ключ
/// и отклоняет запросы с токеном, выданным другим экземпляром. Общее хранилище решает проблему —
/// все экземпляры читают одни и те же ключи.
/// </remarks>
internal sealed class ObjectStorageXmlRepository(IObjectStorage storage) : IXmlRepository
{
    public const string KeyPrefix = "data-protection/keys/";

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        var elements = new List<XElement>();
        foreach (var key in storage.ListKeysAsync(KeyPrefix, CancellationToken.None).GetAwaiter().GetResult())
        {
            using var stored = storage.OpenReadAsync(key, CancellationToken.None).GetAwaiter().GetResult();
            elements.Add(XElement.Load(stored.Content));
        }

        return elements;
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        var name = string.IsNullOrEmpty(friendlyName) ? Guid.NewGuid().ToString("N") : friendlyName;
        if (!name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
        {
            name += ".xml";
        }

        using var content = new MemoryStream(Encoding.UTF8.GetBytes(element.ToString(SaveOptions.DisableFormatting)));
        storage.PutAsync(KeyPrefix + name, content, "application/xml", CancellationToken.None).GetAwaiter().GetResult();
    }
}
