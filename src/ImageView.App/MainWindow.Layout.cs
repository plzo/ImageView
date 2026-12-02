using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace ImageView.App;

public partial class MainWindow
{
    public bool AdvancedEnabled { get; private set; }
    private bool libraryVisible, toolsVisible, profileVisible, informationVisible;
    private double libraryWidth = 195, toolsWidth = 270, profileHeight = 220;
    private int analysisGeneration;
    private int selectionGeneration;
    private int lastPixelX = int.MinValue, lastPixelY = int.MinValue;
    private long lastPixelTick;
    private async void Advanced_Click(object sender, RoutedEventArgs e) => await SetAdvancedAsync(!AdvancedEnabled);
    public async Task SetAdvancedAsync(bool enabled)
    {
        if (AdvancedEnabled == enabled) return;
        EndQuickCrop();
        ResetPreview();
        AdvancedEnabled = enabled;
        AdvancedMenu.Visibility = AdvancedToolbar.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        AdvancedButton.ToolTip = enabled ? "返回简洁查看模式 · Ctrl+T" : "开启像素分析、编辑和完整菜单 · Ctrl+T";
        AdvancedButton.Content = enabled ? "退出高级" : "高级工具";
        AdvancedButton.Background = enabled ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(43, 97, 157)) : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(48, 48, 48));
        if (enabled)
        {
            libraryVisible = profileVisible = informationVisible = false;
            toolsVisible = true;
            MinWidth = 980;
            if (Width < 980) Width = 980;
        }
        else
        {
            libraryVisible = toolsVisible = profileVisible = informationVisible = false;
            CompareToggle.IsChecked = false;
            foreach (var c in canvases.Values) { c.Tool = CanvasTool.Pan; c.Crosshair = null; c.ClearSelections(); }
            MinWidth = 960;
        }
        UpdatePanelLayout();
        BuildViewports();
        if (enabled) await EnsureVisibleAnalysisAsync();
        else { analysisGeneration++; ClearProfile(); Status("普通查看模式 · 滚轮缩放，中键拖动平移"); }
    }
    private void UpdatePanelLayout()
    {
        void Column(bool show, FrameworkElement panel, FrameworkElement splitter, ColumnDefinition column, ColumnDefinition gap, double width)
        {
            panel.Visibility = splitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            column.MinWidth = show ? 150 : 0;
            column.Width = new GridLength(show ? width : 0);
            gap.Width = new GridLength(show ? 5 : 0);
        }
        Column(libraryVisible, LibraryPanel, LibrarySplitter, LibraryColumn, LibraryGap, libraryWidth);
        Column(AdvancedEnabled && toolsVisible, ToolsPanel, ToolsSplitter, ToolsColumn, ToolsGap, toolsWidth);
        bool profile = AdvancedEnabled && profileVisible;
        ProfilePanel.Visibility = ProfileSplitter.Visibility = profile ? Visibility.Visible : Visibility.Collapsed;
        ProfileRow.MinHeight = profile ? 140 : 0;
        ProfileRow.Height = new GridLength(profile ? profileHeight : 0);
        ProfileGap.Height = new GridLength(profile ? 5 : 0);
        InformationBar.Visibility = informationVisible ? Visibility.Visible : Visibility.Collapsed;
        foreach (var c in canvases.Values)
        {
            c.AnalysisEnabled = AdvancedEnabled && toolsVisible && c.Document?.IsLoaded == true;
            if (!c.AnalysisEnabled) { c.Crosshair = null; c.InvalidateVisual(); }
        }
        lastPixelX = lastPixelY = int.MinValue;
        RefreshLibrary();
    }
    private void LibraryToggle_Click(object sender, RoutedEventArgs e)
    {
        if (libraryVisible) libraryWidth = Math.Max(160, LibraryColumn.ActualWidth);
        libraryVisible = !libraryVisible; UpdatePanelLayout();
    }
    private void ToolsToggle_Click(object sender, RoutedEventArgs e)
    {
        if (!AdvancedEnabled) return;
        if (toolsVisible) toolsWidth = Math.Max(240, ToolsColumn.ActualWidth);
        toolsVisible = !toolsVisible; UpdatePanelLayout();
    }
    private void ProfileToggle_Click(object sender, RoutedEventArgs e)
    {
        if (!AdvancedEnabled) return;
        if (profileVisible) profileHeight = Math.Max(140, ProfileRow.ActualHeight);
        profileVisible = !profileVisible; UpdatePanelLayout();
    }
    private void InfoToggle_Click(object sender, RoutedEventArgs e) { informationVisible = !informationVisible; UpdatePanelLayout(); }
    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button) { menu.PlacementTarget = button; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true; }
    }
    private async Task<bool> EnsureActiveDataAsync()
    {
        if (active == null) return false;
        var doc = active;
        try
        {
            if (!doc.IsLoaded) Status("正在后台读取原始精度数据…");
            await doc.EnsureLoadedAsync();
            return active == doc;
        }
        catch (Exception ex) { Error(ex); return false; }
    }
    private async Task EnsureVisibleAnalysisAsync()
    {
        if (!AdvancedEnabled) return;
        int generation = ++analysisGeneration;
        var visible = canvases.Keys.ToArray();
        try
        {
            await Task.WhenAll(visible.Select(d => d.EnsureLoadedAsync()));
            if (generation != analysisGeneration || !AdvancedEnabled) return;
            foreach (var c in canvases.Values)
            {
                c.AnalysisEnabled = toolsVisible && c.Document?.IsLoaded == true;
                c.Tool = tool; c.Refresh();
            }
            UpdateInfo(); Status("高级工具已就绪 · 像素与剖面使用原始精度数据");
        }
        catch (Exception ex) { if (generation == analysisGeneration) Error(ex); }
    }
    private void CheckAssociationPath()
    {
        try
        {
            var executable = Environment.ProcessPath;
            var stale = executable == null ? null : WindowsIntegration.FindStaleOpenCommand(executable);
            AssociationNotice.Visibility = stale == null ? Visibility.Collapsed : Visibility.Visible;
            AssociationNotice.ToolTip = stale == null ? null : "系统当前命令：" + stale + "\n当前版本：" + executable;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { Status("无法检查默认打开路径：" + ex.Message); }
    }
    private void DismissAssociation_Click(object sender, RoutedEventArgs e) => AssociationNotice.Visibility = Visibility.Collapsed;
    private void DefaultApp_Click(object sender, RoutedEventArgs e)
    {
        string? executable = Environment.ProcessPath;
        if (executable == null) return;
        if (MessageBox.Show(this,
            "将 ImageView 注册到当前用户的「打开方式」候选列表，然后打开 Windows 默认应用设置。\n\n请在系统设置中搜索 ImageView 并选择图片格式；Windows 10 也可点击「照片查看器」选择 ImageView，或右键图片 → 打开方式 → 选择其他应用 → 始终使用。\n\n不会自动替换现有默认程序，也不需要管理员权限。请先把便携程序放在长期保留的位置，移动后需重新注册。是否继续？\n\n当前程序：" + executable,
            "设为默认看图程序", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try { WindowsIntegration.RegisterCurrentUser(executable); CheckAssociationPath(); WindowsIntegration.OpenDefaultAppsSettings(); Status("已注册候选应用，请在 Windows 设置中完成默认程序选择。"); }
        catch (Exception ex) { Error(ex); }
    }
    private void UnregisterApp_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "移除当前用户下 ImageView 的候选应用注册。不会修改 Windows 已有的默认选择。\n\n如正在默认使用本软件，请先在系统设置中选择其他看图程序。继续移除？", "移除打开方式注册", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try { WindowsIntegration.UnregisterCurrentUser(); Status("已移除本软件的候选应用注册。"); } catch (Exception ex) { Error(ex); }
    }
}
