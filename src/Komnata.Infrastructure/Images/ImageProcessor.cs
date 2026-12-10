using Komnata.Domain;
using SkiaSharp;

namespace Komnata.Infrastructure.Images;

public enum ImageKind
{
    Jpeg,
    Png,
    WebP,
}

public static class ImageKindExtensions
{
    public static string ContentType(this ImageKind kind)
    {
        return kind switch
        {
            ImageKind.Jpeg => "image/jpeg",
            ImageKind.Png => "image/png",
            ImageKind.WebP => "image/webp",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Неизвестный формат изображения."),
        };
    }

    public static string FileExtension(this ImageKind kind)
    {
        return kind switch
        {
            ImageKind.Jpeg => "jpg",
            ImageKind.Png => "png",
            ImageKind.WebP => "webp",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Неизвестный формат изображения."),
        };
    }
}

public sealed record InspectedImage(int Width, int Height, ImageKind Kind);

public sealed class InvalidImageException : DomainException
{
    public InvalidImageException(string message)
        : base(message)
    {
    }
}

/// <summary>Проверка изображений по фактическому содержимому и создание миниатюр.</summary>
public interface IImageProcessor
{
    /// <summary>Определяет фактический формат, размеры и допустимость файла по его содержимому.</summary>
    InspectedImage Inspect(ReadOnlySpan<byte> content);

    /// <summary>Полностью декодирует изображение и создаёт миниатюру WebP, вписанную в квадрат <paramref name="maxDimension"/>.</summary>
    byte[] CreateThumbnail(ReadOnlySpan<byte> content, int maxDimension, int quality);
}

/// <summary>
/// Реализация на SkiaSharp: формат определяется декодером по байтам файла, поэтому переименованное
/// расширение или подменный MIME-тип не проходят. Для миниатюры файл декодируется полностью —
/// оборванный или повреждённый файл тоже отклоняется.
/// </summary>
public sealed class SkiaImageProcessor : IImageProcessor
{
    private const int BytesPerPixel = 4;

    private const string UnsupportedFormatMessage = "Файл не является изображением поддерживаемого формата (JPEG, PNG или WebP).";

    public InspectedImage Inspect(ReadOnlySpan<byte> content)
    {
        return WithCodec(content, codec =>
        {
            var info = codec.Info;
            if (info.Width <= 0 || info.Height <= 0)
            {
                throw new InvalidImageException(UnsupportedFormatMessage);
            }

            return new InspectedImage(info.Width, info.Height, ToKind(codec.EncodedFormat));
        });
    }

    public byte[] CreateThumbnail(ReadOnlySpan<byte> content, int maxDimension, int quality)
    {
        return WithCodec(content, codec =>
        {
            _ = ToKind(codec.EncodedFormat);
            var source = codec.Info;

            // Декодируем сразу в уменьшенном размере, если кодек это умеет (JPEG, WebP): меньше памяти и времени.
            var scale = Math.Min(1f, (float)maxDimension / Math.Max(source.Width, source.Height));
            var scaledSize = codec.GetScaledDimensions(scale);
            var decodeInfo = new SKImageInfo(scaledSize.Width, scaledSize.Height, SKColorType.Bgra8888, SKAlphaType.Premul);

            using var decoded = new SKBitmap();
            if (!decoded.TryAllocPixels(decodeInfo))
            {
                throw new StorageUnavailableException("Не удалось выделить память для обработки изображения.");
            }

            var decodeResult = codec.GetPixels(decodeInfo, decoded.GetPixels());
            if (decodeResult != SKCodecResult.Success)
            {
                throw new InvalidImageException("Файл повреждён: изображение не удаётся декодировать.");
            }

            var (width, height) = Fit(scaledSize.Width, scaledSize.Height, maxDimension);
            if (width == decoded.Width && height == decoded.Height)
            {
                return Encode(decoded, quality);
            }

            var thumbnailInfo = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var thumbnail = decoded.Resize(thumbnailInfo, new SKSamplingOptions(SKCubicResampler.Mitchell))
                ?? throw new InvalidImageException("Не удалось уменьшить изображение.");
            return Encode(thumbnail, quality);
        });
    }

    private static T WithCodec<T>(ReadOnlySpan<byte> content, Func<SKCodec, T> action)
    {
        using var data = SKData.CreateCopy(content);
        using var codec = SKCodec.Create(data) ?? throw new InvalidImageException(UnsupportedFormatMessage);
        return action(codec);
    }

    private static ImageKind ToKind(SKEncodedImageFormat format)
    {
        return format switch
        {
            SKEncodedImageFormat.Jpeg => ImageKind.Jpeg,
            SKEncodedImageFormat.Png => ImageKind.Png,
            SKEncodedImageFormat.Webp => ImageKind.WebP,
            _ => throw new InvalidImageException("Поддерживаются только форматы JPEG, PNG и WebP."),
        };
    }

    private static (int Width, int Height) Fit(int width, int height, int maxDimension)
    {
        var ratio = Math.Min(1d, (double)maxDimension / Math.Max(width, height));
        return (Math.Max(1, (int)Math.Round(width * ratio)), Math.Max(1, (int)Math.Round(height * ratio)));
    }

    private static byte[] Encode(SKBitmap bitmap, int quality)
    {
        using var data = bitmap.Encode(SKEncodedImageFormat.Webp, Math.Clamp(quality, 1, 100))
            ?? throw new StorageUnavailableException("Не удалось закодировать миниатюру.");
        return data.ToArray();
    }
}
