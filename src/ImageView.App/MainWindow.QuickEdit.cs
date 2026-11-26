using System.Windows;
using System.Windows.Controls;
using ImageView.Core;

namespace ImageView.App;

public partial class MainWindow
{
    private bool quickCropping;
    private static string FormatFileSize(long bytes) => bytes >= 1024L * 1024 ? $"{bytes / (1024.0 * 1024):0.##} MB" : bytes >= 1024 ? $"{bytes / 1024.0:0.#} KB" : $"{bytes} B";

    private async void QuickCrop_Click(object sender, RoutedEventArgs e)
    {
        if (busy || active == null) return;
        if (quickCropping) { EndQuickCrop(); return; }
        busy = true; IsEnabled = false;
        try { if (!await EnsureActiveDataAsync()) return; }
        finally { busy = false; IsEnabled = true; }
        quickCropping = true;
        ResetPreview();
        tool = CanvasTool.Crop;
        foreach (var canvas in canvases.Values) { canvas.Tool = CanvasTool.Crop; canvas.ClearSelections(); }
        QuickCropActions.Visibility = Visibility.Visible;
        QuickCropHint.Text = "拖动框选要保留的区域";
    }
    private async void QuickApplyCrop_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentCanvas?.CropSelection == null) { QuickCropHint.Text = "请先在图像上拖出选区"; return; }
        await ApplySelectedCropAsync();
        EndQuickCrop();
    }
    private void QuickCancelCrop_Click(object sender, RoutedEventArgs e) => EndQuickCrop();
    private void EndQuickCrop()
    {
        if (!quickCropping) return;
        quickCropping = false;
        QuickCropActions.Visibility = Visibility.Collapsed;
        tool = CanvasTool.Pan;
        foreach (var canvas in canvases.Values) { canvas.Tool = CanvasTool.Pan; canvas.ClearSelections(); }
    }
    private async Task ApplySelectedCropAsync()
    {
        if (active == null || CurrentCanvas?.CropSelection is not Rect rect) { Status("请在图像上拖出裁剪选区。"); return; }
        var img = active.State.Image;
        int x = Math.Clamp((int)rect.X, 0, img.Width - 1), y = Math.Clamp((int)rect.Y, 0, img.Height - 1);
        var crop = new Int32Rect(x, y, Math.Min((int)rect.Width, img.Width - x), Math.Min((int)rect.Height, img.Height - y));
        await EditAsync(image => ImageOperations.Crop(image, crop), "裁剪");
        CropInfo.Text = "裁剪已应用，可撤销或另存为";
    }
}
