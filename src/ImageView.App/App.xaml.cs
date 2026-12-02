using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace ImageView.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        if (e.Args.SequenceEqual(new[] { "--register-open-with" }))
        {
            try { WindowsIntegration.RegisterCurrentUser(Environment.ProcessPath!); Shutdown(0); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "更新打开方式失败"); Shutdown(1); }
            return;
        }
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        if (e.Args.Contains("--smoke-test") || e.Args.Contains("--viewing-test"))
        {
            window.Dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    if (e.Args.Contains("--viewing-test")) await ViewingPerformanceTest.Run(window, e.Args);
                    else await SmokeTest.Run(window, e.Args);
                    Shutdown(0);
                }
                catch (Exception ex)
                {
                    var folder = SmokeTest.OutputFolder(e.Args);
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(Path.Combine(folder, "failure.txt"), ex.ToString());
                    Shutdown(1);
                }
            }, DispatcherPriority.ApplicationIdle);
        }
        else if (e.Args.Length > 0)
        {
            var images = StartupImages.Resolve(e.Args);
            window.Dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await window.OpenFilesAsync(images);
                    if (e.Args.Contains("--verify-shell-startup"))
                    {
                        await ShellStartupTest.Verify(window, images);
                        Shutdown(0);
                    }
                }
                catch (Exception ex)
                {
                    if (!e.Args.Contains("--verify-shell-startup")) throw;
                    ShellStartupTest.Fail(ex);
                    Shutdown(1);
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show("操作未完成：\n" + e.Exception.Message + "\n\n原始文件不会被自动覆盖。", "ImageView", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
