using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageView.Core;

namespace ImageView.App;

public sealed class ImageCanvas : FrameworkElement
{
    public ImageDocument? Document { get; private set; }
    public CanvasTool Tool { get; set; }
    public Color AnnotationColor { get; set; } = Colors.Orange;
    public double StrokeWidth { get; set; } = 2;
    public double AnnotationFontSize { get; set; } = 24;
    public Point Center { get; private set; }
    public double Zoom { get; private set; } = 1;
    public Point? Crosshair { get; set; }
    public Rect? CropSelection { get; private set; }
    public (Point Start, Point End)? ProfileLine { get; private set; }
    private Point? dragStart;
    private Point dragScreen;
    private Point dragCenter;
    private Point? dragEnd;
    private bool isPanning;
    private BitmapSource? bitmap;
    private static readonly SemaphoreSlim decodeGate = new(2);
    private int refreshVersion;
    private bool automaticFit = true;
    private readonly System.Windows.Threading.DispatcherTimer qualityTimer = new() { Interval = TimeSpan.FromMilliseconds(110) };
    public bool AnalysisEnabled { get; set; }
    public Task DisplayTask { get; private set; } = Task.CompletedTask;
    public event Action<ImageCanvas>? Activated;
    public event Action<ImageCanvas>? ViewChanged;
    public event Action<ImageCanvas, Point?>? PointerChanged;
    public event Action<ImageCanvas, Point, Point>? ProfileCompleted;
    public event Action<ImageCanvas, Rect>? CropCompleted;
    public event Action<ImageCanvas, Annotation>? AnnotationCompleted;
    public event Action<ImageCanvas, Point>? TextRequested;
    public event Action<ImageCanvas>? DisplayReady;
    public event Action<ImageCanvas, Exception>? DisplayFailed;

