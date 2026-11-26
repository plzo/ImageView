using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ImageView.App;

internal static class ViewingPerformanceTest
{
    private static void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    public static async Task Run(MainWindow window, string[] args)
    {
        window.SmokeMode = true;
        string output = SmokeTest.OutputFolder(args);
        Directory.CreateDirectory(output);
        const int width = 4096, height = 3072;
        var pixels = new byte[width * height * 3];
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
        {
            int p = (y * width + x) * 3;
            pixels[p] = (byte)(x / 16); pixels[p + 1] = (byte)(y / 12); pixels[p + 2] = (byte)((x + y) / 24);
        }
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, width * 3);
        string first = Path.Combine(output, "large-01.jpg");
        var encoder = new JpegBitmapEncoder { QualityLevel = 92 }; encoder.Frames.Add(BitmapFrame.Create(source));
        using (var stream = File.Create(first)) encoder.Save(stream);
        var files = new List<string> { first };
        for (int i = 2; i <= 12; i++) { string path = Path.Combine(output, $"large-{i:00}.jpg"); File.Copy(first, path, true); files.Add(path); }
        var ticks = new List<long>();
        var clock = Stopwatch.StartNew();
        var pulse = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(10) };
        pulse.Tick += (_, _) => ticks.Add(clock.ElapsedMilliseconds);
        pulse.Start();
        var openClock = Stopwatch.StartNew();
        await window.OpenFilesAsync(new[] { files[5] });
        long openMs = openClock.ElapsedMilliseconds;
        await Task.Delay(80);
        Check(window.Documents.Count == 12, "打开单张未建立同文件夹图片列表");
        Check(window.Documents.Count(d => d.DisplayBuildCount > 0) == 1, "打开列表解码了所有不可见图片");
        Check(window.ActiveDocument?.Path == files[5], "未停留在用户打开的那张图片");
        window.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, System.Windows.Input.Key.Right) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
        await Task.WhenAll(window.Canvases.Values.Select(c => c.DisplayTask));
        Check(window.ActiveDocument?.Path == files[6], "打开单张后右箭头未切换同文件夹下一张");
        window.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, System.Windows.Input.Key.Left) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
        await Task.WhenAll(window.Canvases.Values.Select(c => c.DisplayTask));
        Check(window.ActiveDocument?.Path == files[5], "左箭头未切换回同文件夹上一张");
        Check(window.Documents.All(d => !d.IsLoaded && d.RawLoadCount == 0), "普通查看加载了原始浮点数组");
        var selected = window.Documents[0];
        await window.SelectDocumentAsync(selected);
        int builds = selected.DisplayBuildCount;
        await window.SelectDocumentAsync(selected);
        Check(selected.DisplayBuildCount == builds, "重建视图未复用缓存");
        var requests = window.Documents.Skip(1).Take(8).Select(d => window.SelectDocumentAsync(d)).ToArray();
        await Task.WhenAll(requests);
        await Task.Delay(180);
        Check(window.ActiveDocument == window.Documents[8], "快速切图被较旧加载覆盖");
        Check(window.Canvases.Keys.Single() == window.ActiveDocument, "最终显示错图");
        Check(window.Canvases.Values.Single().Document?.Width == width, "大图尺寸错误");
        pulse.Stop();
        var gaps = ticks.Zip(ticks.Skip(1), (a, b) => b - a).ToArray();
        File.WriteAllText(Path.Combine(output, "result.json"), JsonSerializer.Serialize(new
        {
            passed = true, dimensions = new { width, height }, files = files.Count, openMs,
            dispatcherTicks = ticks.Count, largestDispatcherGapMs = gaps.DefaultIfEmpty().Max(),
            rawLoads = window.Documents.Sum(d => d.RawLoadCount),
            displayDecodes = window.Documents.Sum(d => d.DisplayBuildCount),
            notes = "Observed on this Windows machine, not a cross-machine FPS guarantee. Raw analysis is not loaded; only visible files are decoded."
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
