using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ImageView.Core;
using Microsoft.Win32;

namespace ImageView.App;

public partial class MainWindow : Window
{
    private readonly List<ImageDocument> documents = new();
    private readonly HashSet<ImageDocument> compareSelection = new();
    private readonly Dictionary<ImageDocument, ImageCanvas> canvases = new();
    private readonly Dictionary<ImageDocument, Border> frames = new();
    private ImageDocument? active;
    private CanvasTool tool = CanvasTool.Pan;
    private Color annotationColor = (Color)ColorConverter.ConvertFromString("#FFB454");
    private double strokeWidth = 2, fontSize = 24;
    private bool ready, rebuilding, busy, suppressAdjustment;
    private int previewGeneration;
    private readonly DispatcherTimer adjustmentTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private readonly DispatcherTimer slideTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private ImageDocument? profileDocument;
    internal bool SmokeMode { get; set; }
    private WindowState previousWindowState;
    private bool fullScreen;
    public IReadOnlyList<ImageDocument> Documents => documents;
    public ImageDocument? ActiveDocument => active;
    public IReadOnlyDictionary<ImageDocument, ImageCanvas> Canvases => canvases;
    public bool IsBusy => busy;

    public MainWindow()
    {
        SourceInitialized += (_, _) => WindowTheme.Apply(this);
        InitializeComponent();
        ready = true;
        Loaded += (_, _) => CheckAssociationPath();
        UpdatePanelLayout();
        adjustmentTimer.Tick += async (_, _) => { adjustmentTimer.Stop(); await PreviewAdjustmentAsync(); };
        slideTimer.Tick += (_, _) => { if (!busy) Navigate(1); };
        Chart.SampleSelected += sample =>
        {
            if (profileDocument != null && canvases.TryGetValue(profileDocument, out var c))
            {
                c.Crosshair = new(sample.X, sample.Y); c.InvalidateVisual();
                UpdatePixelReadout(new(sample.X, sample.Y));
            }
        };
    }
    private ImageCanvas? CurrentCanvas => active != null && canvases.TryGetValue(active, out var c) ? c : null;
    private static readonly HashSet<string> Supported = new(StringComparer.OrdinalIgnoreCase) { ".tif", ".tiff", ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".wdp", ".jxr", ".ico" };
    private void Status(string text) => StatusText.Text = text;
    private void Error(Exception ex)
    {
        if (SmokeMode) throw new InvalidOperationException("UI 操作失败", ex);
        MessageBox.Show(this, ex.Message, "操作未完成", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    public async void OpenPaths(IEnumerable<string> paths) => await OpenFilesAsync(paths);
    public async Task OpenFilesAsync(IEnumerable<string> paths)
    {
        if (busy) return;
        EndQuickCrop();
        var files = paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length == 0) return;
        var errors = new List<string>();
        busy = true; Status("正在读取图像…");
        try
        {
            string? requested = files.Length == 1 ? files[0] : null;
            string[] indexed = files;
            string? newFolder = requested == null ? null : Path.GetDirectoryName(requested);
            if (newFolder != null && documents.Any(d => !string.Equals(Path.GetDirectoryName(d.Path), newFolder, StringComparison.OrdinalIgnoreCase)))
            {
                if (documents.Any(d => d.Dirty) && !ConfirmDiscard("切换文件夹会关闭当前图片列表，并放弃未保存的修改。是否继续？")) return;
                documents.Clear(); compareSelection.Clear(); active = null;
            }
            if (requested != null)
            {
                try { indexed = await Task.Run(() => FolderImageIndex.FindNeighbors(requested, Supported)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status("无法列举同目录图片，将只打开当前文件。"); }
            }
            foreach (var path in indexed)
            {
                var existing = documents.FirstOrDefault(d => string.Equals(d.Path, path, StringComparison.OrdinalIgnoreCase) && d.FrameIndex == 0);
                if (existing != null) { active = existing; continue; }
                try
                {
                    var doc = new ImageDocument(path);
                    documents.Add(doc); active = doc;
                }
                catch (Exception ex) { errors.Add($"{Path.GetFileName(path)}：{ex.Message}"); }
            }
            if (requested != null)
            {
                active = documents.FirstOrDefault(d => string.Equals(d.Path, requested, StringComparison.OrdinalIgnoreCase) && d.FrameIndex == 0) ?? active;
                documents.Sort((a, b) => FolderImageIndex.FileNameComparer.Compare(a.Path, b.Path));
            }
            if (CompareToggle.IsChecked == true) CompareToggle.IsChecked = false;
            ResetPreview(); ClearProfile(); RefreshLibrary(); BuildViewports();
            await Task.WhenAll(canvases.Values.Select(c => c.DisplayTask));
            if (AdvancedEnabled) await EnsureVisibleAnalysisAsync();
            Status($"已打开 {documents.Count} 张图片" + (errors.Count > 0 ? $"；{errors.Count} 个文件读取失败" : " · 滚轮缩放，中键平移"));
        }
        finally
        {
            busy = false; IsEnabled = true;
            if (CurrentCanvas is { } canvas) { canvas.Focus(); Keyboard.Focus(canvas); }
        }
        if (errors.Count > 0) MessageBox.Show(this, string.Join("\n", errors.Take(12)), "部分图像未打开", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "打开图片（可多选）", Multiselect = true, Filter = "图片文件|*.tif;*.tiff;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.wdp;*.jxr;*.ico|所有文件|*.*" };
        if (dialog.ShowDialog(this) == true) OpenPaths(dialog.FileNames);
    }
    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "打开图片文件夹（不递归子文件夹）" };
        if (dialog.ShowDialog(this) == true)
        {
            try { OpenPaths(Directory.EnumerateFiles(dialog.FolderName).Where(p => Supported.Contains(Path.GetExtension(p))).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray()); }
            catch (Exception ex) { Error(ex); }
        }
    }
    private void Window_DragOver(object sender, DragEventArgs e) { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; }
    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        try { OpenPaths(paths.SelectMany(p => Directory.Exists(p) ? Directory.EnumerateFiles(p).Where(f => Supported.Contains(Path.GetExtension(f))) : new[] { p }).ToArray()); }
        catch (Exception ex) { Error(ex); }
    }
    private void RefreshLibrary()
    {
        rebuilding = true;
        FileList.Items.Clear();
        if (!libraryVisible)
        {
            LibraryCount.Text = $"{documents.Count} 张图片";
            rebuilding = false; UpdateInfo(); return;
        }
        foreach (var doc in documents)
        {
            var check = new CheckBox { IsChecked = compareSelection.Contains(doc), Tag = doc, ToolTip = "勾选加入对比（最多四张）", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var row = new DockPanel { LastChildFill = true, ToolTip = doc.Path };
            DockPanel.SetDock(check, Dock.Left);
            row.Children.Add(check);
            row.Children.Add(new TextBlock { Text = doc.DisplayName, TextWrapping = TextWrapping.Wrap, MaxWidth = 130, VerticalAlignment = VerticalAlignment.Center });
            check.Click += (_, e) =>
            {
                e.Handled = true;
                if (check.IsChecked == true)
                {
                    if (compareSelection.Count >= 4) { check.IsChecked = false; Status("最多对比四张图片，请先取消其他图片的勾选。"); return; }
                    compareSelection.Add(doc);
                }
                else compareSelection.Remove(doc);
                LibraryCount.Text = $"{documents.Count} 张图片 · {compareSelection.Count} 张待对比";
                if (CompareToggle.IsChecked == true) { BuildViewports(); _ = EnsureVisibleAnalysisAsync(); }
            };
            var item = new ListBoxItem { Content = row, Tag = doc };
            FileList.Items.Add(item);
            if (doc == active) FileList.SelectedItem = item;
        }
        LibraryCount.Text = $"{documents.Count} 张图片 · {compareSelection.Count} 张待对比";
        rebuilding = false;
        UpdateInfo();
    }
    private void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (rebuilding || FileList.SelectedItem is not ListBoxItem { Tag: ImageDocument doc }) return;
        SelectDocument(doc);
    }
    public void SelectDocument(ImageDocument doc) => _ = SelectDocumentAsync(doc);
    public async Task SelectDocumentAsync(ImageDocument doc)
    {
        if (busy || !documents.Contains(doc)) return;
        var generation = ++selectionGeneration;
        EndQuickCrop();
        if (active != doc) ResetPreview();
        active = doc;
        ClearProfile();
        if (CompareToggle.IsChecked == true && !compareSelection.Contains(doc)) CompareToggle.IsChecked = false;
        RefreshLibrary(); BuildViewports();
        await Task.WhenAll(canvases.Values.Select(c => c.DisplayTask));
        if (generation == selectionGeneration)
        {
            if (CurrentCanvas is { } canvas) { canvas.Focus(); Keyboard.Focus(canvas); }
            if (AdvancedEnabled) await EnsureVisibleAnalysisAsync();
        }
    }
    private void BuildViewports()
    {
        if (!ready) return;
        var views = canvases.ToDictionary(p => p.Key, p => (p.Value.Zoom, p.Value.Center, p.Value.IsFitToWindow));
        foreach (var pair in canvases) pair.Value.Detach();
        canvases.Clear(); frames.Clear(); Viewports.Children.Clear(); Viewports.RowDefinitions.Clear(); Viewports.ColumnDefinitions.Clear();
        var visible = CompareToggle.IsChecked == true ? documents.Where(compareSelection.Contains).Take(4).ToArray() : active == null ? Array.Empty<ImageDocument>() : new[] { active };
        long cacheBudget = 0;
        var keepCached = documents.Where(d => !visible.Contains(d) && d.Width > 0).OrderBy(d => Math.Abs(documents.IndexOf(d) - documents.IndexOf(active!)));
        foreach (var doc in keepCached)
        {
            cacheBudget += doc.ViewingCacheBytes;
            if (cacheBudget > 96L * 1024 * 1024) doc.ReleaseViewingCache();
        }
        Welcome.Visibility = documents.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (visible.Length == 0)
        {
            if (documents.Count == 0) return;
            Viewports.Children.Add(new TextBlock { Text = "请在左侧勾选要对比的图片", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.LightGray }); return;
        }
        if (active == null || !visible.Contains(active)) { active = visible[0]; RefreshLibrary(); }
        int cols = visible.Length > 1 ? 2 : 1;
        int rows = visible.Length > 2 ? 2 : 1;
        for (int i = 0; i < cols; i++) Viewports.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < rows; i++) Viewports.RowDefinitions.Add(new RowDefinition());
        for (int i = 0; i < visible.Length; i++)
        {
            var doc = visible[i];
            var border = new Border { BorderThickness = new Thickness(AdvancedEnabled ? 1 : 0), Margin = new Thickness(AdvancedEnabled ? 3 : 0), CornerRadius = new CornerRadius(3) };
            var panel = new DockPanel();
            var title = new TextBlock { Text = doc.DisplayName, Padding = new Thickness(9, 7, 9, 7), Background = new SolidColorBrush(Color.FromRgb(31, 37, 46)), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = doc.Path, Visibility = AdvancedEnabled ? Visibility.Visible : Visibility.Collapsed };
            DockPanel.SetDock(title, Dock.Top); panel.Children.Add(title);
            var canvas = new ImageCanvas { Tool = AdvancedEnabled && doc.IsLoaded ? tool : CanvasTool.Pan, AnalysisEnabled = AdvancedEnabled && toolsVisible && doc.IsLoaded, AnnotationColor = annotationColor, StrokeWidth = strokeWidth, AnnotationFontSize = fontSize };
            canvas.Activated += c =>
            {
                if (active != c.Document) { ResetPreview(); ClearProfile(); active = c.Document; RefreshLibrary(); UpdateBorders(); }
            };
            canvas.ViewChanged += c =>
            {
                if (SyncToggle.IsChecked == true && CompareToggle.IsChecked == true)
                    foreach (var peer in canvases.Values.Where(p => p != c)) peer.SetView(c.Zoom, c.Center);
                if (HasAdjustment) { previewGeneration++; adjustmentTimer.Stop(); adjustmentTimer.Start(); }
                ZoomLabel.Content = $"{c.Zoom * 100:0.#}%";
            };
            canvas.PointerChanged += (c, point) => UpdatePixelReadout(point, c.Document);
            canvas.ProfileCompleted += (c, start, end) => ShowProfile(c.Document!, start, end);
            canvas.CropCompleted += (_, rect) => { CropInfo.Text = $"选区 ({rect.X:0}, {rect.Y:0}) · {rect.Width:0} × {rect.Height:0}"; QuickCropHint.Text = $"{rect.Width:0} × {rect.Height:0} px"; };
            canvas.AnnotationCompleted += (c, annotation) => { ResetPreview(); c.Document!.Add(annotation); RefreshAfterEdit(false); };
            canvas.TextRequested += (c, point) =>
            {
                var text = Dialogs.Prompt(this, "添加文字", "输入标注文字（当前字号以图像像素为单位）", "");
                if (!string.IsNullOrWhiteSpace(text)) { ResetPreview(); c.Document!.Add(new(CanvasTool.Text, point, point, annotationColor, strokeWidth, text, fontSize)); RefreshAfterEdit(false); }
            };
            canvas.DisplayReady += c => { if (c.Document == active) UpdateInfo(); };
            canvas.DisplayFailed += (c, ex) => { Status("图像读取失败：" + ex.Message); if (c.Document == active) Error(ex); };
            panel.Children.Add(canvas); border.Child = panel;
            Grid.SetRow(border, i / cols); Grid.SetColumn(border, i % cols);
            Viewports.Children.Add(border); canvases.Add(doc, canvas); frames.Add(doc, border);
            canvas.SetDocument(doc);
            if (views.TryGetValue(doc, out var view)) canvas.RestoreView(view.Zoom, view.Center, view.IsFitToWindow);
        }
        UpdateBorders();
        Dispatcher.BeginInvoke(() =>
        {
            // Initial layout must complete before fitting. Restore existing views when possible.
            foreach (var pair in canvases) if (!views.ContainsKey(pair.Key)) pair.Value.Fit();
            SyncCurrentView(); UpdateInfo();
        }, DispatcherPriority.Loaded);
    }
    private void UpdateBorders()
    {
        foreach (var pair in frames) pair.Value.BorderBrush = new SolidColorBrush(pair.Key == active ? Color.FromRgb(81, 155, 242) : Color.FromRgb(48, 56, 69));
    }
    private void UpdateInfo()
    {
        if (!ready) return;
        ImageInfo.Text = active == null ? "" : $"{active.Width} × {active.Height}  ·  {active.DisplayFormat}";
        ResolutionLabel.Text = active?.Width > 0 ? $"{active.Width} × {active.Height} px · {FormatFileSize(active.FileSizeBytes)}" : "";
        ResolutionLabel.ToolTip = active == null ? null : $"当前图像尺寸：{active.Width} × {active.Height} 像素\n源文件大小：{active.FileSizeBytes:N0} 字节（编辑后尚未导出的大小不包含在此值中）";
        QuickSaveButton.Visibility = active?.Dirty == true ? Visibility.Visible : Visibility.Collapsed;
        CropButton.IsEnabled = RotateLeftButton.IsEnabled = RotateRightButton.IsEnabled = active != null;
        CompactName.Text = active?.DisplayName ?? "ImageView";
        Title = "ImageView · " + (active?.DisplayName ?? "图片查看器");
        if (CurrentCanvas != null) ZoomLabel.Content = $"{CurrentCanvas.Zoom * 100:0.#}%";
    }
    private void UpdatePixelReadout(Point? point, ImageDocument? sourceDocument = null)
    {
        if (!AdvancedEnabled || !toolsVisible) return;
        if (!point.HasValue) { lastPixelX = lastPixelY = int.MinValue; foreach (var c in canvases.Values) { c.Crosshair = null; c.InvalidateVisual(); } PixelReadout.Text = "将鼠标悬停到图像上\n实时查看原始像素值"; return; }
        int x = (int)Math.Floor(point.Value.X), y = (int)Math.Floor(point.Value.Y);
        var tick = Environment.TickCount64;
        if (x == lastPixelX && y == lastPixelY || tick - lastPixelTick < 16) return;
        lastPixelX = x; lastPixelY = y; lastPixelTick = tick;
        var text = new StringBuilder($"X {x}  Y {y}\n");
        var sources = CompareToggle.IsChecked == true ? canvases.Keys.ToArray() : active == null ? Array.Empty<ImageDocument>() : new[] { active };
        foreach (var doc in sources)
        {
            if (!doc.IsLoaded) { text.AppendLine("原始数据正在加载…"); continue; }
            var img = doc.State.Image;
            if (sources.Length > 1) text.AppendLine((doc == sourceDocument ? "▶ " : "") + ShortName(doc.DisplayName));
            if (x < 0 || y < 0 || x >= img.Width || y >= img.Height) { text.AppendLine("— 超出图像范围"); continue; }
            var values = img.GetPixel(x, y);
            if (img.Channels == 1) text.AppendLine($"Gray {values[0]:0.###}");
            else
            {
                text.AppendLine($"R {values[0]:0.###}  G {values[1]:0.###}");
                text.AppendLine($"B {values[2]:0.###}" + (img.Channels == 4 ? $"  A {values[3]:0.###}" : ""));
                text.AppendLine($"灰度 {img.GetGray(x, y):0.###}");
            }
        }
        PixelReadout.Text = text.ToString().TrimEnd();
        foreach (var c in canvases.Values) { c.Crosshair = point; c.InvalidateVisual(); }
    }
    private static string ShortName(string value) => value.Length > 21 ? value[..18] + "…" : value;
    private async void Compare_Changed(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        if (CompareToggle.IsChecked == true) { libraryVisible = true; UpdatePanelLayout(); }
        EndQuickCrop();
        ResetPreview(); ClearProfile(); BuildViewports(); await EnsureVisibleAnalysisAsync();
    }
    private void Sync_Changed(object sender, RoutedEventArgs e) { if (ready) SyncCurrentView(); }
    private void SyncCurrentView()
    {
        if (SyncToggle.IsChecked == true && CompareToggle.IsChecked == true && CurrentCanvas is { } current)
            foreach (var peer in canvases.Values.Where(c => c != current)) peer.SetView(current.Zoom, current.Center);
    }
    private void Tool_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string name } && Enum.TryParse<CanvasTool>(name, out var value))
        {
            tool = value;
            foreach (var c in canvases.Values) c.Tool = AdvancedEnabled && c.Document?.IsLoaded == true ? value : CanvasTool.Pan;
            if (ready && value == CanvasTool.Profile && AdvancedEnabled) { profileVisible = true; UpdatePanelLayout(); }
            if (ready) Status(value == CanvasTool.Profile ? "在图像上按住左键拖出直线；曲线使用当前图像的原始灰度值。" : value == CanvasTool.Crop ? "在图像上拖出裁剪选区，再点击「应用裁剪」；原图文件不受影响。" : "当前工具：" + ((RadioButton)sender).Content);
        }
    }
    private void Color_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string hex }) SetColor(hex);
    }
    private void SetColor(string hex)
    {
        try { annotationColor = (Color)ColorConverter.ConvertFromString(hex); ColorValue.Text = hex.ToUpperInvariant(); foreach (var c in canvases.Values) c.AnnotationColor = annotationColor; }
        catch { MessageBox.Show(this, "请输入 #RRGGBB 或 #AARRGGBB 形式的颜色值。", "颜色格式错误"); }
    }
    private void CustomColor_Click(object sender, RoutedEventArgs e)
    {
        var hex = Dialogs.Prompt(this, "自定义标注颜色", "输入 HEX 颜色，如 #FFB454；可用 #AARRGGBB 设置透明度", ColorValue.Text);
        if (hex != null) SetColor(hex);
    }
    private void AnnotationOptions_Changed(object sender, RoutedEventArgs e)
    {
        if (double.TryParse(StrokeInput.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var width) && double.IsFinite(width) && width >= .25 && width <= 100) strokeWidth = width;
        if (double.TryParse(FontInput.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var size) && double.IsFinite(size) && size >= 6 && size <= 1000) fontSize = size;
        StrokeInput.Text = strokeWidth.ToString(CultureInfo.InvariantCulture); FontInput.Text = fontSize.ToString(CultureInfo.InvariantCulture);
        foreach (var c in canvases.Values) { c.StrokeWidth = strokeWidth; c.AnnotationFontSize = fontSize; }
    }
    private void ClearAnnotations_Click(object sender, RoutedEventArgs e)
    {
        if (active == null || !active.IsLoaded || active.State.Annotations.Count == 0) return;
        ResetPreview(); active.Commit(active.State.Image, Array.Empty<Annotation>()); RefreshAfterEdit(false);
    }
    private void Fit_Click(object sender, RoutedEventArgs e) => CurrentCanvas?.Fit();
    private void Actual_Click(object sender, RoutedEventArgs e) { if (CurrentCanvas is { } c) c.SetView(1, c.Center, true); }
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => CurrentCanvas?.ZoomBy(1.25);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => CurrentCanvas?.ZoomBy(.8);

    public async Task EditAsync(Func<PixelImage, PixelImage> operation, string label, bool fit = true)
    {
        if (active == null || busy) return;
        var doc = active;
        busy = true; IsEnabled = false; Status("正在" + label + "…");
        try
        {
            if (!await EnsureActiveDataAsync()) return;
            ResetPreview();
            var source = ImageDocument.Flatten(doc.State);
            var result = await Task.Run(() => operation(source));
            doc.Commit(result, Array.Empty<Annotation>());
            RefreshAfterEdit(fit); Status(label + "完成 · 可撤销 · 点击「另存为」保存结果");
        }
        catch (Exception ex) { Error(ex); }
        finally { busy = false; IsEnabled = true; }
    }
    private void RefreshAfterEdit(bool fit)
    {
        foreach (var c in canvases.Values) { c.Refresh(); c.ClearSelections(); }
        if (AdvancedEnabled) _ = EnsureVisibleAnalysisAsync();
        ClearProfile(); RefreshLibrary();
        if (fit) CurrentCanvas?.Fit();
        // Update viewport captions without replacing views.
        foreach (var pair in frames)
            if (pair.Value.Child is DockPanel panel && panel.Children[0] is TextBlock title) title.Text = pair.Key.DisplayName;
        UpdateInfo();
    }
    private async void Crop_Click(object sender, RoutedEventArgs e) => await ApplySelectedCropAsync();
    private async void Resize_Click(object sender, RoutedEventArgs e)
    {
        if (active == null || !await EnsureActiveDataAsync()) return;
        var result = Dialogs.Resize(this, active.State.Image.Width, active.State.Image.Height);
        if (result.HasValue) await EditAsync(img => ImageOperations.Resize(img, result.Value.Width, result.Value.Height), "尺寸缩放");
    }
    private async void Transform_Click(object sender, RoutedEventArgs e)
    {
        EndQuickCrop();
        if (sender is not Button { Tag: string tag }) return;
        await EditAsync(img => tag switch { "FlipH" => ImageOperations.FlipHorizontal(img), "FlipV" => ImageOperations.FlipVertical(img), "RotateL" => ImageOperations.RotateCounterClockwise(img), _ => ImageOperations.RotateClockwise(img) }, "几何变换");
    }
    private void Undo_Click(object sender, RoutedEventArgs e) { EndQuickCrop(); ResetPreview(); active?.Undo(); RefreshAfterEdit(false); Status("已撤销"); }
    private void Redo_Click(object sender, RoutedEventArgs e) { EndQuickCrop(); ResetPreview(); active?.Redo(); RefreshAfterEdit(false); Status("已重做"); }
    private bool HasAdjustment => ready && (Math.Abs(BrightnessSlider.Value) > .0001 || Math.Abs(ContrastSlider.Value - 1) > .0001 || Math.Abs(GammaSlider.Value - 1) > .0001);
    private void Adjustment_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!ready || suppressAdjustment) return;
        BrightnessValue.Text = BrightnessSlider.Value.ToString("0"); ContrastValue.Text = ContrastSlider.Value.ToString("0.00"); GammaValue.Text = GammaSlider.Value.ToString("0.00");
        previewGeneration++; adjustmentTimer.Stop(); adjustmentTimer.Start();
        Status("增强预览中；像素检查器与剖面仍显示已应用数据。请点击「应用增强」后再保存。");
    }
    private async Task PreviewAdjustmentAsync()
    {
        if (active == null || busy || !active.IsLoaded) return;
        int generation = previewGeneration;
        var doc = active; var image = doc.State.Image;
        double brightness = BrightnessSlider.Value / 100, contrast = ContrastSlider.Value, gamma = GammaSlider.Value;
        try
        {
            var adjusted = await Task.Run(() => ImageOperations.Adjust(image, brightness, contrast, gamma));
            if (generation == previewGeneration && doc == active && canvases.TryGetValue(doc, out var canvas)) canvas.Refresh(adjusted);
        }
        catch (Exception ex) { if (generation == previewGeneration) { ResetPreview(); Error(ex); } }
    }
    private void ResetPreview()
    {
        if (!ready) return;
        var changed = HasAdjustment;
        previewGeneration++; adjustmentTimer.Stop(); suppressAdjustment = true;
        BrightnessSlider.Value = 0; ContrastSlider.Value = 1; GammaSlider.Value = 1;
        BrightnessValue.Text = "0"; ContrastValue.Text = "1.00"; GammaValue.Text = "1.00";
        suppressAdjustment = false; if (changed) CurrentCanvas?.Refresh();
    }
    private void ResetAdjustment_Click(object sender, RoutedEventArgs e) { ResetPreview(); Status("增强预览已重置"); }
    private async void ApplyAdjustment_Click(object sender, RoutedEventArgs e) => await ApplyAdjustmentAsync();
    private async Task ApplyAdjustmentAsync()
    {
        if (!HasAdjustment) return;
        var brightness = BrightnessSlider.Value / 100; var contrast = ContrastSlider.Value; var gamma = GammaSlider.Value;
        await EditAsync(img => ImageOperations.Adjust(img, brightness, contrast, gamma), "数据增强", false);
    }
    public void ShowProfile(ImageDocument doc, Point start, Point end)
    {
        profileVisible = true; UpdatePanelLayout();
        profileDocument = doc;
        var values = ImageOperations.Profile(doc.State.Image, start.X, start.Y, end.X, end.Y);
        Chart.SetSamples(values);
        if (values.Count == 0) { ProfileInfo.Text = "剖面线不在图像范围内"; return; }
        ProfileInfo.Text = $"{ShortName(doc.DisplayName)} · {values.Count} 点 · {values[^1].Distance:0.##} px";
        Status($"灰度剖面：({start.X:0.##}, {start.Y:0.##}) → ({end.X:0.##}, {end.Y:0.##})；采用原始灰度值");
    }
    private void ClearProfile() { if (!ready) return; profileDocument = null; Chart.SetSamples(Array.Empty<ProfileSample>()); ProfileInfo.Text = "原始采样值 · 距离 px"; }
    private void Pattern_Changed(object sender, RoutedEventArgs e) { if (ready) { Chart.AccessiblePattern = PatternToggle.IsChecked == true; Chart.InvalidateVisual(); } }
    private void ProfileTable_Click(object sender, RoutedEventArgs e)
    {
        if (Chart.Samples.Count == 0) { Status("请先绘制一条灰度剖面线。"); return; }
        Dialogs.ProfileTable(this, Chart.Samples);
    }
    private void ProfileExport_Click(object sender, RoutedEventArgs e)
    {
        if (Chart.Samples.Count == 0) { Status("请先绘制一条灰度剖面线。"); return; }
        var dialog = new SaveFileDialog { Filter = "CSV 数据|*.csv", FileName = "灰度剖面.csv" };
        if (dialog.ShowDialog(this) == true)
        {
            try { ExportProfile(dialog.FileName); Status("灰度剖面 CSV 已保存"); } catch (Exception ex) { Error(ex); }
        }
    }
    public void ExportProfile(string path)
    {
        using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
        writer.WriteLine("Distance_px,X,Y,Gray");
        foreach (var s in Chart.Samples) writer.WriteLine(FormattableString.Invariant($"{s.Distance:R},{s.X:R},{s.Y:R},{s.Gray:R}"));
    }
    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (active == null || busy || !await EnsureActiveDataAsync()) return;
        if (HasAdjustment)
        {
            var answer = MessageBox.Show(this, "存在未应用的增强预览。是否先应用再保存？\n选「否」将放弃预览，保存当前已应用的数据。", "增强预览", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return;
            if (answer == MessageBoxResult.Yes) await ApplyAdjustmentAsync(); else ResetPreview();
        }
        var img = active.State.Image;
        var dialog = new SaveFileDialog { Title = "另存为（保存当前页，标注将合并到图像）", Filter = "TIFF 图片（保留原始精度）|*.tif|PNG 图片|*.png|JPEG 图片（8 位、有损）|*.jpg|BMP 图片（8 位）|*.bmp", FileName = Path.GetFileNameWithoutExtension(active.Path) + "_edited", DefaultExt = img.BitsPerChannel > 8 ? ".tif" : ".png", FilterIndex = img.BitsPerChannel > 8 ? 1 : 2 };
        if (dialog.ShowDialog(this) != true) return;
        var ext = Path.GetExtension(dialog.FileName).ToLowerInvariant();
        if ((img.BitsPerChannel > 8 || img.IsFloat) && ext is ".jpg" or ".jpeg" or ".bmp")
        {
            if (MessageBox.Show(this, "该格式只保存 8 位显示值，会丢失高位精度。建议使用 TIFF 或 PNG。是否仍然保存？", "精度转换确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        }
        if (img.Channels == 4 && ext is ".jpg" or ".jpeg")
            if (MessageBox.Show(this, "JPEG 不支持透明度，透明区域将合成到黑色背景。继续保存？", "透明度转换", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        if (active.FrameCount > 1 && string.Equals(Path.GetFullPath(dialog.FileName), active.Path, StringComparison.OrdinalIgnoreCase))
            if (MessageBox.Show(this, "当前是多页文件。此操作只保存当前页，并替换整个原文件，其他页将丢失。建议改用新文件名。仍然覆盖？", "多页文件覆盖确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        await SaveToAsync(dialog.FileName);
    }
    public async Task SaveToAsync(string path)
    {
        if (active == null || busy || !await EnsureActiveDataAsync()) return;
        var doc = active; busy = true; IsEnabled = false; Status("正在保存…");
        string? temporary = null;
        try
        {
            var flattened = ImageDocument.Flatten(doc.State);
            path = Path.GetFullPath(path);
            temporary = Path.Combine(Path.GetDirectoryName(path)!, ".imageview-" + Guid.NewGuid().ToString("N") + Path.GetExtension(path));
            await Task.Run(() => flattened.Save(temporary));
            File.Move(temporary, path, true); temporary = null;
            doc.MarkSaved(); RefreshLibrary(); RefreshAfterEdit(false); Status("已保存：" + path);
        }
        catch (Exception ex) { Error(ex); }
        finally { if (temporary != null && File.Exists(temporary)) File.Delete(temporary); busy = false; IsEnabled = true; }
    }
    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (active == null || !await EnsureActiveDataAsync()) return;
        try { Clipboard.SetImage(ImageDocument.Flatten(active.State).ToBitmapSource()); Status("已复制显示图像（8 位）；高精度数据请使用另存为。"); } catch (Exception ex) { Error(ex); }
    }
    private async void Frame_Click(object sender, RoutedEventArgs e)
    {
        if (active == null || busy || sender is not Button { Tag: string tag }) return;
        int index = active.FrameIndex + int.Parse(tag, CultureInfo.InvariantCulture);
        if (index < 0 || index >= active.FrameCount) { Status("已到当前文件的首页或末页。"); return; }
        var old = active;
        if (old.Dirty && !ConfirmDiscard("切换页面会放弃当前页的未保存修改，是否继续？")) return;
        var existing = documents.FirstOrDefault(d => d.Path == old.Path && d.FrameIndex == index);
        if (existing != null) { SelectDocument(existing); return; }
        ResetPreview(); busy = true; IsEnabled = false;
        try
        {
            var next = new ImageDocument(old.Path, index);
            await Task.Run(() => next.GetDisplayBitmap());
            if (AdvancedEnabled) await next.EnsureLoadedAsync();
            documents[documents.IndexOf(old)] = next;
            if (compareSelection.Remove(old)) compareSelection.Add(next);
            active = next; ClearProfile(); RefreshLibrary(); BuildViewports();
        }
        catch (Exception ex) { Error(ex); }
        finally { busy = false; IsEnabled = true; }
    }
    private void Previous_Click(object sender, RoutedEventArgs e) => Navigate(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => Navigate(1);
    private void Navigate(int delta)
    {
        if (busy || documents.Count < 2 || active == null) return;
        SelectDocument(documents[(documents.IndexOf(active) + delta + documents.Count) % documents.Count]);
    }
    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (active == null || busy) return;
        if (active.Dirty && !ConfirmDiscard("当前图片有未保存的修改。是否放弃修改并关闭？")) return;
        CompareToggle.IsChecked = false;
        var old = active; int index = documents.IndexOf(old); ResetPreview(); EndQuickCrop();
        documents.Remove(old); compareSelection.Remove(old);
        active = documents.Count > 0 ? documents[Math.Min(index, documents.Count - 1)] : null;
        ClearProfile(); RefreshLibrary(); BuildViewports();
    }
    private bool ConfirmDiscard(string message) => MessageBox.Show(this, message, "未保存的修改", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (busy) { e.Cancel = true; return; }
        slideTimer.Stop();
        if (documents.Any(d => d.Dirty) && !ConfirmDiscard("存在未保存的修改。是否放弃修改并退出？")) e.Cancel = true;
    }
    private void Exit_Click(object sender, RoutedEventArgs e) => Close();
    private void Fullscreen_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();
    private void ToggleFullscreen()
    {
        if (!fullScreen) { previousWindowState = WindowState; WindowState = WindowState.Normal; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; WindowState = WindowState.Maximized; }
        else { WindowState = WindowState.Normal; WindowStyle = WindowStyle.SingleBorderWindow; ResizeMode = ResizeMode.CanResize; WindowState = previousWindowState; }
        fullScreen = !fullScreen;
        WindowTheme.Apply(this);
    }
    private void Slideshow_Click(object sender, RoutedEventArgs e)
    {
        if (slideTimer.IsEnabled) { slideTimer.Stop(); Status("幻灯片已停止"); }
        else { slideTimer.Start(); Status("幻灯片播放中 · 每 3 秒切换 · F5 停止"); }
    }
    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (busy || e.OriginalSource is TextBox || e.OriginalSource is Slider) return;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (ctrl && e.Key == Key.T) { Advanced_Click(this, e); e.Handled = true; return; }
        if (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None)
        {
            bool hide = libraryVisible || toolsVisible || profileVisible || informationVisible;
            libraryVisible = informationVisible = !hide;
            toolsVisible = profileVisible = AdvancedEnabled && !hide;
            UpdatePanelLayout(); e.Handled = true; return;
        }
        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.O: Open_Click(this, e); break;
                case Key.S: Save_Click(this, e); break;
                case Key.Z: Undo_Click(this, e); break;
                case Key.Y: Redo_Click(this, e); break;
                case Key.C: Copy_Click(this, e); break;
                case Key.W: Close_Click(this, e); break;
                default: return;
            }
        }
        else switch (e.Key)
        {
            case Key.F: Fit_Click(this, e); break;
            case Key.D1: Actual_Click(this, e); break;
            case Key.Add: case Key.OemPlus: ZoomIn_Click(this, e); break;
            case Key.Subtract: case Key.OemMinus: ZoomOut_Click(this, e); break;
            case Key.Left: if (e.OriginalSource is ProfileChart) return; Navigate(-1); break;
            case Key.Right: if (e.OriginalSource is ProfileChart) return; Navigate(1); break;
            case Key.F11: ToggleFullscreen(); break;
            case Key.F5: Slideshow_Click(this, e); break;
            case Key.Escape: if (quickCropping) EndQuickCrop(); else if (fullScreen) ToggleFullscreen(); else { slideTimer.Stop(); CurrentCanvas?.ClearSelections(); } break;
            case Key.F1: Help_Click(this, e); break;
            default: return;
        }
        e.Handled = true;
    }
    private void Help_Click(object sender, RoutedEventArgs e) => Dialogs.Help(this);
    private void About_Click(object sender, RoutedEventArgs e) => MessageBox.Show(this, "ImageView 1.2.1\nWindows 图片查看与像素分析\n\n支持高精度原始像素、灰度剖面、编辑标注与同步对比。\n无网络服务、无账号要求，所有处理均在本地完成。\n\n显示映射至 8 位；分析与支持的保存格式保留原始精度。", "关于 ImageView");
}
