using System.Buffers.Binary;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ImageView.Core;

/// <summary>
/// Interleaved gray, RGB or straight-alpha RGBA samples in native intensity units.
/// Integer images have a range of 0..255 or 0..65535; floating-point images use
/// a nominal display range of 0..1 and may retain finite values outside that range.
/// Samples are owned by this instance and must not be modified by callers.
/// </summary>
public sealed class PixelImage
{
    public int Width { get; }
    public int Height { get; }
    public int Channels { get; }
    public int BitsPerChannel { get; }
    public bool IsFloat { get; }
    public double RangeMaximum => IsFloat ? 1d : BitsPerChannel == 16 ? 65535d : 255d;
    public string FormatDescription => $"{(Channels == 1 ? "灰度" : Channels == 3 ? "RGB" : "RGBA")} · {BitsPerChannel} 位{(IsFloat ? "浮点" : "整数")}";
    public float[] Samples { get; }

    public PixelImage(int width, int height, int channels, int bitsPerChannel, bool isFloat, float[] samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (channels is not (1 or 3 or 4))
            throw new ArgumentOutOfRangeException(nameof(channels), "Only gray, RGB and RGBA images are supported.");
        if (isFloat ? bitsPerChannel != 32 : bitsPerChannel is not (8 or 16))
            throw new ArgumentOutOfRangeException(nameof(bitsPerChannel), "Supported samples are 8/16-bit integers and 32-bit floats.");
        int count = checked(width * height * channels);
        if (samples.Length != count)
            throw new ArgumentException("Sample count must equal width × height × channels.", nameof(samples));
        double maximum = isFloat ? 1d : bitsPerChannel == 16 ? 65535d : 255d;
        foreach (float sample in samples)
        {
            if (!float.IsFinite(sample) || (!isFloat && (sample < 0 || sample > maximum)))
                throw new ArgumentException("Samples must be finite and integer-image samples must be within their native range.", nameof(samples));
        }
        Width = width;
        Height = height;
        Channels = channels;
        BitsPerChannel = bitsPerChannel;
        IsFloat = isFloat;
        Samples = samples;
    }

    public float[] GetPixel(int x, int y)
    {
        int index = GetIndex(x, y);
        var pixel = new float[Channels];
        Array.Copy(Samples, index, pixel, 0, Channels);
        return pixel;
    }

    /// <summary>Returns native-range gray (BT.601 luma for RGB), without applying alpha.</summary>
    public double GetGray(int x, int y) => GrayAtIndex(GetIndex(x, y));

    internal double GrayAtIndex(int index) => Channels == 1
        ? Samples[index]
        : 0.299 * Samples[index] + 0.587 * Samples[index + 1] + 0.114 * Samples[index + 2];

    private int GetIndex(int x, int y)
    {
        if ((uint)x >= (uint)Width) throw new ArgumentOutOfRangeException(nameof(x));
        if ((uint)y >= (uint)Height) throw new ArgumentOutOfRangeException(nameof(y));
        return (y * Width + x) * Channels;
    }

    public static int GetFrameCount(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        return decoder.Frames.Count;
    }

    public static PixelImage Load(string path, int frameIndex = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        using var stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (frameIndex >= decoder.Frames.Count) throw new ArgumentOutOfRangeException(nameof(frameIndex));
        return FromBitmapSource(decoder.Frames[frameIndex]);
    }

