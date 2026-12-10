namespace Komnata.Domain;

/// <summary>
/// Ошибка предметной области. Слой API превращает её в ответ ProblemDetails с нужным статусом.
/// </summary>
public abstract class DomainException : Exception
{
    protected DomainException(string message)
        : base(message)
    {
    }

    protected DomainException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Объект не найден либо недоступен текущему пользователю (ответ 404).</summary>
public sealed class NotFoundException : DomainException
{
    public NotFoundException(string? message = null)
        : base(message ?? "Объект не найден.")
    {
    }
}

/// <summary>Действие запрещено для текущей роли (ответ 403).</summary>
public sealed class ForbiddenException : DomainException
{
    public ForbiddenException(string? message = null)
        : base(message ?? "Недостаточно прав для этого действия.")
    {
    }
}

/// <summary>Требуется аутентификация (ответ 401).</summary>
public sealed class UnauthorizedException : DomainException
{
    public UnauthorizedException(string? message = null)
        : base(message ?? "Требуется вход в аккаунт.")
    {
    }
}

/// <summary>Запись конфликтует с текущим состоянием данных (ответ 409).</summary>
public sealed class ConflictException : DomainException
{
    public ConflictException(string message, string? code = null)
        : base(message)
    {
        Code = code;
    }

    /// <summary>Машинный код ошибки для интерфейса, например <c>owner_must_transfer</c>.</summary>
    public string? Code { get; }
}

/// <summary>Переданные данные не прошли проверку (ответ 400 с ошибками по полям).</summary>
public sealed class InvalidInputException : DomainException
{
    public InvalidInputException(string fieldName, string message)
        : this(new Dictionary<string, string[]> { [fieldName] = [message] })
    {
    }

    public InvalidInputException(IReadOnlyDictionary<string, string[]> errors)
        : base(string.Join(" ", errors.Values.SelectMany(messages => messages)))
    {
        Errors = errors;
    }

    public IReadOnlyDictionary<string, string[]> Errors { get; }
}

/// <summary>Файл слишком велик либо исчерпан лимит хранилища пользователя (ответ 413).</summary>
public sealed class PayloadTooLargeException : DomainException
{
    public PayloadTooLargeException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary><c>file_too_large</c> или <c>storage_quota_exceeded</c>.</summary>
    public string Code { get; }
}

/// <summary>Хранилище файлов временно недоступно (ответ 503).</summary>
public sealed class StorageUnavailableException : DomainException
{
    public StorageUnavailableException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
