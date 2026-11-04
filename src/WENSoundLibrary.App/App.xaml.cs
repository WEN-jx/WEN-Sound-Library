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
    /// <summary>单实例互斥体名（Local = 按登录会话隔离，多用户/RDP 各自一份）。</summary>
    private const string SingleInstanceMutexName = @"Local\WEN.Sound.Library.SingleInstance";

    private Mutex? _singleInstanceMutex;
    private bool _ownsSingleInstance;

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

        // 单实例守卫：重复双击不再启动第二个进程。
        // 此前第二个实例会与已在运行的那个争用日志文件/SQLite，抛 IOException 后弹「初始化失败」，
        // 用户看到的就是“打开就报错”。现在改为唤起已有窗口后安静退出。
        if (!smoke && !TryAcquireSingleInstance())
        {
            ActivateRunningInstance();
            Shutdown();
            return;
        }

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

    /// <summary>尝试取得单实例所有权；已被占用时返回 false。</summary>
    private bool TryAcquireSingleInstance()
    {
        try
        {
            _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
            _ownsSingleInstance = createdNew;
            return createdNew;
        }
        catch (AbandonedMutexException)
        {
            // 上一个实例异常退出留下的互斥体：所有权已归我们，继续启动。
            _ownsSingleInstance = true;
            return true;
        }
        catch (Exception ex)
        {
            // 互斥体不可用（权限/命名对象限制）时不得阻塞启动：降级为允许启动。
            AppReports.Report($"单实例互斥体不可用（已放行启动）：{ex.Message}");
            return true;
        }
    }

    /// <summary>
    /// 唤起已运行实例的主窗口。对方可能还在初始化（窗口尚未创建），因此短暂重试；
    /// 实在找不到窗口就安静退出——绝不弹“初始化失败”。
    /// </summary>
    private static void ActivateRunningInstance()
    {
        const int SwRestore = 9;
        for (var attempt = 0; attempt < 12; attempt++)
        {
            var hwnd = FindWindowW(null, "WEN Sound Library");
            if (hwnd != IntPtr.Zero)
            {
                _ = ShowWindow(hwnd, SwRestore);
                _ = SetForegroundWindow(hwnd);
                return;
            }

            Thread.Sleep(250);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? lpClassName, string lpWindowName);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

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

        if (_singleInstanceMutex is not null)
        {
            try
            {
                if (_ownsSingleInstance)
                {
                    _singleInstanceMutex.ReleaseMutex();
                }

                _singleInstanceMutex.Dispose();
            }
            catch
            {
                // 释放失败不阻断退出
            }

            _singleInstanceMutex = null;
            _ownsSingleInstance = false;
        }

        base.OnExit(e);
    }
}
