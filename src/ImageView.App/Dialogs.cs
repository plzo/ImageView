using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using ImageView.Core;

namespace ImageView.App;

public static class Dialogs
{
    private static Window Shell(Window owner, string title, double width = 460, double height = 240) => new()
    {
        Owner = owner, Title = title, Width = width, Height = height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false
    };
    public static string? Prompt(Window owner, string title, string description, string initial)
    {
        var window = Shell(owner, title, 510, 250);
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 0, 0, 12) });
        var input = new TextBox { Text = initial }; panel.Children.Add(input);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var ok = new Button { Content = "确定", IsDefault = true, MinWidth = 85 };
        var cancel = new Button { Content = "取消", IsCancel = true, MinWidth = 85 };
        ok.Click += (_, _) => window.DialogResult = true;
        buttons.Children.Add(ok); buttons.Children.Add(cancel); panel.Children.Add(buttons); window.Content = panel;
        window.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        return window.ShowDialog() == true ? input.Text : null;
    }
    public static (int Width, int Height)? Resize(Window owner, int width, int height)
    {
        var window = Shell(owner, "缩放图像尺寸", 480, 360);
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = $"原始尺寸：{width} × {height} 像素", Margin = new Thickness(3, 0, 0, 14) });
        panel.Children.Add(new TextBlock { Text = "宽度 (px)" });
        var w = new TextBox { Text = width.ToString() }; panel.Children.Add(w);
        panel.Children.Add(new TextBlock { Text = "高度 (px)", Margin = new Thickness(0, 8, 0, 0) });
        var h = new TextBox { Text = height.ToString() }; panel.Children.Add(h);
        var locked = new CheckBox { Content = "保持宽高比", IsChecked = true }; panel.Children.Add(locked);
        panel.Children.Add(new TextBlock { Text = "双线性插值 · 保留位深 · 标注将合并到图像", Foreground = Brushes.LightGray, FontSize = 11, Margin = new Thickness(3, 6, 0, 8) });
        bool syncing = false;
        w.TextChanged += (_, _) =>
        {
            if (syncing || locked.IsChecked != true || !int.TryParse(w.Text, out var value) || value < 1 || value > 32768) return;
            syncing = true; h.Text = Math.Max(1, (int)Math.Round(value * (double)height / width)).ToString(); syncing = false;
        };
        h.TextChanged += (_, _) =>
        {
            if (syncing || locked.IsChecked != true || !int.TryParse(h.Text, out var value) || value < 1 || value > 32768) return;
            syncing = true; w.Text = Math.Max(1, (int)Math.Round(value * (double)width / height)).ToString(); syncing = false;
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "应用尺寸", IsDefault = true }; var cancel = new Button { Content = "取消", IsCancel = true };
        ok.Click += (_, _) =>
        {
            if (!int.TryParse(w.Text, out int a) || !int.TryParse(h.Text, out int b) || a < 1 || b < 1 || a > 32768 || b > 32768 || (long)a * b > 100_000_000)
            { MessageBox.Show(window, "宽高必须为 1–32768 的整数，且总像素数不得超过 1 亿。", "尺寸无效"); return; }
            window.DialogResult = true;
        };
        buttons.Children.Add(ok); buttons.Children.Add(cancel); panel.Children.Add(buttons); window.Content = panel;
        return window.ShowDialog() == true ? (int.Parse(w.Text), int.Parse(h.Text)) : null;
    }
    public static void ProfileTable(Window owner, IReadOnlyList<ProfileSample> samples)
    {
        var window = Shell(owner, "灰度剖面 · 完整采样数据", 740, 550); window.ResizeMode = ResizeMode.CanResize;
        var grid = new DataGrid
        {
            ItemsSource = samples, IsReadOnly = true, AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false,
            Background = Brushes.White, Foreground = Brushes.Black, RowBackground = Brushes.White, AlternatingRowBackground = new SolidColorBrush(Color.FromRgb(240, 244, 250)),
            Margin = new Thickness(12), SelectionMode = DataGridSelectionMode.Extended
        };
        // DataGrid defaults inherit dark app TextBlock style; override locally for table readability.
        grid.Resources.Add(typeof(TextBlock), new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.ForegroundProperty, Brushes.Black) } });
        foreach (var (header, property) in new[] { ("距离 (px)", "Distance"), ("X", "X"), ("Y", "Y"), ("原始灰度值", "Gray") })
            grid.Columns.Add(new DataGridTextColumn { Header = header, Binding = new Binding(property) { StringFormat = "0.######" }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        window.Content = grid; window.ShowDialog();
    }
    public static void Help(Window owner)
    {
        var window = Shell(owner, "ImageView · 使用说明", 760, 650); window.ResizeMode = ResizeMode.CanResize;
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24), LineHeight = 25, Text = "简洁查看模式\n启动时只显示轻量看图工具栏，文件名下显示分辨率及源文件大小。单张打开会建立同文件夹图片列表，可直接按左右键切图。顶部三个小图标提供逆时针90°、顺时针90°和裁剪；编辑后显示保存入口。需要像素分析、完整菜单时，点击「高级工具」或 Ctrl+T。高级模式默认仅展开分析侧栏，其余按组收起；图片列表、工具侧栏、底部剖面、信息栏可分别收起，用对应按钮恢复；Tab 可统一收起/恢复。退出高级模式回到简洁查看。\n\n默认看图程序\n点击右上角「⋯」→「设为默认看图程序」，确认后注册当前用户的候选应用并打开 Windows 设置，再手动选择 ImageView。不会强改系统默认项；便携程序移动位置后需重新注册。\n\n开始使用\n拖入图片或文件夹，也可使用 Ctrl+O 多选打开。左侧点击文件名切换当前图像，勾选图片后启用多图对比（最多四张）。\n\n查看与分析\n滚轮以鼠标为中心缩放；中键或空格+拖动平移。F 适应窗口，1 为 100%。右侧像素检查器显示当前已应用图像的原始值。16 位数据范围为 0–65535，显示按满量程映射为 8 位。\n选择「灰度剖面」并拖一条直线，底部显示原始灰度曲线。RGB 转灰度使用 0.299R+0.587G+0.114B。悬停曲线或使用左右键查看采样；数据表和 CSV 保留完整采样。\n\n编辑与保存\n裁剪：点顶部裁剪图标、拖出选区，再点浮条「确认裁剪」，Esc取消。图片默认不勾选，需对比时手动勾选。尺寸缩放：在高级侧栏展开「尺寸与镜像」，输入宽高，可保持比例。增强滑块只预览，点击「应用增强」后写入编辑历史；Gamma 使用归一化值的 1/gamma 次幂。\n标注按图像像素计量，支持自定 HEX 颜色；文字点击图像后输入。编辑可撤销/重做。对图像执行裁剪、尺寸、几何或增强操作时，已有标注会先合并，撤销可恢复。\n「另存为」保存当前页；高位数据优先使用 TIFF/PNG。JPEG/BMP 仅支持 8 位，程序会警告精度损失；透明图像保存为 JPEG 将合成黑色背景。标注保存时合并到像素，不保留可编辑图层。\n\n多图对比\n同步视图按绝对像素坐标及相同缩放倍数同步，而不是归一化百分比；不同尺寸图像超出范围会显示「超出图像范围」。十字线在所有可见图像中指向同一坐标。\n\n快捷键\nCtrl+O 打开 · Ctrl+S / Ctrl+Shift+S 另存为 · Ctrl+W 关闭当前\nCtrl+Z / Ctrl+Y 撤销重做 · Ctrl+C 复制 8 位显示图像\n← / → 上一张/下一张 · + / − 缩放 · F11 全屏\nF5 每三秒幻灯片 / 停止 · Esc 停止/清除选区/退出全屏\n\n格式与限制\n支持 WIC 可解码的 TIFF、PNG、JPEG、BMP、GIF、WDP 等常见格式；GIF 可逐页查看，不播放动画。索引色等常见低位图像扩展为 8 位；CMYK、未知高位格式可能不支持，并拒绝静默降精度。该版本不提供 RAW/DICOM/EXR、批量增强、色彩管理或非 Windows 支持。使用大图时请预留内存；撤销按约 256 MB 历史预算保留，至少保留最近一步。所有处理均在本地完成，不上传图像。" };
        window.Content = new ScrollViewer { Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; window.ShowDialog();
    }
}
