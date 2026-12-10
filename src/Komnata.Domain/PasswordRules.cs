namespace Komnata.Domain;

/// <summary>
/// Простые структурные проверки пароля. Они дополняют проверку по списку распространённых
/// паролей: отсеивают очевидные шаблоны вроде «111111111111» или «qwertyuiopasdfghjk»,
/// которые редко встречаются в словарях в таком виде.
/// </summary>
public static class PasswordRules
{
    private static readonly string[] KeyboardRows =
    [
        "1234567890", "qwertyuiop", "asdfghjkl", "zxcvbnm",
        "qwertzuiop", "azertyuiop",
        "йцукенгшщз", "фывапролдж", "ячсмитьбю",
    ];

    public static bool IsValidLength(string? password)
    {
        return password is not null && password.Length is >= Limits.PasswordMinLength and <= Limits.PasswordMaxLength;
    }

    /// <summary>Пароль состоит из одинаковых символов, только цифр или идёт подряд по клавиатуре.</summary>
    public static bool IsTrivial(string password)
    {
        if (password.Length == 0 || password.All(symbol => symbol == password[0]) || password.All(char.IsDigit))
        {
            return true;
        }

        if (IsSequential(password))
        {
            return true;
        }

        var lower = password.ToLowerInvariant();
        return KeyboardRows.Any(row => lower.Contains(row) || (row + row).Contains(lower));
    }

    private static bool IsSequential(string password)
    {
        if (password.Length < 4)
        {
            return false;
        }

        var step = password[1] - password[0];
        if (step is not (1 or -1))
        {
            return false;
        }

        for (var i = 2; i < password.Length; i++)
        {
            if (password[i] - password[i - 1] != step)
            {
                return false;
            }
        }

        return true;
    }
}
