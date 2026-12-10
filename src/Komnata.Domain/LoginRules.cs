using System.Text;
using System.Text.RegularExpressions;

namespace Komnata.Domain;

/// <summary>Правила логина: 3–50 символов, буквы и цифры любого алфавита, а также «_», «-», «.».</summary>
public static partial class LoginRules
{
    [GeneratedRegex(@"^[\p{L}\p{Nd}_.\-]{3,50}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public static bool IsValid(string? login)
    {
        return login is not null && Pattern().IsMatch(login.Trim());
    }

    /// <summary>Логин в том виде, в котором он хранится и показывается.</summary>
    public static string Normalize(string login)
    {
        return login.Trim().Normalize(NormalizationForm.FormC);
    }

    /// <summary>
    /// Нормализованный ключ уникальности: уникальность логина не зависит от регистра
    /// и от способа записи символов (составные или разложенные диакритики).
    /// </summary>
    public static string NormalizeForComparison(string login)
    {
        return Normalize(login).ToUpperInvariant();
    }
}
