using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageView.Core;

internal static class Program
{
    private static string _directory = "";
    private static int _assertions;
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 1)
        {
            Console.Error.WriteLine("Usage: ImageView.Core.Tests [temporary-directory]");
            return 2;
        }
        _directory = Path.GetFullPath(args.Length == 1 ? args[0] : Path.Combine(LocateRoot(), ".agent-artifacts", "core-tests"));
        Directory.CreateDirectory(_directory);
        Console.WriteLine($"Artifacts: {_directory}");
        Run("Pixel model and validation", PixelModel);
        Run("Gray16 TIFF/PNG exact roundtrip", Gray16Roundtrip);
        Run("RGB48 TIFF/PNG exact roundtrip", Rgb48Roundtrip);
        Run("RGBA64 TIFF/PNG exact roundtrip", Rgba64Roundtrip);
        Run("8-bit gray/RGB/RGBA and display mapping", EightBitAndDisplay);
        Run("BMP/JPEG intentional 8-bit export", EightBitExport);
        Run("Native WIC BGR/alpha/packed format loading", NativeFormats);
        Run("Crop, bilinear resize, flips and rotations", Geometry);
        Run("Brightness, contrast, gamma and untouched alpha", Adjustment);
        Run("Native-precision clipped/subpixel profiles", Profiles);
        Run("Straight-alpha BGRA annotation composition", Overlay);
        Run("Multiframe TIFF and file handle release", FramesAndFileRelease);
        Run("Float preservation or explicit codec rejection", FloatingPoint);
        Run("Native floating-point/high-bit TIFF decoding", NativeHighBitTiff);
        Run("Save failures preserve original files", SaveFailurePreservesOriginal);
        Run("Exceptions and invalid boundary inputs", Errors);
        Console.WriteLine($"RESULT: {_passed} passed, {_failed} failed; {_assertions} assertions.");
        return _failed == 0 ? 0 : 1;
    }

    private static string LocateRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            for (DirectoryInfo? dir = new(start); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "AGENTS.md")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
        }
        throw new DirectoryNotFoundException("Cannot locate project root. Pass an explicit temporary directory.");
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"PASS {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.Error.WriteLine($"FAIL {name}: {ex}");
        }
    }

    private static void Check(bool condition, string message = "Assertion failed")
    {
        _assertions++;
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Near(double expected, double actual, double tolerance = 0.001)
        => Check(Math.Abs(expected - actual) <= tolerance, $"Expected {expected:R}, got {actual:R} (tolerance {tolerance})");

    private static void Throws<T>(Action action) where T : Exception
    {
        _assertions++;
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }

    private static string FilePath(string file) => Path.Combine(_directory, file);
    private static PixelImage Gray() => new(4, 2, 1, 16, false, [0, 1, 255, 256, 1000, 32768, 65534, 65535]);
    private static PixelImage Rgb() => new(3, 2, 3, 16, false,
        [0, 1, 2, 255, 256, 257, 1000, 2000, 3000, 65535, 65534, 65533, 32767, 32768, 32769, 54321, 12345, 33333]);

    private static void Same(PixelImage expected, PixelImage actual, double tolerance = 0)
    {
        Check(expected.Width == actual.Width && expected.Height == actual.Height, "Dimensions changed");
        Check(expected.Channels == actual.Channels, $"Channel count changed from {expected.Channels} to {actual.Channels}");
        Check(expected.BitsPerChannel == actual.BitsPerChannel && expected.IsFloat == actual.IsFloat, "Precision changed");
        for (int i = 0; i < expected.Samples.Length; i++) Near(expected.Samples[i], actual.Samples[i], tolerance);
    }

    private static void PixelModel()
    {
        var image = Gray();
        Near(65535, image.RangeMaximum);
        Check(image.FormatDescription.Contains("16"));
        Near(256, image.GetPixel(3, 0)[0]);
        Near(32768, image.GetGray(1, 1));
        var pixel = image.GetPixel(1, 1);
        pixel[0] = 0;
        Near(32768, image.GetGray(1, 1));
        var rgb = new PixelImage(1, 1, 3, 16, false, [10000, 20000, 30000]);
        Near(18150, rgb.GetGray(0, 0));
        Near(255, new PixelImage(1, 1, 1, 8, false, [255]).RangeMaximum);
        Near(1, new PixelImage(1, 1, 1, 32, true, [-1]).RangeMaximum);
    }

    private static void Gray16Roundtrip()
    {
        foreach (string extension in new[] { ".tif", ".tiff", ".png", ".PNG" })
        {
            string path = FilePath("gray16" + extension);
            Gray().Save(path);
            Same(Gray(), PixelImage.Load(path));
            Check(PixelImage.GetFrameCount(path) == 1);
        }
    }

    private static void Rgb48Roundtrip()
    {
        foreach (string extension in new[] { ".tif", ".png" })
        {
            string path = FilePath("rgb48" + extension);
            Rgb().Save(path);
            Same(Rgb(), PixelImage.Load(path));
        }
    }

    private static void Rgba64Roundtrip()
    {
        var image = new PixelImage(3, 1, 4, 16, false, [1, 257, 1000, 0, 65535, 32768, 12345, 32767, 4, 5, 6, 65535]);
        foreach (string extension in new[] { ".tif", ".png" })
        {
            string path = FilePath("rgba64" + extension);
            image.Save(path);
            Same(image, PixelImage.Load(path));
        }
    }

    private static void EightBitAndDisplay()
    {
        foreach (int channels in new[] { 1, 3, 4 })
        {
            var samples = Enumerable.Range(0, 3 * 2 * channels).Select(i => (float)((i * 37) % 256)).ToArray();
            var image = new PixelImage(3, 2, channels, 8, false, samples);
            foreach (string extension in new[] { ".tif", ".png" })
            {
                string path = FilePath($"eight-{channels}" + extension);
                image.Save(path);
                Same(image, PixelImage.Load(path));
            }
        }
        var gray = new PixelImage(3, 1, 1, 16, false, [0, 32768, 65535]);
        var bitmap = gray.ToBitmapSource();
        Check(bitmap.IsFrozen && bitmap.Format == PixelFormats.Bgra32);
        byte[] display = new byte[12];
        bitmap.CopyPixels(display, 12, 0);
        Check(display.SequenceEqual(new byte[] { 0, 0, 0, 255, 128, 128, 128, 255, 255, 255, 255, 255 }));
        Near(32768, gray.Samples[1]);
        var rgba = new PixelImage(1, 1, 4, 16, false, [65535, 0, 32768, 32768]);
        rgba.ToBitmapSource().CopyPixels(display, 4, 0);
        Check(display.Take(4).SequenceEqual(new byte[] { 128, 0, 255, 128 }));
    }

    private static void EightBitExport()
    {
        var gray = new PixelImage(3, 1, 1, 16, false, [0, 32768, 65535]);
        foreach (string extension in new[] { ".bmp", ".jpg", ".jpeg" })
        {
            string path = FilePath("export" + extension);
            gray.Save(path, 100);
            var loaded = PixelImage.Load(path);
            Check(loaded.BitsPerChannel == 8 && !loaded.IsFloat);
            Near(0, loaded.GetGray(0, 0), 3);
            Near(128, loaded.GetGray(1, 0), 3);
            Near(255, loaded.GetGray(2, 0), 3);
        }
        string rgbPath = FilePath("rgb-export.bmp");
        Rgb().Save(rgbPath);
        var rgb = PixelImage.Load(rgbPath);
        Check(rgb.Channels == 3 && rgb.BitsPerChannel == 8);
        Near(Math.Round(54321d / 65535 * 255), rgb.GetPixel(2, 1)[0]);
        var rgba = new PixelImage(2, 1, 4, 8, false, [255, 0, 0, 255, 0, 0, 255, 100]);
        rgba.Save(FilePath("rgba-export.jpg"));
        Check(PixelImage.Load(FilePath("rgba-export.jpg")).Channels == 3);
        var transparent = new float[16 * 16 * 4];
        for (int i = 0; i < 16 * 16; i++) { transparent[i * 4] = 255; transparent[i * 4 + 3] = 0; }
        string transparentPath = FilePath("transparent-on-black.jpg");
        new PixelImage(16, 16, 4, 8, false, transparent).Save(transparentPath, 100);
        var transparentReload = PixelImage.Load(transparentPath);
        foreach (float channel in transparentReload.GetPixel(8, 8)) Near(0, channel, 3);
    }

    private static void NativeFormats()
    {
        string bgrPath = FilePath("native-bgr.png");
        SaveWic(bgrPath, PixelFormats.Bgr24, 2, 1, new byte[] { 3, 2, 1, 30, 20, 10 }, 6, new PngBitmapEncoder());
        var image = PixelImage.Load(bgrPath);
        Check(image.GetPixel(0, 0).SequenceEqual(new float[] { 1, 2, 3 }));
        Check(image.GetPixel(1, 0).SequenceEqual(new float[] { 10, 20, 30 }));

        string rgbaPath = FilePath("native-bgra.png");
        SaveWic(rgbaPath, PixelFormats.Bgra32, 1, 1, new byte[] { 10, 20, 30, 128 }, 4, new PngBitmapEncoder());
        Check(PixelImage.Load(rgbaPath).GetPixel(0, 0).SequenceEqual(new float[] { 30, 20, 10, 128 }));
        string bwPath = FilePath("native-blackwhite.tif");
        SaveWic(bwPath, PixelFormats.BlackWhite, 2, 1, new byte[] { 0b01000000 }, 1, new TiffBitmapEncoder());
        var bw = PixelImage.Load(bwPath);
        Near(0, bw.GetGray(0, 0));
        Near(255, bw.GetGray(1, 0));

        var packedPath = FilePath("unsupported-bgr565.bmp");
        WriteBgr565(packedPath);
        Throws<NotSupportedException>(() => PixelImage.Load(packedPath));
        using (File.Open(packedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }

        string indexedPath = FilePath("indexed.gif");
        var palette = new BitmapPalette(new List<Color> { Color.FromArgb(0, 0, 0, 0), Colors.Red, Colors.Blue });
        var indexed = BitmapSource.Create(3, 1, 96, 96, PixelFormats.Indexed8, palette, new byte[] { 0, 1, 2 }, 3);
        var gif = new GifBitmapEncoder();
        gif.Frames.Add(BitmapFrame.Create(indexed));
        using (var stream = File.Create(indexedPath)) gif.Save(stream);
        var expanded = PixelImage.Load(indexedPath);
        Check(expanded.BitsPerChannel == 8 && expanded.Channels == 4);
        Check(expanded.GetPixel(1, 0).SequenceEqual(new float[] { 255, 0, 0, 255 }));
        Check(expanded.GetPixel(2, 0).SequenceEqual(new float[] { 0, 0, 255, 255 }));
    }

    private static void SaveWic(string path, PixelFormat format, int width, int height, byte[] bytes, int stride, BitmapEncoder encoder)
    {
        var bitmap = BitmapSource.Create(width, height, 96, 96, format, null, bytes, stride);
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static void WriteBgr565(string path)
    {
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write((ushort)0x4D42);
        writer.Write(70);
        writer.Write(0);
        writer.Write(66);
        writer.Write(40);
        writer.Write(1);
        writer.Write(1);
        writer.Write((ushort)1);
        writer.Write((ushort)16);
        writer.Write(3); // BI_BITFIELDS
        writer.Write(4);
        writer.Write(3780);
        writer.Write(3780);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0xF800);
        writer.Write(0x07E0);
        writer.Write(0x001F);
        writer.Write((ushort)0xFFFF);
        writer.Write((ushort)0);
    }

    private static void Geometry()
    {
        var image = new PixelImage(3, 2, 1, 16, false, [100, 200, 300, 400, 500, 600]);
        var crop = ImageOperations.Crop(image, new Int32Rect(1, 0, 2, 2));
        Check(crop.Samples.SequenceEqual(new float[] { 200, 300, 500, 600 }));
        Check(crop.BitsPerChannel == 16 && crop.Width == 2 && crop.Height == 2);
        var horizontal = ImageOperations.FlipHorizontal(image);
        Check(horizontal.Samples.SequenceEqual(new float[] { 300, 200, 100, 600, 500, 400 }));
        Check(ImageOperations.FlipVertical(image).Samples.SequenceEqual(new float[] { 400, 500, 600, 100, 200, 300 }));
        var clockwise = ImageOperations.RotateClockwise(image);
        Check(clockwise.Width == 2 && clockwise.Height == 3);
        Check(clockwise.Samples.SequenceEqual(new float[] { 400, 100, 500, 200, 600, 300 }));
        var counter = ImageOperations.RotateCounterClockwise(image);
        Check(counter.Width == 2 && counter.Height == 3);
        Check(counter.Samples.SequenceEqual(new float[] { 300, 600, 200, 500, 100, 400 }));
        Same(image, ImageOperations.RotateCounterClockwise(clockwise));
        Same(image, ImageOperations.FlipHorizontal(horizontal));
        Same(image, ImageOperations.Resize(image, image.Width, image.Height));
        var resized = ImageOperations.Resize(new PixelImage(2, 2, 1, 16, false, [0, 1000, 2000, 3000]), 3, 3);
        Check(resized.BitsPerChannel == 16);
        Near(1500, resized.GetGray(1, 1));
        Near(500, resized.GetGray(1, 0));
        Near(3000, resized.GetGray(2, 2));
        Near(1500, ImageOperations.Resize(new PixelImage(2, 2, 1, 16, false, [0, 1000, 2000, 3000]), 1, 1).GetGray(0, 0));
        var single = new PixelImage(1, 1, 1, 16, false, [54321]);
        Check(ImageOperations.Resize(single, 3, 2).Samples.All(s => s == 54321));
        var rgba = new PixelImage(2, 1, 4, 8, false, [10, 20, 30, 40, 50, 60, 70, 80]);
        Check(ImageOperations.FlipHorizontal(rgba).GetPixel(0, 0).SequenceEqual(new float[] { 50, 60, 70, 80 }));
        Check(ImageOperations.Resize(rgba, 3, 1).GetPixel(1, 0).SequenceEqual(new float[] { 30, 40, 50, 60 }));
        Near(100, image.Samples[0]);
    }

    private static void Adjustment()
    {
        var image = Gray();
        Same(image, ImageOperations.Adjust(image, 0, 1, 1));
        var brighter = ImageOperations.Adjust(image, .1, 1, 1);
        Check(brighter.BitsPerChannel == 16 && brighter.Channels == 1);
        Near(6553.5, brighter.Samples[0], .01);
        Near(6554.5, brighter.Samples[1], .01);
        Near(65535, brighter.Samples[^1]);
        var lower = ImageOperations.Adjust(image, -.1, 1, 1);
        Near(0, lower.Samples[0]);
        Near(65535 - 6553.5, lower.Samples[^1], .01);
        var contrast = ImageOperations.Adjust(new PixelImage(1, 1, 1, 16, false, [20000]), 0, 2, 1);
        Near(7232.5, contrast.Samples[0]);
        var gamma = ImageOperations.Adjust(new PixelImage(1, 1, 1, 16, false, [16383.75f]), 0, 1, 2);
        Near(32767.5, gamma.Samples[0]);
        var rgba = new PixelImage(1, 1, 4, 16, false, [0, 10000, 20000, 12345]);
        var adjusted = ImageOperations.Adjust(rgba, .1, 1.2, 2);
        Near(12345, adjusted.Samples[3]);
        Near(10000, rgba.Samples[1]);
        Check(ImageOperations.Adjust(image, 1, 1, 1).Samples.All(s => s == 65535));
        Check(ImageOperations.Adjust(image, -1, 1, 1).Samples.All(s => s == 0));
    }

    private static void Profiles()
    {
        var image = new PixelImage(3, 2, 1, 16, false, [0, 1000, 2000, 3000, 4000, 5000]);
        var horizontal = ImageOperations.Profile(image, 0, 0, 2, 0);
        Check(horizontal.Count == 3);
        Near(0, horizontal[0].Distance);
        Near(2, horizontal[^1].Distance);
        Near(2000, horizontal[^1].Gray);
        var diagonal = ImageOperations.Profile(image, 0, 0, 2, 1);
        Check(diagonal.Count == 4);
        Near(Math.Sqrt(5), diagonal[^1].Distance);
        Near(5000, diagonal[^1].Gray);
        for (int i = 1; i < diagonal.Count; i++) Check(diagonal[i].Distance - diagonal[i - 1].Distance <= 1);
        var subpixel = ImageOperations.Profile(image, .5, .5, 1.5, .5);
        Near(2000, subpixel[0].Gray);
        Near(3000, subpixel[^1].Gray);
        var single = ImageOperations.Profile(image, 1, 1, 1, 1);
        Check(single.Count == 1);
        Near(0, single[0].Distance);
        Near(4000, single[0].Gray);
        var clipped = ImageOperations.Profile(image, -10, 0, 10, 0);
        Check(clipped.Count == 3);
        Near(0, clipped[0].X);
        Near(2, clipped[^1].X);
        var reversed = ImageOperations.Profile(image, 10, 0, -10, 0);
        Near(2, reversed[0].X);
        Near(0, reversed[^1].X);
        Check(ImageOperations.Profile(image, -1, -1, -2, -2).Count == 0);
        Check(ImageOperations.Profile(image, -1, 0, -1, 0).Count == 0);
        var one = new PixelImage(1, 1, 1, 16, false, [50000]);
        Check(ImageOperations.Profile(one, -1, -1, 1, 1).Count == 1);
        Near(50000, ImageOperations.Profile(one, 0, 0, 0, 0)[0].Gray);
        Near(18150, ImageOperations.Profile(new PixelImage(1, 1, 3, 16, false, [10000, 20000, 30000]), 0, 0, 0, 0)[0].Gray);
    }

    private static void Overlay()
    {
        var image = new PixelImage(3, 1, 1, 16, false, [12345, 30000, 40000]);
        var overlay = ImageOperations.CompositeOverlay(image, [255, 0, 0, 0, 0, 0, 255, 255, 0, 0, 255, 128]);
        Check(overlay.Channels == 3 && overlay.BitsPerChannel == 16);
        Check(overlay.GetPixel(0, 0).SequenceEqual(new float[] { 12345, 12345, 12345 }));
        Check(overlay.GetPixel(1, 0).SequenceEqual(new float[] { 65535, 0, 0 }));
        Near(65535 * 128d / 255 + 40000 * 127d / 255, overlay.GetPixel(2, 0)[0], .01);
        Near(40000 * 127d / 255, overlay.GetPixel(2, 0)[1], .01);
        Near(30000, image.Samples[1]);
        var rgba = new PixelImage(1, 1, 4, 8, false, [0, 0, 255, 128]);
        Same(rgba, ImageOperations.CompositeOverlay(rgba, [200, 100, 50, 0]));
        var rgbaOver = ImageOperations.CompositeOverlay(rgba, [0, 0, 255, 128]);
        double a = 128 / 255d;
        double resultAlpha = a + a * (1 - a);
        Near(resultAlpha * 255, rgbaOver.Samples[3]);
        Near(255 * a / resultAlpha, rgbaOver.Samples[0]);
        Near(255 * a * (1 - a) / resultAlpha, rgbaOver.Samples[2]);
        var transparent = new PixelImage(1, 1, 4, 8, false, [100, 120, 140, 0]);
        var red = ImageOperations.CompositeOverlay(transparent, [0, 0, 255, 128]);
        Check(red.Samples.SequenceEqual(new float[] { 255, 0, 0, 128 }));
        Same(Rgb(), ImageOperations.CompositeOverlay(Rgb(), new byte[3 * 2 * 4]));
    }

    private static void FramesAndFileRelease()
    {
        string path = FilePath("frames.tiff");
        var encoder = new TiffBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Gray().ToBitmapSource()));
        encoder.Frames.Add(BitmapFrame.Create(Rgb().ToBitmapSource()));
        using (var stream = File.Create(path)) encoder.Save(stream);
        Check(PixelImage.GetFrameCount(path) == 2);
        var second = PixelImage.Load(path, 1);
        Check(second.Width == 3 && second.Height == 2);
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        _ = PixelImage.GetFrameCount(path);
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        string moved = FilePath("frames-moved.tiff");
        File.Move(path, moved, true);
        File.Delete(moved);
        Check(!File.Exists(moved));
        Near(0, second.GetPixel(0, 0)[0]);
        string overwrite = FilePath("overwrite.tif");
        Gray().Save(overwrite);
        var image = PixelImage.Load(overwrite);
        image.Save(overwrite);
        Same(Gray(), PixelImage.Load(overwrite));
        using (File.Open(overwrite, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        File.Delete(overwrite);
    }

    private static void FloatingPoint()
    {
        foreach (int channels in new[] { 1, 3, 4 })
        {
            float[] samples = Enumerable.Range(0, 2 * channels).Select(i => .1234567f + i * .05f).ToArray();
            var image = new PixelImage(2, 1, channels, 32, true, samples);
            Check(image.IsFloat && image.RangeMaximum == 1);
            Same(image, ImageOperations.Resize(image, 2, 1));
            string path = FilePath($"float-{channels}.tif");
            if (File.Exists(path)) File.Delete(path);
            try
            {
                image.Save(path);
                Same(image, PixelImage.Load(path));
                Console.WriteLine($"  WIC float TIFF: {channels} channels supported exactly");
            }
            catch (NotSupportedException ex)
            {
                Check(!File.Exists(path), "Rejected float output left a destination file");
                Console.WriteLine($"  WIC float TIFF: {channels} channels explicitly rejected ({ex.Message})");
            }
        }
        var gray = new PixelImage(3, 1, 1, 32, true, [-1, .5f, 2]);
        var bitmap = gray.ToBitmapSource();
        byte[] bytes = new byte[12];
        bitmap.CopyPixels(bytes, 12, 0);
        Check(bytes[0] == 0 && bytes[4] == 128 && bytes[8] == 255);
        Near(-1, gray.Samples[0]);
        Throws<NotSupportedException>(() => gray.Save(FilePath("float.png")));
        var overlay = ImageOperations.CompositeOverlay(new PixelImage(1, 1, 1, 32, true, [.5f]), [0, 0, 255, 255]);
        Check(overlay.IsFloat && overlay.Channels == 3);
        Near(1, overlay.Samples[0]);
        Near(0, overlay.Samples[1]);
    }

    private static void NativeHighBitTiff()
    {
        foreach (int channels in new[] { 1, 3, 4 })
        {
            float[] samples = Enumerable.Range(0, 2 * channels).Select(i => i * .1234567f - .25f).ToArray();
            if (channels == 4) samples[3] = .5f;
            string path = FilePath($"native-float-{channels}.tif");
            WriteNativeTiff(path, 2, 1, channels, 32, 3, samples.SelectMany(BitConverter.GetBytes).ToArray());
            PixelImage image;
            try
            {
                image = PixelImage.Load(path);
            }
            catch (NotSupportedException ex) when (channels == 3)
            {
                // WPF does not expose WIC's 96bppRGBFloat pixel format on all Windows versions.
                Console.WriteLine($"  Native RGB96Float explicitly rejected: {ex.Message}");
                using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                continue;
            }
            Same(new PixelImage(2, 1, channels, 32, true, samples), image);
            Console.WriteLine($"  Native float TIFF: {channels} channels loaded exactly");
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        }
        string unsupported = FilePath("native-gray64-float.tif");
        WriteNativeTiff(unsupported, 1, 1, 1, 64, 3, BitConverter.GetBytes(.123456789012345));
        Throws<NotSupportedException>(() => PixelImage.Load(unsupported));
    }

    // A small uncompressed little-endian TIFF fixture avoids relying on WIC's lossy float encoder.
    // Only test data is written; production loading still exclusively uses WIC.
    private static void WriteNativeTiff(string path, int width, int height, int channels, int bits, int sampleFormat, byte[] pixels)
    {
        int entries = channels == 4 ? 12 : 11;
        int extra = 8 + 2 + entries * 12 + 4;
        int bitsOffset = extra;
        if (channels > 1) extra += channels * 2;
        int formatsOffset = extra;
        if (channels > 1) extra += channels * 2;
        int pixelsOffset = extra;
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write((ushort)0x4949);
        writer.Write((ushort)42);
        writer.Write(8);
        writer.Write((ushort)entries);
        void Entry(int tag, int type, int count, int value)
        {
            writer.Write((ushort)tag);
            writer.Write((ushort)type);
            writer.Write(count);
            writer.Write(value);
        }
        Entry(256, 4, 1, width);
        Entry(257, 4, 1, height);
        Entry(258, 3, channels, channels == 1 ? bits : bitsOffset);
        Entry(259, 3, 1, 1);
        Entry(262, 3, 1, channels == 1 ? 1 : 2);
        Entry(273, 4, 1, pixelsOffset);
        Entry(277, 3, 1, channels);
        Entry(278, 4, 1, height);
        Entry(279, 4, 1, pixels.Length);
        Entry(284, 3, 1, 1);
        if (channels == 4) Entry(338, 3, 1, 2); // Unassociated alpha.
        Entry(339, 3, channels, channels == 1 ? sampleFormat : formatsOffset);
        writer.Write(0);
        if (channels > 1)
        {
            for (int c = 0; c < channels; c++) writer.Write((ushort)bits);
            for (int c = 0; c < channels; c++) writer.Write((ushort)sampleFormat);
        }
        writer.Write(pixels);
    }

    private static void SaveFailurePreservesOriginal()
    {
        string path = FilePath("failure-keeps-original.tif");
        var original = Gray();
        original.Save(path);
        byte[] before = File.ReadAllBytes(path);
        var floating = new PixelImage(1, 1, 1, 32, true, [.1234567f]);
        try
        {
            floating.Save(path);
            Same(floating, PixelImage.Load(path));
        }
        catch (NotSupportedException)
        {
            Check(before.SequenceEqual(File.ReadAllBytes(path)), "Failed float save modified original data");
            Same(original, PixelImage.Load(path));
        }
        string locked = FilePath("locked.png");
        original.Save(locked);
        before = File.ReadAllBytes(locked);
        Exception? failure = null;
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try { Rgb().Save(locked); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failure = ex; }
        }
        Check(failure is not null, "Replacing a locked output unexpectedly succeeded");
        Check(before.SequenceEqual(File.ReadAllBytes(locked)), "Failed replacement modified a locked file");
        Check(!Directory.EnumerateFiles(_directory, ".*.tmp").Any());
    }

    private static void Errors()
    {
        Throws<ArgumentOutOfRangeException>(() => new PixelImage(0, 1, 1, 8, false, []));
        Throws<ArgumentOutOfRangeException>(() => new PixelImage(1, -1, 1, 8, false, []));
        Throws<ArgumentOutOfRangeException>(() => new PixelImage(1, 1, 2, 8, false, [0, 0]));
        Throws<ArgumentOutOfRangeException>(() => new PixelImage(1, 1, 1, 12, false, [0]));
        Throws<ArgumentOutOfRangeException>(() => new PixelImage(1, 1, 1, 16, true, [0]));
        Throws<ArgumentException>(() => new PixelImage(1, 1, 1, 8, false, [0, 1]));
        Throws<ArgumentException>(() => new PixelImage(1, 1, 1, 8, false, [256]));
        Throws<ArgumentException>(() => new PixelImage(1, 1, 1, 16, false, [-1]));
        Throws<ArgumentException>(() => new PixelImage(1, 1, 1, 32, true, [float.NaN]));
        Throws<ArgumentNullException>(() => new PixelImage(1, 1, 1, 8, false, null!));
        Throws<OverflowException>(() => new PixelImage(int.MaxValue, 2, 1, 8, false, []));
        var image = Gray();
        Throws<ArgumentOutOfRangeException>(() => image.GetGray(-1, 0));
        Throws<ArgumentOutOfRangeException>(() => image.GetPixel(0, 2));
        Throws<ArgumentOutOfRangeException>(() => image.GetPixel(4, 0));
        Throws<ArgumentOutOfRangeException>(() => ImageOperations.Crop(image, new Int32Rect(0, 0, 0, 1)));
        Throws<ArgumentOutOfRangeException>(() => ImageOperations.Crop(image, new Int32Rect(3, 1, 2, 1)));
        Throws<ArgumentOutOfRangeException>(() => ImageOperations.Crop(image, new Int32Rect(-1, 0, 1, 1)));
        Throws<ArgumentOutOfRangeException>(() => ImageOperations.Resize(image, 0, 1));
        Throws<ArgumentOutOfRangeException>(() => ImageOperations.Resize(image, 1, -1));
        Throws<OverflowException>(() => ImageOperations.Resize(image, int.MaxValue, 2));
        Throws<ArgumentOutOfRangeException>(() => ImageOperations.Adjust(image, 1.01, 1, 1));
        Throws<ArgumentOutOfRangeException>(() => ImageOperations.Adjust(image, double.NaN, 1, 1));
        Throws<ArgumentOutOfRangeException>(() => ImageOperations.Adjust(image, 0, -1, 1));
        Throws<ArgumentOutOfRangeException>(() => ImageOperations.Adjust(image, 0, double.PositiveInfinity, 1));
        Throws<ArgumentOutOfRangeException>(() => ImageOperations.Adjust(image, 0, 1, 0));
        Throws<ArgumentOutOfRangeException>(() => ImageOperations.Adjust(image, 0, 1, double.NaN));
        Throws<ArgumentException>(() => ImageOperations.CompositeOverlay(image, new byte[1]));
        Throws<ArgumentNullException>(() => ImageOperations.CompositeOverlay(image, null!));
        Throws<ArgumentNullException>(() => ImageOperations.Resize(null!, 1, 1));
        Throws<ArgumentOutOfRangeException>(() => ImageOperations.Profile(image, double.NaN, 0, 0, 0));
        Throws<ArgumentOutOfRangeException>(() => ImageOperations.Profile(image, 0, double.PositiveInfinity, 0, 0));
        Throws<ArgumentException>(() => ImageOperations.Profile(image, -double.MaxValue, 0, double.MaxValue, 0));
        Throws<FileNotFoundException>(() => PixelImage.Load(FilePath("nonexistent-image.xyz")));
        Throws<FileNotFoundException>(() => PixelImage.GetFrameCount(FilePath("nonexistent-image.xyz")));
        Throws<ArgumentOutOfRangeException>(() => PixelImage.Load(FilePath("gray16.tif"), -1));
        Throws<ArgumentOutOfRangeException>(() => PixelImage.Load(FilePath("gray16.tif"), 1));
        Throws<ArgumentException>(() => PixelImage.Load(" "));
        Throws<ArgumentException>(() => PixelImage.GetFrameCount(""));
        Throws<NotSupportedException>(() => image.Save(FilePath("unsupported.gif")));
        Throws<ArgumentOutOfRangeException>(() => image.Save(FilePath("invalid.jpg"), 0));
        Throws<ArgumentOutOfRangeException>(() => image.Save(FilePath("invalid.jpg"), 101));
        Throws<DirectoryNotFoundException>(() => image.Save(FilePath("missing-directory/image.tif")));
        string corrupt = FilePath("corrupt.png");
        File.WriteAllBytes(corrupt, [1, 2, 3, 4]);
        Throws<NotSupportedException>(() => PixelImage.Load(corrupt));
        Throws<NotSupportedException>(() => PixelImage.GetFrameCount(corrupt));
        using (File.Open(corrupt, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        Check(!Directory.EnumerateFiles(_directory, ".*.tmp").Any(), "Temporary save files were not cleaned up");
    }
}
