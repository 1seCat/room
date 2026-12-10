using System.Collections.Frozen;
using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Komnata.Domain;
using Komnata.Infrastructure.Configuration;

namespace Komnata.Infrastructure.Security;

/// <summary>Причина, по которой пароль отклонён.</summary>
public sealed record PasswordRejection(string Reason);

/// <summary>Проверяет пароль на распространённость и компрометацию. <c>null</c> — пароль допустим.</summary>
public interface IPasswordBreachChecker
{
    Task<PasswordRejection?> CheckAsync(string password, CancellationToken cancellationToken);
}

internal interface IPasswordChecker
{
    Task<PasswordRejection?> CheckAsync(string password, CancellationToken cancellationToken);
}

/// <summary>Возвращает первую причину отклонения среди всех проверок.</summary>
internal sealed class CompositePasswordBreachChecker(IEnumerable<IPasswordChecker> checkers) : IPasswordBreachChecker
{
    public async Task<PasswordRejection?> CheckAsync(string password, CancellationToken cancellationToken)
    {
        foreach (var checker in checkers)
        {
            var rejection = await checker.CheckAsync(password, cancellationToken);
            if (rejection is not null)
            {
                return rejection;
            }
        }

        return null;
    }
}

/// <summary>
/// Локальная проверка: встроенный список из 46 тысяч распространённых паролей (SecLists, топ-1 млн)
/// и простые структурные правила. Работает без сети и внешних сервисов.
/// </summary>
internal sealed class CommonPasswordChecker : IPasswordChecker
{
    private const string ResourceName = "Komnata.Infrastructure.Resources.common-passwords.txt";
    private const string RejectionReason =
        "Пароль слишком простой или часто встречающийся. Придумайте другой, более уникальный.";

    private static readonly Lazy<FrozenSet<string>> CommonPasswords = new(Load);

    public Task<PasswordRejection?> CheckAsync(string password, CancellationToken cancellationToken)
    {
        if (PasswordRules.IsTrivial(password) || CommonPasswords.Value.Contains(password.ToUpperInvariant()))
        {
            return Task.FromResult<PasswordRejection?>(new PasswordRejection(RejectionReason));
        }

        return Task.FromResult<PasswordRejection?>(null);
    }

    private static FrozenSet<string> Load()
    {
        using var stream = typeof(CommonPasswordChecker).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Встроенный ресурс {ResourceName} не найден.");
        using var reader = new StreamReader(stream, Encoding.ASCII);

        var set = new HashSet<string>(StringComparer.Ordinal);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.Length > 0)
            {
                set.Add(line.ToUpperInvariant());
            }
        }

        return set.ToFrozenSet(StringComparer.Ordinal);
    }
}

/// <summary>
/// Проверка по базе утечек Have I Been Pwned. Передаётся только префикс хеша SHA-1 (k-anonymity),
/// сам пароль не покидает приложение. Если сервис недоступен, проверка пропускается,
/// чтобы недоступность внешнего сервиса не блокировала регистрацию и вход.
/// </summary>
internal sealed class HibpPasswordChecker(
    IHttpClientFactory httpClientFactory,
    ILogger<HibpPasswordChecker> logger) : IPasswordChecker
{
    public const string HttpClientName = "haveibeenpwned";

    public async Task<PasswordRejection?> CheckAsync(string password, CancellationToken cancellationToken)
    {
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(password)));
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.GetAsync($"range/{hash[..5]}", HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            var suffix = hash[5..];
            foreach (var line in body.Split('\n'))
            {
                if (line.AsSpan().TrimEnd().StartsWith(suffix, StringComparison.Ordinal))
                {
                    return new PasswordRejection("Этот пароль встречается в известных утечках данных. Придумайте другой.");
                }
            }

            return null;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException)
        {
            logger.LogWarning("Have I Been Pwned недоступен, проверка на скомпрометированные пароли пропущена: {Error}", exception.Message);
            return null;
        }
    }
}
