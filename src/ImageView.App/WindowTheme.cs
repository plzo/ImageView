using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ImageView.App;

internal static class WindowTheme
{
    public static void Apply(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        int dark = 1;
        // Windows 10 1903+ uses 20; 19 covers earlier supported DWM variants.
        if (DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int)) != 0)
            DwmSetWindowAttribute(handle, 19, ref dark, sizeof(int));
        int caption = 0x00202020, text = 0x00F3EBE7;
        // Caption/text color attributes are supported on Windows 11; Win10 keeps dark mode.
        DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));
        DwmSetWindowAttribute(handle, 36, ref text, sizeof(int));
    }
    internal static bool IsDark(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        return DwmGetWindowAttribute(handle, 20, out int dark, sizeof(int)) == 0 && dark != 0;
    }
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
}
