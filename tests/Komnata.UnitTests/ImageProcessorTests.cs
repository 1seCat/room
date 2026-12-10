using System.Text;
using Komnata.Infrastructure.Images;
using SkiaSharp;
using Xunit;

namespace Komnata.UnitTests;

public sealed class ImageProcessorTests
{
    private const int Width = 320;
    private const int Height = 200;

    private readonly SkiaImageProcessor _processor = new();

    [Theory]
    [InlineData(SKEncodedImageFormat.Png, ImageKind.Png, "image/png", "png")]
    [InlineData(SKEncodedImageFormat.Jpeg, ImageKind.Jpeg, "image/jpeg", "jpg")]
    [InlineData(SKEncodedImageFormat.Webp, ImageKind.WebP, "image/webp", "webp")]
    public void Inspect_DetectsFormatByContent(SKEncodedImageFormat format, ImageKind expectedKind, string contentType, string extension)
    {
        var inspected = _processor.Inspect(Encode(format, Width, Height));

        Assert.Equal(expectedKind, inspected.Kind);
        Assert.Equal(contentType, inspected.Kind.ContentType());
        Assert.Equal(extension, inspected.Kind.FileExtension());
        Assert.Equal(Width, inspected.Width);
        Assert.Equal(Height, inspected.Height);
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Png)]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    [InlineData(SKEncodedImageFormat.Webp)]
    public void CreateThumbnail_ReturnsWebpFittingMaxDimension(SKEncodedImageFormat format)
    {
        var thumbnail = _processor.CreateThumbnail(Encode(format, 3200, 2000), 640, 80);
        var inspected = _processor.Inspect(thumbnail);

        Assert.Equal(ImageKind.WebP, inspected.Kind);
        Assert.Equal(640, inspected.Width);
        Assert.Equal(400, inspected.Height);
    }

    [Fact]
    public void CreateThumbnail_DoesNotUpscaleSmallImages()
    {
        var thumbnail = _processor.CreateThumbnail(Encode(SKEncodedImageFormat.Png, 40, 30), 640, 80);
        var inspected = _processor.Inspect(thumbnail);

        Assert.Equal(40, inspected.Width);
        Assert.Equal(30, inspected.Height);
    }

    [Fact]
    public void Inspect_RejectsNonImageContent()
    {
        Assert.Throws<InvalidImageException>(() => _processor.Inspect(new byte[] { 1, 2, 3, 4, 5 }));
        Assert.Throws<InvalidImageException>(() => _processor.Inspect(Array.Empty<byte>()));
    }

    [Fact]
    public void CreateThumbnail_RejectsTextDisguisedAsImage()
    {
        var text = Encoding.UTF8.GetBytes("это не изображение, хотя файл называется photo.png");

        Assert.Throws<InvalidImageException>(() => _processor.CreateThumbnail(text, 64, 80));
    }

    [Fact]
    public void CreateThumbnail_RejectsTruncatedImage()
    {
        var png = Encode(SKEncodedImageFormat.Png, 800, 600);
        var truncated = png[..(png.Length / 2)];

        Assert.Throws<InvalidImageException>(() => _processor.CreateThumbnail(truncated, 64, 80));
    }

    private static byte[] Encode(SKEncodedImageFormat format, int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.CornflowerBlue);
            using var paint = new SKPaint { Color = SKColors.OrangeRed, IsAntialias = true };
            canvas.DrawCircle(width / 2f, height / 2f, Math.Min(width, height) / 3f, paint);
        }

        using var data = bitmap.Encode(format, 90);
        Assert.NotNull(data);
        return data.ToArray();
    }
}