    public ImageCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        SizeChanged += (_, _) => { if (automaticFit && Document?.Width > 0) Fit(); else InvalidateVisual(); };
        qualityTimer.Tick += (_, _) => { qualityTimer.Stop(); RenderOptions.SetBitmapScalingMode(this, Zoom >= 3 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality); };
        Unloaded += (_, _) => { qualityTimer.Stop(); refreshVersion++; };
        MouseLeave += (_, _) => { if (AnalysisEnabled && !IsMouseCaptured) PointerChanged?.Invoke(this, null); };
        LostMouseCapture += (_, _) => { dragStart = null; dragEnd = null; InvalidateVisual(); };
    }
    public void Detach() { qualityTimer.Stop(); refreshVersion++; bitmap = null; }
    public void SetDocument(ImageDocument document)
    {
        Document = document;
        Refresh();
    }
    public void Refresh(PixelImage? preview = null) => DisplayTask = RefreshAsync(preview);
    private async Task RefreshAsync(PixelImage? preview)
    {
        var doc = Document;
        if (doc == null) return;
        var version = ++refreshVersion;
        try
        {
            BitmapSource result;
            await decodeGate.WaitAsync();
            try
            {
                if (version != refreshVersion) return;
                result = await Task.Run(() => preview != null ? preview.ToBitmapSource() : doc.GetDisplayBitmap());
            }
            finally { decodeGate.Release(); }
            if (version != refreshVersion || Document != doc) return;
            bitmap = result;
            if (automaticFit) Fit();
            InvalidateVisual();
            DisplayReady?.Invoke(this);
        }
        catch (Exception ex) { if (version == refreshVersion) DisplayFailed?.Invoke(this, ex); }
    }
    public void ClearSelections()
    {
        CropSelection = null; ProfileLine = null; InvalidateVisual();
    }
    public void Fit()
    {
        if (Document == null || Document.Width == 0) return;
        automaticFit = true;
        Center = new(Document.Width / 2.0, Document.Height / 2.0);
        Zoom = Math.Clamp(Math.Min(Math.Max(1, ActualWidth - 48) / Document.Width, Math.Max(1, ActualHeight - 48) / Document.Height), .0001, 64);
        InvalidateVisual();
        ViewChanged?.Invoke(this);
    }
    public bool IsFitToWindow => automaticFit;
    public void RestoreView(double zoom, Point center, bool fitToWindow)
    {
        SetView(zoom, center);
        automaticFit = fitToWindow;
        if (fitToWindow && Document?.Width > 0) Fit();
    }
    public void SetView(double zoom, Point center, bool notify = false)
    {
        automaticFit = false;
        Zoom = Math.Clamp(zoom, .0001, 64); Center = center; InteractiveQuality(); InvalidateVisual();
        if (notify) ViewChanged?.Invoke(this);
    }
    private void InteractiveQuality()
    {
        RenderOptions.SetBitmapScalingMode(this, Zoom >= 3 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.LowQuality);
        qualityTimer.Stop(); qualityTimer.Start();
    }
    public void ZoomBy(double factor)
    {
        SetView(Zoom * factor, Center, true);
    }
    public Point ToImage(Point screen) => new((screen.X - ActualWidth / 2) / Zoom + Center.X, (screen.Y - ActualHeight / 2) / Zoom + Center.Y);
    public Point ToScreen(Point image) => new((image.X - Center.X) * Zoom + ActualWidth / 2, (image.Y - Center.Y) * Zoom + ActualHeight / 2);
    private bool Inside(Point p) => Document != null && p.X >= 0 && p.Y >= 0 && p.X < Document.Width && p.Y < Document.Height;
    private Point Clamp(Point p) => Document == null ? p : new(Math.Clamp(p.X, 0, Document.Width - 1), Math.Clamp(p.Y, 0, Document.Height - 1));

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(24, 24, 24)), null, new Rect(RenderSize));
        if (bitmap == null || Document == null) return;
        var topLeft = ToScreen(new(0, 0));
        var bounds = new Rect(topLeft.X, topLeft.Y, Document.Width * Zoom, Document.Height * Zoom);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(44, 49, 60)), new Pen(new SolidColorBrush(Color.FromRgb(62, 71, 85)), 1), bounds);
        dc.DrawImage(bitmap, bounds);
        dc.PushClip(new RectangleGeometry(bounds));
        dc.PushTransform(new MatrixTransform(Zoom, 0, 0, Zoom, topLeft.X, topLeft.Y));
        if (Document.IsLoaded) foreach (var annotation in Document.State.Annotations) AnnotationRenderer.Draw(dc, annotation);
        if (dragStart.HasValue && dragEnd.HasValue && !isPanning && Tool is not CanvasTool.Crop and not CanvasTool.Profile)
            AnnotationRenderer.Draw(dc, MakeAnnotation(dragStart.Value, dragEnd.Value));
        dc.Pop();
        if (CropSelection.HasValue) DrawSelection(dc, CropSelection.Value, Colors.White);
        if (ProfileLine.HasValue) DrawProfile(dc, ProfileLine.Value.Start, ProfileLine.Value.End);
        if (dragStart.HasValue && dragEnd.HasValue && !isPanning)
        {
            if (Tool == CanvasTool.Crop) DrawSelection(dc, new(dragStart.Value, dragEnd.Value), Colors.White);
            if (Tool == CanvasTool.Profile) DrawProfile(dc, dragStart.Value, dragEnd.Value);
        }
        if (AnalysisEnabled && Crosshair.HasValue && Inside(Crosshair.Value))
        {
            var p = ToScreen(new(Math.Floor(Crosshair.Value.X) + .5, Math.Floor(Crosshair.Value.Y) + .5));
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(200, 255, 220, 120)), 1);
            dc.DrawLine(pen, new(p.X, 0), new(p.X, ActualHeight));
            dc.DrawLine(pen, new(0, p.Y), new(ActualWidth, p.Y));
            dc.DrawEllipse(null, pen, p, 5, 5);
        }
        dc.Pop();
    }
    private void DrawSelection(DrawingContext dc, Rect rect, Color color)
    {
        var screen = new Rect(ToScreen(rect.TopLeft), ToScreen(rect.BottomRight));
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)), new Pen(new SolidColorBrush(color), 1.5) { DashStyle = DashStyles.Dash }, screen);
    }
    private void DrawProfile(DrawingContext dc, Point start, Point end)
    {
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(78, 164, 255)), 2);
        dc.DrawLine(new Pen(Brushes.Black, 4), ToScreen(start), ToScreen(end));
        dc.DrawLine(pen, ToScreen(start), ToScreen(end));
        dc.DrawEllipse(pen.Brush, new Pen(Brushes.White, 1), ToScreen(start), 4, 4);
        dc.DrawEllipse(pen.Brush, new Pen(Brushes.White, 1), ToScreen(end), 4, 4);
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Document == null) return;
        Activated?.Invoke(this);
        var screen = e.GetPosition(this);
        var before = ToImage(screen);
        Zoom = Math.Clamp(Zoom * (e.Delta > 0 ? 1.2 : 1 / 1.2), .0001, 64);
        var after = ToImage(screen);
        Center = new(Center.X + before.X - after.X, Center.Y + before.Y - after.Y);
        automaticFit = false; InteractiveQuality();
        InvalidateVisual(); ViewChanged?.Invoke(this); e.Handled = true;
    }
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left && e.ChangedButton != MouseButton.Middle) return;
        BeginPointer(e.GetPosition(this), e.ChangedButton == MouseButton.Middle || Keyboard.IsKeyDown(Key.Space), true);
        e.Handled = true;
    }
    private void BeginPointer(Point screen, bool forcePan, bool capture)
    {
        if (Document == null) return;
        Focus(); Activated?.Invoke(this);
        var p = ToImage(screen);
        isPanning = Tool == CanvasTool.Pan || forcePan;
        if (!isPanning && !Inside(p)) return;
        if (!isPanning && Tool == CanvasTool.Text) { TextRequested?.Invoke(this, p); return; }
        dragStart = Clamp(p); dragEnd = dragStart;
        dragScreen = screen; dragCenter = Center;
        if (capture) CaptureMouse();
    }
    protected override void OnMouseMove(MouseEventArgs e) => MovePointer(e.GetPosition(this));
    private void MovePointer(Point screen)
    {
        var p = ToImage(screen);
        if (dragStart.HasValue)
        {
            if (isPanning)
            {
                automaticFit = false; InteractiveQuality();
                Center = new(dragCenter.X - (screen.X - dragScreen.X) / Zoom, dragCenter.Y - (screen.Y - dragScreen.Y) / Zoom);
                ViewChanged?.Invoke(this);
            }
            else dragEnd = Clamp(p);
            InvalidateVisual();
        }
        if (AnalysisEnabled) PointerChanged?.Invoke(this, Inside(p) ? p : null);
        Cursor = isPanning && IsMouseCaptured ? Cursors.ScrollAll : Tool == CanvasTool.Pan ? Cursors.Hand : Cursors.Cross;
    }
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured || (e.ChangedButton != MouseButton.Left && e.ChangedButton != MouseButton.Middle)) return;
        EndPointer(); e.Handled = true;
    }
    private void EndPointer()
    {
        if (!dragStart.HasValue) return;
        var a = dragStart.Value; var b = dragEnd ?? a;
        var wasPanning = isPanning;
        dragStart = dragEnd = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (!wasPanning)
        {
            if (Tool == CanvasTool.Profile) { ProfileLine = (a, b); ProfileCompleted?.Invoke(this, a, b); }
            else if (Tool == CanvasTool.Crop)
            {
                var x = Math.Floor(Math.Min(a.X, b.X)); var y = Math.Floor(Math.Min(a.Y, b.Y));
                CropSelection = new Rect(x, y, Math.Ceiling(Math.Max(a.X, b.X)) - x + 1, Math.Ceiling(Math.Max(a.Y, b.Y)) - y + 1);
                CropCompleted?.Invoke(this, CropSelection.Value);
            }
            else if ((a - b).Length > .1) AnnotationCompleted?.Invoke(this, MakeAnnotation(a, b));
        }
        InvalidateVisual();
    }
    internal void SimulatePointerDrag(Point start, Point end)
    {
        // Diagnostic fallback for locked/remote desktops; uses the production gesture handlers.
        BeginPointer(ToScreen(start), false, false);
        MovePointer(ToScreen(end));
        EndPointer();
    }
    private Annotation MakeAnnotation(Point a, Point b)
    {
        if (Tool == CanvasTool.Circle)
        {
            var side = Math.Min(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
            b = new(a.X + Math.Sign(b.X - a.X) * side, a.Y + Math.Sign(b.Y - a.Y) * side);
        }
        return new(Tool, a, b, AnnotationColor, StrokeWidth, "", AnnotationFontSize);
    }
}
