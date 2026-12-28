using System.Windows;
using System.Windows.Threading;
using AndroidEmulatorLauncher.Services;

namespace AndroidEmulatorLauncher;

public partial class App : Application
{
    public App()
    {
        // 双保险：所有异常都可见
        DispatcherUnhandledException += (s, e) =>
        {
            ShowError("UI 未处理异常", e.Exception);
            e.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                ShowError("未处理异常", ex);
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            var settings = SettingsService.Load();
            ThemeService.Apply(settings.Theme);

            var window = new MainWindow();
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            ShowError("启动失败", ex);
            Shutdown(1);
        }
    }

    private static void ShowError(string title, Exception ex)
    {
        var msg = $"{title}\n\n" +
                  $"类型: {ex.GetType().FullName}\n" +
                  $"消息: {ex.Message}\n\n" +
                  $"位置:\n{ex.StackTrace}";
        try
        {
            MessageBox.Show(msg, "Android 模拟器启动器",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch { }
    }
}