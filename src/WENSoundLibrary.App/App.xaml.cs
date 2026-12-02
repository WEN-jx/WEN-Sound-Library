using System.Windows;
using System.Windows.Threading;
using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.App.Views;

namespace WENSoundLibrary.App;

/// <summary>
/// 应用入口：无 StartupUri；OnStartup 构建 AppHost（DI 装配）并显示主窗口。
/// 支持 --smoke：只完成初始化（建库/迁移/服务装配/Platform 尽力启动）后打印 SMOKE OK 并退出（码 0）。
/// 支持 --data-root=<目录>：把数据/日志根目录重定向到指定目录（测试部署用，优先于用户设置）。
/// 支持 --migrate-data=<目录>|default：不开界面直接把数据搬到指定位置，成功后退出（排障/脚本迁移）。
/// 支持 --restart：数据搬迁后自动重启时使用，先等旧实例释放单实例锁再接管。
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

    /// <summary>
    /// 启动时需要告知用户的情况（例如原数据目录所在磁盘未连接，已退回默认目录）。
    /// 主窗口加载完成后显示在状态栏，不弹窗打断启动。
    /// </summary>
    public static string? StartupNotice { get; private set; }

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

        // 排障：只打印探测到的外部音频编辑器就退出（不建库、不建窗口）。
        if (e.Args.Any(a => string.Equals(a, "--detect-editors", StringComparison.OrdinalIgnoreCase)))
        {
            var editors = Infrastructure.ExternalEditorCatalog.Detect();
            if (editors.Count == 0)
            {
                Console.WriteLine("未探测到外部编辑器");
            }
            else
            {
                foreach (var editor in editors)
                {
                    Console.WriteLine($"{editor.Name}\t{editor.Path}");
                }
            }

            Shutdown(0);
            return;
        }

        // 数据搬迁后自动重启时带 --restart：等旧进程释放单实例互斥体，避免新实例
        // 误判为“已经在运行”而立刻退出（旧进程还在做退出清理的那一两秒）。
        var restart = e.Args.Any(a => string.Equals(a, "--restart", StringComparison.OrdinalIgnoreCase));

        // 单实例守卫：重复双击不再启动第二个进程。
        // 此前第二个实例会与已在运行的那个争用日志文件/SQLite，抛 IOException 后弹「初始化失败」，
        // 用户看到的就是“打开就报错”。现在改为唤起已有窗口后安静退出。
        if (!smoke && !TryAcquireSingleInstance(waitForExisting: restart))
        {
            ActivateRunningInstance();
            Shutdown();
            return;
        }

        // 数据根目录：--data-root=<目录> 优先（独立测试部署），其次用户设置的位置，
        // 最后才是默认的 %LOCALAPPDATA%\WEN Sound Library。
        var cliDataRoot = e.Args
            .FirstOrDefault(a => a.StartsWith("--data-root=", StringComparison.OrdinalIgnoreCase))
            is string dataRootArg ? dataRootArg["--data-root=".Length..].Trim() : null;
        var dataRoot = DataRootLocator.Resolve(cliDataRoot, out var rootNotice);
        StartupNotice = rootNotice;

        // 支持 --migrate-data=<目录>|default：不开界面直接把数据搬到指定位置（排障/脚本迁移用）。
        var migrateTarget = e.Args
            .FirstOrDefault(a => a.StartsWith("--migrate-data=", StringComparison.OrdinalIgnoreCase))
            is string migrateArg ? migrateArg["--migrate-data=".Length..].Trim() : null;

        _ = Task.Run(async () =>
        {
            AppHost? host = null;
            try
            {
                host = new AppHost(dataRoot);
                // 只做初始化与迁移：不建窗口、不进入消息循环，headless 安全。
                await host.InitializeAsync();
                if (!string.Equals(host.RootDirectory, DataRootLocator.DefaultRoot, StringComparison.OrdinalIgnoreCase))
                {
                    host.Log.Info($"使用自定义数据目录：{host.RootDirectory}");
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

            if (migrateTarget is not null)
            {
                var outcome = string.Equals(migrateTarget, "default", StringComparison.OrdinalIgnoreCase)
                    ? await DataRootMigrator.ResetToDefaultAsync(host)
                    : await DataRootMigrator.MigrateAsync(host, migrateTarget);
                Console.WriteLine(outcome.Message);
                await host.ShutdownAsync();
                Environment.Exit(outcome.Success ? 0 : 3);
                return;
            }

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
    /// <param name="waitForExisting">
    /// true = 旧实例正在退出（数据搬迁后的自动重启），先等它释放互斥体再接管，最多等 15 秒。
    /// </param>
    private bool TryAcquireSingleInstance(bool waitForExisting = false)
    {
        try
        {
            if (waitForExisting)
            {
                // 用不持有的方式打开命名互斥体，再轮询等待旧进程释放。
                _singleInstanceMutex = new Mutex(initiallyOwned: false, SingleInstanceMutexName);
                for (var attempt = 0; attempt < 75; attempt++)
                {
                    if (_singleInstanceMutex.WaitOne(200))
                    {
                        _ownsSingleInstance = true;
                        return true;
                    }
                }

                return false;
            }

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
