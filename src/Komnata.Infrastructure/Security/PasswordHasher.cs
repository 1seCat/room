using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Komnata.Infrastructure.Configuration;

namespace Komnata.Infrastructure.Security;

/// <summary>Хеширование паролей. Открытый пароль нигде не сохраняется и не попадает в логи.</summary>
public interface IPasswordHasher
{
    string Hash(string password);

    bool Verify(string password, string encodedHash);

    /// <summary>
    /// Хеш случайного пароля: им «проверяют» пароль при входе с несуществующим логином,
    /// чтобы время ответа не позволяло определить, существует ли логин.
    /// </summary>
    string DummyHash { get; }
}

/// <summary>
/// PBKDF2-HMAC-SHA256 (один из вариантов, разрешённых ТЗ). Формат хеша:
/// <c>pbkdf2-sha256$&lt;итерации&gt;$&lt;salt, base64&gt;$&lt;ключ, base64&gt;</c>.
/// </summary>
public sealed class Pbkdf2PasswordHasher(IOptions<PasswordHashingOptions> options) : IPasswordHasher
{
    private const string Algorithm = "pbkdf2-sha256";
    private const int SaltSize = 16;
    private const int KeySize = 32;

    private readonly Lazy<string> _dummyHash = new(() => Encode(
        Guid.CreateVersion7().ToString("N"), RandomNumberGenerator.GetBytes(SaltSize), options.Value.Iterations));

    public string DummyHash => _dummyHash.Value;

    public string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        return Encode(password, salt, options.Value.Iterations);
    }

    private static string Encode(string password, byte[] salt, int iterations)
    {
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, KeySize);
        return $"{Algorithm}${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
    }

    public bool Verify(string password, string encodedHash)
    {
        if (string.IsNullOrEmpty(encodedHash))
        {
            return false;
        }

        // Формат жёстко задан: 4 части с базовыми значениями — без исключений при разборе.
        var hashPart = encodedHash.IndexOf('$');
        var iterationPart = encodedHash.IndexOf('$', hashPart + 1);
        var saltPart = encodedHash.IndexOf('$', iterationPart + 1);
        if (hashPart < 0 || iterationPart < 0 || saltPart < 0)
        {
            return false;
        }

        var algorithm = encodedHash[..hashPart];
        var iterationsText = encodedHash[(hashPart + 1)..iterationPart];
        var saltText = encodedHash[(iterationPart + 1)..saltPart];
        var keyText = encodedHash[(saltPart + 1)..];
        if (algorithm != Algorithm || !int.TryParse(iterationsText, NumberStyles.None, CultureInfo.InvariantCulture, out var iterations)
            || iterations <= 0)
        {
            return false;
        }

        byte[] salt;
        byte[] expectedKey;
        try
        {
            salt = Convert.FromBase64String(saltText);
            expectedKey = Convert.FromBase64String(keyText);
        }
        catch (FormatException)
        {
            return false;
        }

        if (salt.Length == 0 || expectedKey.Length == 0)
        {
            return false;
        }

        var actualKey = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expectedKey.Length);
        return CryptographicOperations.FixedTimeEquals(actualKey, expectedKey);
    }
}