    private static PixelImage FromBitmapSource(BitmapSource source)
    {
        PixelFormat format = source.Format;
        // Indexed and packed low-bit formats are expanded only to an equally precise 8-bit format.
        if (format == PixelFormats.Indexed1 || format == PixelFormats.Indexed2 ||
            format == PixelFormats.Indexed4 || format == PixelFormats.Indexed8)
        {
            source = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            format = source.Format;
        }
        else if (format == PixelFormats.BlackWhite || format == PixelFormats.Gray2 || format == PixelFormats.Gray4)
        {
            source = new FormatConvertedBitmap(source, PixelFormats.Gray8, null, 0);
            format = source.Format;
        }

        var (channels, bits, isFloat) = DescribeFormat(format);
        int stride = checked((source.PixelWidth * format.BitsPerPixel + 7) / 8);
        var bytes = new byte[checked(stride * source.PixelHeight)];
        source.CopyPixels(bytes, stride, 0);
        var samples = new float[checked(source.PixelWidth * source.PixelHeight * channels)];
        int bytesPerPixel = format.BitsPerPixel / 8;
        bool bgr = format == PixelFormats.Bgr24 || format == PixelFormats.Bgr32 ||
                   format == PixelFormats.Bgra32 || format == PixelFormats.Pbgra32;
        bool premultiplied = format == PixelFormats.Pbgra32 || format == PixelFormats.Prgba64 ||
                             format == PixelFormats.Prgba128Float;
        double maximum = isFloat ? 1 : bits == 16 ? 65535 : 255;
        for (int y = 0; y < source.PixelHeight; y++)
        {
            for (int x = 0; x < source.PixelWidth; x++)
            {
                int input = y * stride + x * bytesPerPixel;
                int output = (y * source.PixelWidth + x) * channels;
                for (int c = 0; c < channels; c++)
                {
                    int sourceChannel = bgr && c < 3 ? 2 - c : c;
                    int offset = input + sourceChannel * (bits / 8);
                    samples[output + c] = isFloat
                        ? BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(offset, 4))
                        : bits == 16
                            ? BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset, 2))
                            : bytes[offset];
                }
                if (premultiplied)
                {
                    double alpha = samples[output + 3] / maximum;
                    for (int c = 0; c < 3; c++)
                    {
                        double straight = alpha <= 0 ? 0 : samples[output + c] / alpha;
                        samples[output + c] = (float)(isFloat ? straight : Math.Clamp(straight, 0, maximum));
                    }
                }
            }
        }
        return new PixelImage(source.PixelWidth, source.PixelHeight, channels, bits, isFloat, samples);
    }

    private static (int Channels, int Bits, bool IsFloat) DescribeFormat(PixelFormat format)
    {
        if (format == PixelFormats.Gray8) return (1, 8, false);
        if (format == PixelFormats.Gray16) return (1, 16, false);
        if (format == PixelFormats.Gray32Float) return (1, 32, true);
        if (format == PixelFormats.Rgb24 || format == PixelFormats.Bgr24 || format == PixelFormats.Bgr32)
            return (3, 8, false);
        if (format == PixelFormats.Bgra32 || format == PixelFormats.Pbgra32) return (4, 8, false);
        if (format == PixelFormats.Rgb48) return (3, 16, false);
        if (format == PixelFormats.Rgba64 || format == PixelFormats.Prgba64) return (4, 16, false);
        if (format == PixelFormats.Rgb128Float) return (3, 32, true);
        if (format == PixelFormats.Rgba128Float || format == PixelFormats.Prgba128Float) return (4, 32, true);
        // In particular, never send an unknown high-bit format through an 8-bit conversion.
        throw new NotSupportedException($"Unsupported WIC pixel format: {format} ({format.BitsPerPixel} bits per pixel).");
    }

    /// <summary>Creates a frozen BGRA32 display image; native samples are never changed.</summary>
    public BitmapSource ToBitmapSource()
    {
        var bytes = new byte[checked(Width * Height * 4)];
        for (int p = 0; p < Width * Height; p++)
        {
            int s = p * Channels;
            int d = p * 4;
            bytes[d] = ToByte(Samples[s + (Channels == 1 ? 0 : 2)]);
            bytes[d + 1] = ToByte(Samples[s + (Channels == 1 ? 0 : 1)]);
            bytes[d + 2] = ToByte(Samples[s]);
            bytes[d + 3] = Channels == 4 ? ToByte(Samples[s + 3]) : (byte)255;
        }
        var source = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgra32, null, bytes, checked(Width * 4));
        source.Freeze();
        return source;
    }

    private byte ToByte(float value) => (byte)Math.Round(Math.Clamp(value / RangeMaximum, 0, 1) * 255);

    /// <summary>
    /// TIFF/PNG preserve native integer precision. BMP/JPEG deliberately export 8-bit samples;
    /// callers must warn users before converting a high-bit image. JPEG discards alpha.
    /// Floating-point export is TIFF-only and is rejected if the installed WIC codec reduces precision.
    /// </summary>
    public void Save(string path, int jpegQuality = 95)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (jpegQuality is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(jpegQuality));
        string extension = Path.GetExtension(path).ToLowerInvariant();
        BitmapEncoder encoder = extension switch
        {
            ".tif" or ".tiff" => new TiffBitmapEncoder { Compression = TiffCompressOption.Zip },
            ".png" => new PngBitmapEncoder(),
            ".bmp" => new BmpBitmapEncoder(),
            ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = jpegQuality },
            _ => throw new NotSupportedException($"Unsupported output extension: {extension}")
        };
        bool preserve = extension is ".tif" or ".tiff" or ".png";
        if (IsFloat && extension == ".png")
            throw new NotSupportedException("PNG cannot preserve 32-bit floating-point samples; use TIFF.");
        BitmapSource source = preserve ? CreateNativeBitmapSource() : CreateEightBitExport(extension != ".bmp");
        encoder.Frames.Add(BitmapFrame.Create(source));

        // Encode beside the destination, validate precision, then replace. Failure leaves an existing file intact.
        string fullPath = Path.GetFullPath(path);
        string temporaryPath = Path.Combine(Path.GetDirectoryName(fullPath)!, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                encoder.Save(stream);
                stream.Flush();
                if (preserve)
                {
                    stream.Position = 0;
                    var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    var actual = DescribeFormat(decoder.Frames[0].Format);
                    if (actual.Bits != BitsPerChannel || actual.IsFloat != IsFloat || actual.Channels != Channels)
                        throw new NotSupportedException($"The installed WIC encoder changed {FormatDescription} to {decoder.Frames[0].Format}; the file was not saved.");
                }
            }
            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private BitmapSource CreateEightBitExport(bool discardAlpha)
    {
        BitmapSource display = ToBitmapSource();
        if (discardAlpha && Channels == 4)
        {
            // WIC's BGRA -> BGR conversion drops alpha without compositing. Explicitly
            // composite on black so fully transparent source colors do not become visible.
            var bytes = new byte[checked(Width * Height * 3)];
            for (int p = 0; p < Width * Height; p++)
            {
                double alpha = Math.Clamp(Samples[p * 4 + 3] / RangeMaximum, 0, 1);
                for (int c = 0; c < 3; c++) bytes[p * 3 + c] = (byte)Math.Round(ToByte(Samples[p * 4 + 2 - c]) * alpha);
            }
            var flattened = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgr24, null, bytes, Width * 3);
            flattened.Freeze();
            return flattened;
        }
        // BMP's native 32-bit alpha is not universally recognized; preserve it when the WIC BMP codec supports it.
        if (!discardAlpha && Channels == 4) return display;
        var source = new FormatConvertedBitmap(display, Channels == 1 ? PixelFormats.Gray8 : PixelFormats.Bgr24, null, 0);
        source.Freeze();
        return source;
    }

    private BitmapSource CreateNativeBitmapSource()
    {
        PixelFormat format = (IsFloat, BitsPerChannel, Channels) switch
        {
            (false, 8, 1) => PixelFormats.Gray8,
            (false, 8, 3) => PixelFormats.Rgb24,
            (false, 8, 4) => PixelFormats.Bgra32,
            (false, 16, 1) => PixelFormats.Gray16,
            (false, 16, 3) => PixelFormats.Rgb48,
            (false, 16, 4) => PixelFormats.Rgba64,
            (true, 32, 1) => PixelFormats.Gray32Float,
            (true, 32, 3) => PixelFormats.Rgb128Float,
            (true, 32, 4) => PixelFormats.Rgba128Float,
            _ => throw new NotSupportedException(FormatDescription)
        };
        int storageChannels = IsFloat && Channels == 3 ? 4 : Channels;
        int stride = checked(Width * storageChannels * (BitsPerChannel / 8));
        var bytes = new byte[checked(stride * Height)];
        for (int p = 0; p < Width * Height; p++)
        {
            for (int c = 0; c < Channels; c++)
            {
                int inputChannel = format == PixelFormats.Bgra32 && c < 3 ? 2 - c : c;
                float value = Samples[p * Channels + inputChannel];
                int offset = (p * storageChannels + c) * (BitsPerChannel / 8);
                if (IsFloat) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(offset, 4), value);
                else if (BitsPerChannel == 16) BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset, 2), (ushort)Math.Round(value));
                else bytes[offset] = (byte)Math.Round(value);
            }
        }
        var source = BitmapSource.Create(Width, Height, 96, 96, format, null, bytes, stride);
        source.Freeze();
        return source;
    }
}
