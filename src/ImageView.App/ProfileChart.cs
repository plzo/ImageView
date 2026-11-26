using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ImageView.Core;

namespace ImageView.App;

public sealed class ProfileChart : FrameworkElement
{
    private IReadOnlyList<ProfileSample> samples = Array.Empty<ProfileSample>();
    private int selected = -1;
    private readonly Brush ink = new SolidColorBrush(Color.FromRgb(239, 239, 239));
    private readonly Brush muted = new SolidColorBrush(Color.FromRgb(156, 156, 156));
    private readonly Brush surface = new SolidColorBrush(Color.FromRgb(25, 25, 25));
    private readonly Brush series = new SolidColorBrush(Color.FromRgb(51, 140, 237));
    public bool AccessiblePattern { get; set; }
    public IReadOnlyList<ProfileSample> Samples => samples;
    public event Action<ProfileSample>? SampleSelected;
    public ProfileChart()
    {
        Focusable = true;
        MinHeight = 130;
        ToolTip = "灰度剖面：鼠标悬停查看采样值；← → 键逐点浏览；数据表提供完整数据。";
        System.Windows.Automation.AutomationProperties.SetName(this, "灰度剖面曲线，使用左右键查看各采样点，或打开数据表");
    }
    public void SetSamples(IReadOnlyList<ProfileSample> value)
    {
        samples = value; selected = -1; InvalidateVisual();
    }
    private void Text(DrawingContext dc, string value, Point point, Brush? brush = null, double size = 11)
    {
        dc.DrawText(new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI, Microsoft YaHei UI"), size, brush ?? muted, VisualTreeHelper.GetDpi(this).PixelsPerDip), point);
    }
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(surface, null, new Rect(RenderSize));
        if (samples.Count == 0) { Text(dc, "选择「灰度剖面」，在图像上拖动一条直线", new(24, Math.Max(12, ActualHeight / 2 - 12)), ink, 13); return; }
        double left = 68, right = Math.Max(left + 1, ActualWidth - 26), top = 17, bottom = Math.Max(top + 1, ActualHeight - 32);
        double min = samples.Min(s => s.Gray), max = samples.Max(s => s.Gray);
        if (max - min < 1e-12) { min -= .5; max += .5; }
        else { var padding = (max - min) * .08; min -= padding; max += padding; }
        double distance = Math.Max(1, samples[^1].Distance);
        Point At(ProfileSample s) => new(left + s.Distance / distance * (right - left), bottom - (s.Gray - min) / (max - min) * (bottom - top));
        var grid = new Pen(new SolidColorBrush(Color.FromRgb(48, 48, 48)), 1);
        for (int i = 0; i <= 4; i++)
        {
            double y = top + (bottom - top) * i / 4;
            dc.DrawLine(grid, new(left, y), new(right, y));
            Text(dc, (max - (max - min) * i / 4).ToString("0.##", CultureInfo.InvariantCulture), new(6, y - 7));
        }
        dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(71, 71, 71)), 1), new(left, bottom), new(right, bottom));
        Text(dc, "0", new(left, bottom + 8));
        Text(dc, "距离 (px)", new((left + right) / 2 - 23, bottom + 8));
        Text(dc, samples[^1].Distance.ToString("0.##"), new(Math.Max(left, right - 48), bottom + 8));
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(At(samples[0]), false, false);
            // Rendering is decimated only; table/CSV retain every sample.
            int step = Math.Max(1, samples.Count / Math.Max(1, (int)(right - left) * 3));
            for (int i = step; i < samples.Count; i += step) ctx.LineTo(At(samples[i]), true, false);
            if (samples.Count > 1) ctx.LineTo(At(samples[^1]), true, false);
        }
        var linePen = new Pen(series, 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (AccessiblePattern || SystemParameters.HighContrast) linePen.DashStyle = DashStyles.Dash;
        dc.DrawGeometry(null, linePen, geometry);
        foreach (var index in new[] { 0, samples.Count - 1 }.Distinct()) dc.DrawEllipse(series, new Pen(surface, 2), At(samples[index]), 4, 4);
        if (selected >= 0 && selected < samples.Count)
        {
            var sample = samples[selected]; var p = At(sample);
            dc.DrawLine(new Pen(muted, 1), new(p.X, top), new(p.X, bottom));
            dc.DrawEllipse(series, new Pen(surface, 2), p, 4, 4);
            string label = $"G {sample.Gray:0.###}  |  ({sample.X:0.##}, {sample.Y:0.##})  |  {sample.Distance:0.##} px";
            var ft = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double x = Math.Clamp(p.X + 12, left, Math.Max(left, right - ft.Width - 16));
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(38, 42, 48)), new Pen(grid.Brush, 1), new(x, top + 4, ft.Width + 16, 28), 4, 4);
            dc.DrawText(ft, new(x + 8, top + 10));
        }
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (samples.Count == 0) return;
        double fraction = Math.Clamp((e.GetPosition(this).X - 68) / Math.Max(1, ActualWidth - 94), 0, 1);
        Select((int)Math.Round(fraction * (samples.Count - 1)));
    }
    protected override void OnMouseDown(MouseButtonEventArgs e) { Focus(); base.OnMouseDown(e); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (samples.Count == 0) return;
        if (e.Key == Key.Left || e.Key == Key.Right) { Select(Math.Clamp(selected + (e.Key == Key.Right ? 1 : -1), 0, samples.Count - 1)); e.Handled = true; }
    }
    private void Select(int index)
    {
        selected = index; SampleSelected?.Invoke(samples[index]); InvalidateVisual();
    }
}
