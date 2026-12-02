using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace ImageView.App;

internal static class ShellStartupTest
{
    private static string Output => Environment.GetEnvironmentVariable("IMAGEVIEW_STARTUP_TEST_OUTPUT")
        ?? throw new InvalidOperationException("Startup test requires an output path.");
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    public static async Task Verify(MainWindow window, string[] requested)
    {
        window.SmokeMode = true;
        Check(requested.Length == 1, "Test must pass exactly one image through normal startup.");
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var folder = Path.GetDirectoryName(requested[0])!;
        var expected = Directory.EnumerateFiles(folder).Where(p => new[] { ".png", ".jpg", ".tif" }.Contains(Path.GetExtension(p).ToLowerInvariant())).OrderBy(p => p, FolderImageIndex.FileNameComparer).ToArray();
        Check(expected.Length >= 3, "Test fixture must have at least 3 images.");
        Check(window.Documents.Select(d => d.Path).SequenceEqual(expected, StringComparer.OrdinalIgnoreCase), "Shell startup did not index neighboring images in natural order.");
        Check(window.ActiveDocument?.Path == requested[0], "Shell startup selected the wrong image.");
        Check(window.Documents.All(d => !d.IsLoaded), "Shell startup eagerly loaded original samples.");
        var canvas = window.Canvases.Values.Single();
        canvas.Focus(); Keyboard.Focus(canvas);
        async Task Press(Key key)
        {
            var source = PresentationSource.FromVisual(window)!;
            var focused = Keyboard.FocusedElement as UIElement;
            Check(focused != null && PresentationSource.FromVisual(focused) != null, "Keyboard focus was left on a detached image canvas.");
            focused!.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            await Task.WhenAll(window.Canvases.Values.Select(c => c.DisplayTask));
        }
        int index = Array.IndexOf(expected, requested[0]);
        await Press(Key.Right);
        Check(window.ActiveDocument?.Path == expected[(index + 1) % expected.Length], "Right key did not navigate after shell launch.");
        await Press(Key.Left);
        Check(window.ActiveDocument?.Path == requested[0], "Left key did not return to the original image.");
        await Press(Key.Left);
        Check(window.ActiveDocument?.Path == expected[(index - 1 + expected.Length) % expected.Length], "Left key did not navigate to previous image.");
        File.WriteAllText(Output, JsonSerializer.Serialize(new { passed = true, executable = Environment.ProcessPath, requested = requested[0], folderCount = expected.Length, rightLeftNavigation = true, workingDirectory = Environment.CurrentDirectory }, new JsonSerializerOptions { WriteIndented = true }));
    }
    public static void Fail(Exception exception) => File.WriteAllText(Output, JsonSerializer.Serialize(new { passed = false, error = exception.ToString() }));
}
