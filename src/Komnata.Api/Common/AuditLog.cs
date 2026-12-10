using System.Text.Json;
using Komnata.Domain;

namespace Komnata.Api.Common;

/// <summary>
/// Аудит значимых действий. События пишутся в структурированный лог Serilog и попадают
/// в Yandex Cloud Logging вместе с остальными логами приложения. Пароли, ключи комнат,
/// cookie и токены в аудит не попадают никогда — только идентификаторы.
/// </summary>
public interface IAuditLog
{
    void Write(string action, Guid? userId = null, Guid? subjectId = null, object? details = null);
}

public sealed class AuditLog(ILogger<AuditLog> logger) : IAuditLog
{
    public void Write(string action, Guid? userId = null, Guid? subjectId = null, object? details = null)
    {
        logger.LogInformation(
            "AUDIT {Action} user={UserId} subject={SubjectId} {Details}",
            action,
            userId?.ToString("D") ?? "-",
            subjectId?.ToString("D") ?? "-",
            details is null ? string.Empty : JsonSerializer.Serialize(details));
    }
}
