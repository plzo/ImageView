using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.CompilerServices;
using ImageView.Core;

namespace ImageView.App;

public enum CanvasTool { Pan, Profile, Crop, Rectangle, Ellipse, Circle, Line, Text }
public sealed record Annotation(CanvasTool Kind, Point Start, Point End, Color Color, double Width, string Text, double FontSize);
public sealed record DocumentState(PixelImage Image, IReadOnlyList<Annotation> Annotations);

public sealed class ImageDocument
{
    public string Path { get; }
    public int FrameIndex { get; }
    public int FrameCount { get; private set; }
    private DocumentState? state;
    public DocumentState State => state ?? throw new InvalidOperationException("原始像素尚未加载，请等待高级工具读取完成。");
    public bool IsLoaded => state != null;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public long FileSizeBytes { get; private set; }
    public string DisplayFormat { get; private set; } = "待加载";
    private Task? loadTask;
    private DocumentState? savedState;
    private readonly ConditionalWeakTable<PixelImage, BitmapSource> displayCache = new();
    private BitmapSource? quickDisplay;
    private int cacheVersion;
    private readonly object displayLock = new();
    internal int RawLoadCount { get; private set; }
    internal int DisplayBuildCount { get; private set; }
    private readonly Stack<DocumentState> undo = new();
    private readonly Stack<DocumentState> redo = new();
    public bool Dirty => state != null && !ReferenceEquals(state, savedState);
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public string DisplayName => System.IO.Path.GetFileName(Path) + (FrameCount > 1 ? $" [{FrameIndex + 1}/{FrameCount}]" : "") + (Dirty ? " *" : "");
    public ImageDocument(string path, int frameIndex = 0)
    {
        Path = System.IO.Path.GetFullPath(path);
        FrameIndex = frameIndex;
    }
    public Task EnsureLoadedAsync() => loadTask ??= LoadRawAsync();
    private async Task LoadRawAsync()
    {
        try
        {
            var image = await Task.Run(() => PixelImage.Load(Path, FrameIndex));
            state = new(image, Array.Empty<Annotation>());
            savedState = state;
            Width = image.Width; Height = image.Height; DisplayFormat = image.FormatDescription;
            RawLoadCount++;
        }
        catch { loadTask = null; throw; }
    }
    public BitmapSource GetDisplayBitmap()
    {
        lock (displayLock)
        {
            if (state != null)
            {
                quickDisplay = null;
                return displayCache.GetValue(state.Image, image => { DisplayBuildCount++; return image.ToBitmapSource(); });
            }
            if (quickDisplay != null) return quickDisplay;
            int version = Volatile.Read(ref cacheVersion);
            using var stream = File.OpenRead(Path);
            FileSizeBytes = stream.Length;
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if ((uint)FrameIndex >= (uint)decoder.Frames.Count) throw new ArgumentOutOfRangeException(nameof(FrameIndex));
            FrameCount = decoder.Frames.Count;
            BitmapSource source = decoder.Frames[FrameIndex];
            Width = source.PixelWidth; Height = source.PixelHeight;
            DisplayFormat = source.Format.ToString();
            // Native Gray16/RGB48 remain in WIC; only the viewing surface is converted.
            // Analysis later reopens the source with PreservePixelFormat and original precision.
            if (source.Format != PixelFormats.Bgra32 && source.Format != PixelFormats.Pbgra32 && source.Format != PixelFormats.Bgr32)
                source = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            source.Freeze();
            if (version == Volatile.Read(ref cacheVersion)) quickDisplay = source;
            DisplayBuildCount++;
            return source;
        }
    }
    public long ViewingCacheBytes => (long)Width * Height * 4;
    public void ReleaseViewingCache()
    {
        // Never wait on a background decoder from the UI thread.
        Interlocked.Increment(ref cacheVersion);
        Interlocked.Exchange(ref quickDisplay, null);
    }
    public void Commit(PixelImage image, IReadOnlyList<Annotation>? annotations = null)
    {
        undo.Push(State);
        // Bound history by raw sample storage, not only by operation count.
        long bytes = 0;
        var keep = new List<DocumentState>();
        var seen = new HashSet<PixelImage>();
        foreach (var s in undo)
        {
            if (seen.Add(s.Image)) bytes += s.Image.Samples.LongLength * sizeof(float);
            if (keep.Count >= 12 || (bytes > 256L * 1024 * 1024 && keep.Count > 0)) break;
            keep.Add(s);
        }
        undo.Clear();
        for (int i = keep.Count - 1; i >= 0; i--) undo.Push(keep[i]);
        state = new(image, annotations ?? State.Annotations);
        Width = image.Width; Height = image.Height; DisplayFormat = image.FormatDescription;
        redo.Clear();
    }
    public void Add(Annotation annotation) => Commit(State.Image, State.Annotations.Append(annotation).ToArray());
    public void Undo() { if (!CanUndo) return; redo.Push(State); Restore(undo.Pop()); }
    public void Redo() { if (!CanRedo) return; undo.Push(State); Restore(redo.Pop()); }
    private void Restore(DocumentState value) { state = value; Width = value.Image.Width; Height = value.Image.Height; DisplayFormat = value.Image.FormatDescription; }
    public void MarkSaved() => savedState = state;
    public static PixelImage Flatten(DocumentState state)
    {
        if (state.Annotations.Count == 0) return state.Image;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            foreach (var a in state.Annotations) AnnotationRenderer.Draw(dc, a);
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(state.Image.Width, state.Image.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var straight = new System.Windows.Media.Imaging.FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        var bytes = new byte[checked(state.Image.Width * state.Image.Height * 4)];
        straight.CopyPixels(bytes, state.Image.Width * 4, 0);
        return ImageOperations.CompositeOverlay(state.Image, bytes);
    }
}

public static class AnnotationRenderer
{
    public static void Draw(DrawingContext dc, Annotation a)
    {
        var brush = new SolidColorBrush(a.Color);
        var pen = new Pen(brush, a.Width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var rect = new Rect(a.Start, a.End);
        switch (a.Kind)
        {
            case CanvasTool.Rectangle: dc.DrawRectangle(null, pen, rect); break;
            case CanvasTool.Ellipse:
            case CanvasTool.Circle: dc.DrawEllipse(null, pen, new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2), rect.Width / 2, rect.Height / 2); break;
            case CanvasTool.Line: dc.DrawLine(pen, a.Start, a.End); break;
            case CanvasTool.Text:
                var text = new FormattedText(a.Text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), a.FontSize, brush, 1);
                dc.DrawText(text, a.Start); break;
        }
    }
}
