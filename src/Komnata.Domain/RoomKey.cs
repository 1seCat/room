using System.Security.Cryptography;
using System.Text;

namespace Komnata.Domain;

/// <summary>
/// Ключ комнаты: генерация, нормализация и хеширование.
/// </summary>
/// <remarks>
/// Ключ состоит из 20 символов алфавита Crockford Base32 (без I, L, O, U, чтобы их нельзя было
/// перепутать при вводе) — 100 бит энтропии. Такой запас прочности позволяет хранить ключ
/// в виде быстрого хеша SHA-256: перебор 2^100 вариантов практически невозможен.
/// В открытом виде ключ не хранится и показывается только при создании и перегенерации.
/// </remarks>
public static class RoomKey
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>Длина ключа, который генерирует приложение.</summary>
    public const int GeneratedLength = 20;

    private const int GroupLength = 5;

    /// <summary>Генерирует новый криптостойкий ключ.</summary>
    public static string Generate()
    {
        var chars = RandomNumberGenerator.GetItems<char>(Alphabet, GeneratedLength);
        return new string(chars);
    }

    /// <summary>
    /// Приводит введённый пользователем ключ к каноническому виду: без дефисов и пробелов,
    /// в верхнем регистре, со схожими символами, переведёнными в цифры (O → 0, I и L → 1).
    /// </summary>
    public static string Normalize(string key)
    {
        var builder = new StringBuilder(key.Length);
        foreach (var symbol in key)
        {
            if (symbol is '-' or ' ' or '\t')
            {
                continue;
            }

            builder.Append(symbol switch
            {
                'O' or 'o' => '0',
                'I' or 'i' or 'L' or 'l' => '1',
                _ => char.ToUpperInvariant(symbol),
            });
        }

        return builder.ToString();
    }

    /// <summary>Проверяет длину нормализованного ключа и допустимость символов.</summary>
    public static bool IsValid(string normalizedKey)
    {
        return normalizedKey.Length is >= Limits.RoomKeyMinLength and <= Limits.RoomKeyMaxLength
            && normalizedKey.All(Alphabet.Contains);
    }

    /// <summary>Хеш нормализованного ключа — именно он хранится в базе.</summary>
    public static byte[] Hash(string normalizedKey)
    {
        return SHA256.HashData(Encoding.ASCII.GetBytes(normalizedKey));
    }

    /// <summary>Форматирует сгенерированный ключ группами по 5 символов для удобства чтения.</summary>
    public static string Format(string key)
    {
        if (key.Length != GeneratedLength)
        {
            return key;
        }

        return string.Join('-', Enumerable.Range(0, GeneratedLength / GroupLength)
            .Select(group => key.Substring(group * GroupLength, GroupLength)));
    }
}
