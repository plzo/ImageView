using System.Windows;

namespace ImageView.Core;

public record ProfileSample(double Distance, double X, double Y, double Gray);

public static class ImageOperations
{
    public static PixelImage Crop(PixelImage image, Int32Rect rectangle)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (rectangle.X < 0 || rectangle.Y < 0 || rectangle.Width <= 0 || rectangle.Height <= 0 ||
            (long)rectangle.X + rectangle.Width > image.Width || (long)rectangle.Y + rectangle.Height > image.Height)
            throw new ArgumentOutOfRangeException(nameof(rectangle), "The crop must be a nonempty rectangle wholly inside the image.");
        var samples = new float[checked(rectangle.Width * rectangle.Height * image.Channels)];
        for (int y = 0; y < rectangle.Height; y++)
            Array.Copy(image.Samples, ((y + rectangle.Y) * image.Width + rectangle.X) * image.Channels,
                samples, y * rectangle.Width * image.Channels, rectangle.Width * image.Channels);
        return Result(image, rectangle.Width, rectangle.Height, samples);
    }

    /// <summary>Bilinear resize using pixel-center coordinates and clamped image edges.</summary>
    public static PixelImage Resize(PixelImage image, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        var samples = new float[checked(width * height * image.Channels)];
        for (int y = 0; y < height; y++)
        {
            double sy = Math.Clamp((y + 0.5) * image.Height / height - 0.5, 0, image.Height - 1);
            for (int x = 0; x < width; x++)
            {
                double sx = Math.Clamp((x + 0.5) * image.Width / width - 0.5, 0, image.Width - 1);
                for (int c = 0; c < image.Channels; c++)
                    samples[(y * width + x) * image.Channels + c] = (float)Interpolate(image, sx, sy, c);
            }
        }
        return Result(image, width, height, samples);
    }

    /// <summary>
    /// In native-range normalized units, applies clamp((value - .5) * contrast + .5 + brightness),
    /// followed by power 1/gamma. Alpha is unchanged. No 8-bit intermediate is used.
    /// </summary>
    public static PixelImage Adjust(PixelImage image, double brightness, double contrast, double gamma)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!double.IsFinite(brightness) || brightness is < -1 or > 1)
            throw new ArgumentOutOfRangeException(nameof(brightness));
        if (!double.IsFinite(contrast) || contrast < 0) throw new ArgumentOutOfRangeException(nameof(contrast));
        if (!double.IsFinite(gamma) || gamma <= 0) throw new ArgumentOutOfRangeException(nameof(gamma));
        var samples = new float[image.Samples.Length];
        for (int p = 0; p < image.Width * image.Height; p++)
        {
            for (int c = 0; c < image.Channels; c++)
            {
                int index = p * image.Channels + c;
                if (c == 3)
                {
                    samples[index] = image.Samples[index];
                    continue;
                }
                double value = Math.Clamp((image.Samples[index] / image.RangeMaximum - .5) * contrast + .5 + brightness, 0, 1);
                samples[index] = (float)(Math.Pow(value, 1 / gamma) * image.RangeMaximum);
            }
        }
        return Result(image, image.Width, image.Height, samples);
    }

    public static PixelImage FlipHorizontal(PixelImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return Transform(image, image.Width, image.Height, (x, y) => (image.Width - 1 - x, y));
    }

    public static PixelImage FlipVertical(PixelImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return Transform(image, image.Width, image.Height, (x, y) => (x, image.Height - 1 - y));
    }

    public static PixelImage RotateClockwise(PixelImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return Transform(image, image.Height, image.Width, (x, y) => (image.Height - 1 - y, x));
    }

    public static PixelImage RotateCounterClockwise(PixelImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return Transform(image, image.Height, image.Width, (x, y) => (y, image.Width - 1 - x));
    }

    private static PixelImage Transform(PixelImage image, int width, int height, Func<int, int, (int X, int Y)> destination)
    {
        var samples = new float[image.Samples.Length];
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                var (dx, dy) = destination(x, y);
                Array.Copy(image.Samples, (y * image.Width + x) * image.Channels,
                    samples, (dy * width + dx) * image.Channels, image.Channels);
            }
        }
        return Result(image, width, height, samples);
    }

    /// <summary>
    /// Source-over composites tightly packed, straight-alpha BGRA32 annotation pixels.
    /// Gray input becomes RGB so colored annotations retain their colors; RGBA retains alpha.
    /// </summary>
    public static PixelImage CompositeOverlay(PixelImage image, byte[] bgraPixels)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(bgraPixels);
        if (bgraPixels.Length != checked(image.Width * image.Height * 4))
            throw new ArgumentException("Overlay must contain width × height tightly packed BGRA32 pixels.", nameof(bgraPixels));
        int channels = image.Channels == 1 ? 3 : image.Channels;
        var samples = new float[checked(image.Width * image.Height * channels)];
        for (int p = 0; p < image.Width * image.Height; p++)
        {
            int src = p * 4;
            int original = p * image.Channels;
            int output = p * channels;
            double alpha = bgraPixels[src + 3] / 255d;
            double backgroundAlpha = image.Channels == 4 ? Math.Clamp(image.Samples[original + 3] / image.RangeMaximum, 0, 1) : 1;
            double outputAlpha = alpha + backgroundAlpha * (1 - alpha);
            for (int c = 0; c < 3; c++)
            {
                float background = image.Samples[original + (image.Channels == 1 ? 0 : c)];
                if (alpha == 0) samples[output + c] = background;
                else
                {
                    double foreground = bgraPixels[src + 2 - c] / 255d * image.RangeMaximum;
                    samples[output + c] = outputAlpha == 0 ? 0 :
                        (float)((foreground * alpha + background * backgroundAlpha * (1 - alpha)) / outputAlpha);
                }
            }
            if (channels == 4) samples[output + 3] = alpha == 0 ? image.Samples[original + 3] : (float)(outputAlpha * image.RangeMaximum);
        }
        return new PixelImage(image.Width, image.Height, channels, image.BitsPerChannel, image.IsFloat, samples);
    }

    /// <summary>
    /// Clips the segment to pixel centers [0, Width-1] × [0, Height-1], then samples its
    /// bilinear native-range gray at spacing no greater than one pixel, including both endpoints.
    /// Distance starts at the clipped first endpoint. A disjoint segment returns an empty list;
    /// a point inside the image returns one sample. Coordinates must be finite.
    /// </summary>
    public static IReadOnlyList<ProfileSample> Profile(PixelImage image, double x1, double y1, double x2, double y2)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!double.IsFinite(x1)) throw new ArgumentOutOfRangeException(nameof(x1));
        if (!double.IsFinite(y1)) throw new ArgumentOutOfRangeException(nameof(y1));
        if (!double.IsFinite(x2)) throw new ArgumentOutOfRangeException(nameof(x2));
        if (!double.IsFinite(y2)) throw new ArgumentOutOfRangeException(nameof(y2));
        double dx = x2 - x1;
        double dy = y2 - y1;
        if (!double.IsFinite(dx) || !double.IsFinite(dy))
            throw new ArgumentException("Profile endpoint differences must be finite.");
        double start = 0, end = 1;
        if (!Clip(-dx, x1, ref start, ref end) || !Clip(dx, image.Width - 1d - x1, ref start, ref end) ||
            !Clip(-dy, y1, ref start, ref end) || !Clip(dy, image.Height - 1d - y1, ref start, ref end))
            return Array.Empty<ProfileSample>();
        double startX = Math.Clamp(x1 + start * dx, 0, image.Width - 1);
        double startY = Math.Clamp(y1 + start * dy, 0, image.Height - 1);
        double endX = Math.Clamp(x1 + end * dx, 0, image.Width - 1);
        double endY = Math.Clamp(y1 + end * dy, 0, image.Height - 1);
        dx = endX - startX;
        dy = endY - startY;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        int steps = checked((int)Math.Ceiling(distance));
        var result = new List<ProfileSample>(checked(steps + 1));
        for (int i = 0; i <= steps; i++)
        {
            double t = steps == 0 ? 0 : (double)i / steps;
            double x = i == steps ? endX : startX + dx * t;
            double y = i == steps ? endY : startY + dy * t;
            double gray = image.Channels == 1 ? Interpolate(image, x, y, 0) :
                .299 * Interpolate(image, x, y, 0) + .587 * Interpolate(image, x, y, 1) + .114 * Interpolate(image, x, y, 2);
            result.Add(new ProfileSample(distance * t, x, y, gray));
        }
        return result.AsReadOnly();
    }

    private static bool Clip(double p, double q, ref double start, ref double end)
    {
        if (p == 0) return q >= 0;
        double t = q / p;
        if (p < 0)
        {
            if (t > end) return false;
            start = Math.Max(start, t);
        }
        else
        {
            if (t < start) return false;
            end = Math.Min(end, t);
        }
        return true;
    }

    private static double Interpolate(PixelImage image, double x, double y, int channel)
    {
        int x0 = (int)x, y0 = (int)y;
        int x1 = Math.Min(x0 + 1, image.Width - 1), y1 = Math.Min(y0 + 1, image.Height - 1);
        double tx = x - x0, ty = y - y0;
        double top = image.Samples[(y0 * image.Width + x0) * image.Channels + channel] * (1 - tx) +
                     image.Samples[(y0 * image.Width + x1) * image.Channels + channel] * tx;
        double bottom = image.Samples[(y1 * image.Width + x0) * image.Channels + channel] * (1 - tx) +
                        image.Samples[(y1 * image.Width + x1) * image.Channels + channel] * tx;
        return top * (1 - ty) + bottom * ty;
    }

    private static PixelImage Result(PixelImage original, int width, int height, float[] samples) =>
        new(width, height, original.Channels, original.BitsPerChannel, original.IsFloat, samples);
}
