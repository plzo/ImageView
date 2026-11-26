using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ImageView.Core;

namespace ImageView.App;

internal static class SmokeTest
{
    private static bool nativeInputAvailable = true;
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr handle, int command);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    public static string OutputFolder(string[] args)
    {
        int index = Array.IndexOf(args, "--output");
        return Path.GetFullPath(index >= 0 && index + 1 < args.Length ? args[index + 1] : Path.Combine(Environment.CurrentDirectory, ".agent-artifacts", "ui-smoke"));
    }
    private static async Task Idle() { await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); await Task.Delay(150); }
    private static void Assert(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private static IEnumerable<T> Descendants<T>(DependencyObject obj) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(obj); i++)
        {
            var child = VisualTreeHelper.GetChild(obj, i);
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }
    private static async Task InvokeButton(Button button)
    {
        for (DependencyObject? parent = button; parent != null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is Expander expander) expander.IsExpanded = true;
        await Idle();
        var peer = new ButtonAutomationPeer(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        await Idle();
    }
    private static async Task Click(Window window, string caption)
    {
        var button = Descendants<Button>(window).First(b => b.IsVisible && b.Content?.ToString() == caption);
        await InvokeButton(button);
    }
    private static async Task ClickNamed(Window window, string name) => await InvokeButton((Button)window.FindName(name));
    private static async Task ClickInGroup(Window window, string caption)
    {
        foreach (var expander in Descendants<Expander>(window)) expander.IsExpanded = true;
        await Idle();
        var button = Descendants<Button>(window).First(b => b.Content?.ToString() == caption);
        await InvokeButton(button);
    }
    private static async Task ChooseTool(Window window, CanvasTool tool)
    {
        var radio = Descendants<RadioButton>(window).First(r => r.Tag?.ToString() == tool.ToString());
        radio.IsChecked = true;
        await Idle();
    }
    private static async Task Drag(ImageCanvas canvas, Point from, Point to)
    {
        var window = Window.GetWindow(canvas);
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        ShowWindow(handle, 9); SetForegroundWindow(handle); window.Activate();
        await Idle();
        var a = canvas.PointToScreen(canvas.ToScreen(from));
        var b = canvas.PointToScreen(canvas.ToScreen(to));
        bool moved = SetCursorPos((int)a.X, (int)a.Y); await Task.Delay(300);
        if (!moved)
        {
            nativeInputAvailable = false;
            canvas.SimulatePointerDrag(from, to);
            await Idle(); return;
        }
        File.AppendAllText(Path.Combine(OutputFolder(Environment.GetCommandLineArgs()), "input.txt"), $"start={a} end={b} window={window.Left},{window.Top} active={window.IsActive} canvasEnabled={canvas.IsEnabled} mouse={System.Windows.Input.Mouse.GetPosition(canvas)} over={System.Windows.Input.Mouse.DirectlyOver} center={canvas.Center} zoom={canvas.Zoom}\n");
        var actual = canvas.PointToScreen(System.Windows.Input.Mouse.GetPosition(canvas));
        if ((actual - a).Length > 8)
        {
            nativeInputAvailable = false;
            canvas.SimulatePointerDrag(from, to); await Idle(); return;
        }
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); await Task.Delay(100);
        for (int i = 1; i <= 8; i++)
        {
            SetCursorPos((int)(a.X + (b.X - a.X) * i / 8), (int)(a.Y + (b.Y - a.Y) * i / 8));
            await Task.Delay(30);
        }
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); await Idle();
        File.AppendAllText(Path.Combine(OutputFolder(Environment.GetCommandLineArgs()), "input.txt"), $"after visible={canvas.IsVisible} analysis={canvas.AnalysisEnabled} enabled={canvas.IsEnabled} tool={canvas.Tool} actual={canvas.PointToScreen(System.Windows.Input.Mouse.GetPosition(canvas))} image={canvas.ToImage(System.Windows.Input.Mouse.GetPosition(canvas))} center={canvas.Center} screenOrigin={canvas.PointToScreen(new Point())} source={PresentationSource.FromVisual(canvas) != null} over={System.Windows.Input.Mouse.DirectlyOver}\n");
    }
    private static void Screenshot(Window window, string path)
    {
        window.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path); encoder.Save(stream);
    }
    public static async Task Run(MainWindow window, string[] args)
    {
        string output = OutputFolder(args); Directory.CreateDirectory(output);
        window.SmokeMode = true;
        window.WindowState = WindowState.Normal; window.Left = 16; window.Top = 16; window.Topmost = true;
        using var watchdog = new System.Threading.Timer(_ => Environment.Exit(124), null, TimeSpan.FromSeconds(60), System.Threading.Timeout.InfiniteTimeSpan);
        const int w = 640, h = 480;
        var gray = new float[w * h]; var rgb = new float[w * h * 3];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            double r = Math.Sqrt(Math.Pow((x - 310) / 210.0, 2) + Math.Pow((y - 240) / 160.0, 2));
            double ripples = (Math.Sin(x / 17.0 + Math.Sin(y / 31.0) * 2) + 1) / 2;
            double value = Math.Clamp(.12 + .6 * Math.Exp(-r * r * 2) + .18 * ripples, 0, 1);
            gray[y * w + x] = (float)Math.Round(value * 65535);
            int p = (y * w + x) * 3;
            rgb[p] = (float)(32 + value * 150); rgb[p + 1] = (float)(40 + value * 190); rgb[p + 2] = (float)(70 + value * 175);
        }
        string g = Path.Combine(output, "原始样本_16bit.tif"), c = Path.Combine(output, "彩色样本.png");
        new PixelImage(w, h, 1, 16, false, gray).Save(g);
        new PixelImage(w, h, 3, 8, false, rgb).Save(c);
        await Idle(); window.Activate();
        Screenshot(window, Path.Combine(output, "01-welcome.png"));
        Assert(!window.AdvancedEnabled, "启动时不应打开高级工具");
        Assert(((Menu)window.FindName("AdvancedMenu")).Visibility == Visibility.Collapsed, "普通模式菜单未折叠");
        Assert(((FrameworkElement)window.FindName("InformationBar")).Visibility == Visibility.Collapsed, "初始信息栏未折叠");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await window.OpenFilesAsync(new[] { g, c }); await Idle();
        var ordinaryOpenMs = watch.ElapsedMilliseconds;
        Assert(window.Documents.Count == 2, "实际窗口未打开两张图像");
        Assert(window.Documents.All(d => !d.IsLoaded), "普通查看不应分配原始像素数组");
        Assert(window.Documents[0].DisplayBuildCount == 0, "普通打开不应解码不可见图像");
        Screenshot(window, Path.Combine(output, "02-simple-view.png"));
        await window.SelectDocumentAsync(window.Documents[0]); await Idle();
        Assert(!window.Canvases.Values.Single().AnalysisEnabled, "普通模式不应分析鼠标像素");
        var originalDisplayBuilds = window.Documents[0].DisplayBuildCount;
        var pointerScreen = window.Canvases.Values.Single().PointToScreen(new Point(300, 300));
        SetCursorPos((int)pointerScreen.X, (int)pointerScreen.Y); await Idle();
        Assert(window.Documents[0].DisplayBuildCount == originalDisplayBuilds, "悬停不能重新构建显示缓存");
        await ClickNamed(window, "RotateLeftButton"); while (window.IsBusy) await Task.Delay(25);
        Assert(!window.AdvancedEnabled && window.ActiveDocument!.Width == h && window.ActiveDocument.Height == w, "普通模式逆时针旋转失败");
        await ClickNamed(window, "RotateRightButton"); while (window.IsBusy) await Task.Delay(25);
        Assert(window.ActiveDocument!.Width == w && window.ActiveDocument.Height == h, "普通模式顺时针旋转失败");
        await ClickNamed(window, "CropButton"); await Idle();
        await Click(window, "取消");
        Assert(window.Canvases[window.ActiveDocument].Tool == CanvasTool.Pan, "取消裁剪未恢复查看模式");
        await ClickNamed(window, "CropButton"); await Idle();
        var quickCanvas = window.Canvases[window.ActiveDocument]; quickCanvas.Fit(); await Idle();
        await Drag(quickCanvas, new(80, 60), new(560, 420));
        Assert(quickCanvas.CropSelection.HasValue, "普通模式裁剪选区失败");
        Screenshot(window, Path.Combine(output, "02-quick-crop.png"));
        await Click(window, "确认裁剪"); while (window.IsBusy) await Task.Delay(25);
        Assert(!window.AdvancedEnabled && window.ActiveDocument.Width < w, "普通模式裁剪未应用");
        // Undo quick edits before checking original-precision analysis below.
        window.ActiveDocument.Undo(); window.ActiveDocument.Undo(); window.ActiveDocument.Undo();
        quickCanvas.Refresh(); await quickCanvas.DisplayTask;
        Assert(((TextBlock)window.FindName("ResolutionLabel")).Text.Contains("px") && ((TextBlock)window.FindName("ResolutionLabel")).Text.Contains("B"), "普通模式未显示分辨率/文件大小");
        Assert(WindowTheme.IsDark(window), "DWM 深色标题栏未启用");
        await Click(window, "高级工具");
        Screenshot(window, Path.Combine(output, "02-advanced-minimal.png"));
        while (window.Documents[0].IsLoaded == false) await Task.Delay(25);
        await Idle();
        Assert(window.AdvancedEnabled && ((Menu)window.FindName("AdvancedMenu")).Visibility == Visibility.Visible, "高级菜单未展开");
        foreach (var (caption, name) in new[] { ("图片列表", "LibraryPanel"), ("工具侧栏", "ToolsPanel"), ("底部剖面", "ProfilePanel"), ("信息栏", "InformationBar") })
        {
            var panel = (FrameworkElement)window.FindName(name);
            if (panel.Visibility == Visibility.Collapsed) await Click(window, caption);
            await Click(window, caption); Assert(panel.Visibility == Visibility.Collapsed, caption + "不能收起");
            await Click(window, caption); Assert(panel.Visibility == Visibility.Visible, caption + "不能恢复");
        }
        Assert(Descendants<CheckBox>((FrameworkElement)window.FindName("FileList")).All(c => c.IsChecked != true), "图片不应默认勾选");
        var compare = (CheckBox)window.FindName("CompareToggle"); compare.IsChecked = true; await Idle();
        Assert(window.Canvases.Count == 0, "未勾选不应自动选择对比图片");
        foreach (var checkbox in Descendants<CheckBox>((FrameworkElement)window.FindName("FileList")).ToArray())
        {
            checkbox.IsChecked = true;
            checkbox.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Idle();
        }
        await Task.WhenAll(window.Canvases.Values.Select(c => c.DisplayTask));
        Assert(window.Canvases.Count == 2, "对比模式未展示两个画布");
        // Let raw-load and panel-rebuild continuations complete before native input.
        for (int i = 0; i < 40 && window.Canvases.Values.Any(c => !c.AnalysisEnabled); i++) await Task.Delay(25);
        Assert(window.Canvases.Values.All(c => c.AnalysisEnabled), "对比画布未启用原始像素检查");
        await Idle();
        var inspector = (TextBlock)window.FindName("PixelReadout");
        var firstCanvas = window.Canvases[window.ActiveDocument!];
        var windowHandle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        ShowWindow(windowHandle, 9); SetForegroundWindow(windowHandle); window.Activate(); await Idle();
        await ChooseTool(window, CanvasTool.Pan);
        var beforePan = firstCanvas.Center;
        await Drag(firstCanvas, new(260, 210), new(300, 240));
        if (!inspector.Text.Contains("Gray") || !inspector.Text.Contains("R ")) Screenshot(window, Path.Combine(output, "pixel-failure.png"));
        Assert(inspector.Text.Contains("Gray") && inspector.Text.Contains("R "), "平移悬停未同时显示原始灰度和RGB: " + inspector.Text);
        Assert((firstCanvas.Center - beforePan).Length > 5, "实际鼠标平移失败");
        Assert(window.Canvases.Values.All(p => (p.Center - firstCanvas.Center).Length < .001), "同步平移失败");
        firstCanvas.Fit(); await Idle();
        await ChooseTool(window, CanvasTool.Profile);
        var canvas = window.Canvases[window.ActiveDocument!];
        await Drag(canvas, new(70, 200), new(560, 290));
        var chart = (ProfileChart)window.FindName("Chart");
        Assert(chart.Samples.Count > 100, "鼠标拖动未生成实际灰度剖面");
        Assert(chart.Samples.Max(s => s.Gray) > 255, "16位剖面被错误降到8位");
        window.ExportProfile(Path.Combine(output, "profile.csv"));
        canvas.ZoomBy(1.25); await Idle();
        Assert(window.Canvases.Values.All(p => Math.Abs(p.Zoom - canvas.Zoom) < .00001 && p.Center == canvas.Center), "同步缩放/平移失败");
        var compareHover = canvas.PointToScreen(canvas.ToScreen(new(300, 240)));
        SetCursorPos((int)compareHover.X, (int)compareHover.Y); await Idle();
        Screenshot(window, Path.Combine(output, "02-compare-profile.png"));
        await ChooseTool(window, CanvasTool.Rectangle);
        await Drag(canvas, new(180, 130), new(400, 340));
        Assert(window.ActiveDocument!.State.Annotations.Count == 1, "实际鼠标拖动未生成标注");
        await ClickNamed(window, "UndoButton");
        Assert(window.ActiveDocument.State.Annotations.Count == 0, "撤销标注失败");
        await ClickNamed(window, "RedoButton");
        Assert(window.ActiveDocument.State.Annotations.Count == 1, "重做标注失败");
        compare.IsChecked = false; await Idle();
        canvas = window.Canvases[window.ActiveDocument]; canvas.Fit(); await Idle();
        foreach (var expander in Descendants<Expander>(window).Where(e => e.Header?.ToString() == "亮度与对比度")) expander.IsExpanded = true;
        var brightness = (Slider)window.FindName("BrightnessSlider"); brightness.Value = 12;
        await Task.Delay(400); await Idle(); await Click(window, "应用增强");
        while (window.IsBusy) await Task.Delay(100);
        Assert(window.ActiveDocument.State.Image.BitsPerChannel == 16, "增强丢失16位精度");
        await ClickNamed(window, "CropButton");
        await Drag(canvas, new(80, 60), new(560, 420));
        Assert(canvas.CropSelection.HasValue, "鼠标拖动未产生裁剪选区");
        await Click(window, "确认裁剪"); while (window.IsBusy) await Task.Delay(100);
        Assert(window.ActiveDocument.State.Image.Width < w, "裁剪未应用");
        await window.EditAsync(img => ImageOperations.Resize(img, 320, 240), "尺寸缩放");
        await ClickInGroup(window, "水平翻转"); while (window.IsBusy) await Task.Delay(100);
        string saved = Path.Combine(output, "edited_16bit.tif");
        await window.SaveToAsync(saved); await Idle();
        Assert(File.Exists(saved), "另存为失败");
        var reloaded = PixelImage.Load(saved);
        Assert(reloaded.Width == 320 && reloaded.Height == 240 && reloaded.BitsPerChannel == 16, "编辑保存重读尺寸或精度错误");
        Screenshot(window, Path.Combine(output, "03-edited.png"));
        await Click(window, "退出高级");
        Assert(!window.AdvancedEnabled && window.Canvases.Values.All(c => c.Tool == CanvasTool.Pan && !c.AnalysisEnabled), "退出高级后未恢复轻量平移模式");
        File.WriteAllText(Path.Combine(output, "result.json"), JsonSerializer.Serialize(new
        {
            passed = true, entrypoint = Environment.ProcessPath, actualWindow = true, nativeMouseDrags = nativeInputAvailable, gestureDriver = nativeInputAvailable ? "Windows native mouse" : "production gesture handlers (native desktop input unavailable)", ordinaryOpenMs,
            simpleMode = "no raw sample load; hidden menu and panels; cached display",
            checks = new[] { "ordinary-rotate-both-directions", "ordinary-crop-confirm-cancel", "resolution-file-size", "dark-native-caption", "unchecked-by-default", "manual-compare-selection", "open", "compare", "same-coordinate-pixel-values", "native-mouse-pan", "16bit-profile-mouse-drag", "CSV", "synchronized-view", "annotation-mouse-drag", "undo", "redo", "brightness-apply", "crop-mouse-drag", "resize", "flip", "16bit-save-reload" },
            outputImage = new { reloaded.Width, reloaded.Height, reloaded.BitsPerChannel, reloaded.Channels }
        }, new JsonSerializerOptions { WriteIndented = true }));
        foreach (var doc in window.Documents) doc.MarkSaved();
    }
}
