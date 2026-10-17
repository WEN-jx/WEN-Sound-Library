using System.Windows;
using System.Windows.Threading;
using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.App.Views;

namespace WENSoundLibrary.App;

/// <summary>
/// 应用入口：无 StartupUri；OnStartup 构建 AppHost（DI 装配）并显示主窗口。
/// 支持 --smoke：只完成初始化（建库/迁移/服务装配/Platform 尽力启动）后打印 SMOKE OK 并退出（码 0）。
/// 支持 --data-root=<目录>：将数据/日志根目录重定向到指定目录（独立测试部署用，不传时为默认路径）。
/// 铁律：Platform 不可用不得阻止启动（AppHost 内已尽力而为）。
/// 注意：初始化在后台线程执行，避免与 UI Dispatcher 形成“同步阻塞等异步”死锁；
/// 完成后经 Dispatcher 回贴 UI 线程创建窗口。
/// </summary>
public partial class App : System.Windows.Application
{
    private AppHost? _host;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

#if DEBUG
        // Debug 期把 XAML 绑定错误输出到控制台（施工单：验证无明显绑定错误）。
        var binding = System.Diagnostics.PresentationTraceSources.DataBindingSource;
        binding.Switch.Level = System.Diagnostics.SourceLevels.Warning;
        binding.Listeners.Add(new System.Diagnostics.ConsoleTraceListener());
#endif

        var smoke = e.Args.Any(a => string.Equals(a, "--smoke", StringComparison.OrdinalIgnoreCase));

        // 独立测试部署：--data-root=<目录> 将数据/日志根目录重定向到指定目录
        // （默认不传时为 %LOCALAPPDATA%\WEN Sound Library，行为与历史版本一致）。
        var dataRoot = e.Args
            .FirstOrDefault(a => a.StartsWith("--data-root=", StringComparison.OrdinalIgnoreCase))
            is string dataRootArg ? dataRootArg["--data-root=".Length..].Trim() : null;

        _ = Task.Run(async () =>
        {
            AppHost? host = null;
            try
            {
                host = new AppHost(dataRoot);
                // 只做初始化与迁移：不建窗口、不进入消息循环，headless 安全。
                await host.InitializeAsync();
                if (dataRoot is not null)
                {
                    host.Log.Info($"使用独立数据目录：{host.RootDirectory}");
                }
            }
            catch (Exception ex)
            {
                var message = $"初始化失败：{ex}";
                if (smoke)
                {
                    Console.Error.WriteLine($"SMOKE FAIL: {message}");
                    Environment.Exit(2);
                    return;
                }

                Dispatcher.Invoke(() => System.Windows.MessageBox.Show(
                    message, "WEN Sound Library", MessageBoxButton.OK, MessageBoxImage.Error));
                Dispatcher.InvokeShutdown();
                return;
            }

            _host = host;

            if (smoke)
            {
                Console.WriteLine("SMOKE OK");
                await host.ShutdownAsync();
                Environment.Exit(0);
                return;
            }

            try
            {
                Dispatcher.Invoke(() =>
                {
                    var mainWindow = new MainWindow(host);
                    MainWindow = mainWindow;
                    mainWindow.Show();
                });
            }
            catch (Exception ex)
            {
                // 主窗口创建失败必须响亮：记日志 + 错误框 + 干净退出，绝不静默挂着（曾因静默吞异常
                // 导致 LibraryNavView 误用 Window 根元素时 GUI 无法启动却无任何症状）。
                AppReports.Report(ex, "主窗口创建");
                Dispatcher.Invoke(() => System.Windows.MessageBox.Show(
                    $"主窗口创建失败：{ex}", "WEN Sound Library", MessageBoxButton.OK, MessageBoxImage.Error));
                Dispatcher.InvokeShutdown();
            }
        });
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // UI 线程未处理异常：展示到状态区并保持运行（绑定/交互错误不静默）。
        AppReports.Report(e.Exception, "UI 异常");
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_host is not null && _host.Initialized)
        {
            try
            {
                _host.ShutdownAsync().GetAwaiter().GetResult();
            }
            catch
            {
                // 退出阶段失败不阻断关闭
            }
        }

        base.OnExit(e);
    }
}
