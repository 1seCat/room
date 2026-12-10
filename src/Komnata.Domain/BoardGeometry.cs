namespace Komnata.Domain;

/// <summary>
/// Геометрия доски: координаты и размеры стикеров в системе координат доски.
/// Диапазоны фиксированы, чтобы отсечь NaN, бесконечность и заведомо некорректные значения.
/// </summary>
public static class BoardGeometry
{
    public const double MinCoordinate = -100_000;
    public const double MaxCoordinate = 100_000;

    public const double MinWidth = 80;
    public const double MinHeight = 60;
    public const double MaxWidth = 2000;
    public const double MaxHeight = 2000;

    public static bool IsValidCoordinate(double value)
    {
        return double.IsFinite(value) && value is >= MinCoordinate and <= MaxCoordinate;
    }

    public static bool IsValidPosition(double x, double y)
    {
        return IsValidCoordinate(x) && IsValidCoordinate(y);
    }

    public static bool IsValidWidth(double width)
    {
        return double.IsFinite(width) && width is >= MinWidth and <= MaxWidth;
    }

    public static bool IsValidHeight(double height)
    {
        return double.IsFinite(height) && height is >= MinHeight and <= MaxHeight;
    }

    public static bool IsValidSize(double width, double height)
    {
        return IsValidWidth(width) && IsValidHeight(height);
    }

    /// <summary>Округляет координату до 0.1, чтобы не хранить шум от субпиксельного перетаскивания.</summary>
    public static double Round(double value)
    {
        return Math.Round(value, 1, MidpointRounding.AwayFromZero);
    }
}
