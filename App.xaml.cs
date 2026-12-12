using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using TubaWinUi3.Services;

namespace TubaWinUi3;

public partial class App : Application
{
    private Window? _window;

    public static Window? MainWindow => (Current as App)?._window;

    /// <summary>精简模式标记，页面在关闭常驻资源监控时会读取。</summary>
    public static bool IsLiteMode { get; set; }

    /// <summary>是否正在退出（后台维护任务据此跳过提示）。</summary>
    public static bool IsExiting { get; private set; }

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            try { Log.Write("UnhandledException", e.Exception); } catch { }
            e.Handled = true;
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // 免 UAC 链路：先合并计划任务意图参数、处理注册/删除请求，再决定是否转交计划任务拉起提权实例。
        var effectiveArgs = ScheduledElevation.ResolveLaunchArgs(Environment.GetCommandLineArgs().Skip(1).ToArray());
        effectiveArgs = ScheduledElevation.HandleSetupArgs(effectiveArgs);
        LaunchArgs.Initialize(effectiveArgs);
        if (ScheduledElevation.TryRunViaTask(effectiveArgs))
        {
            Environment.Exit(0);
            return;
        }

        // 清单保持 asInvoker，程序自己在首帧前请求 UAC：
        // 这样既能保证设置页/服务/硬件监控拿到管理员令牌，也不会让 IFEO 的
        // taskmgr.exe 调试器因为清单要求提权而直接报“请求的操作需要提升”。
#if DEBUG
        // 仅 Debug 构建保留的无提权启动开关，用于本机 UI 自动化截图；Release 永远不会走这里。
        bool skipElevation = effectiveArgs
            .Any(a => string.Equals(a, "--no-elevate", StringComparison.OrdinalIgnoreCase));
#else
        bool skipElevation = false;
#endif
        // MSIX 包内不允许 runas 自己（会脱离包上下文），直接以当前权限运行。
        if (!ScheduledElevation.IsPackagedContext && !skipElevation && !TaskManagerReplacementService.IsElevated)
        {
            if (TryRelaunchElevated(LaunchArgs.All, out var detail))
            {
                Environment.Exit(0);
                return;
            }

            ShowPermissionError(detail);
            Environment.Exit(0);
            return;
        }

        Services.LocalizationService.Initialize();

        // 如果接管已经开启，但注册表里记的是旧的 TaskPeek 路径（比如从 Debug 目录启用过），
        // 发行版启动时自动把 Debugger 修正到当前 exe，避免 Task Manager 一直拉起旧路径。
        try { TaskManagerReplacementService.RefreshPath(); } catch { }

        _window = new MainWindow();
        // 主题要等窗口 Content 建好后再应用；页面延后到这里创建，避免
        // 进程表/详情在系统主题之外先固化成错误的代码画刷。
        Services.ThemeService.ApplySavedTheme();
        if (_window is MainWindow mainWindow)
            mainWindow.InitializeContent();
        _window.Activate();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);

    private static void ShowPermissionError(string detail)
    {
        try
        {
            var text = "TaskPeek 需要管理员权限来完成硬件监控和任务管理器接管。\n\n请在弹出的 UAC 窗口中选择「是」；如果已取消，请重新打开 TaskPeek。";
            if (!string.IsNullOrWhiteSpace(detail)) text += $"\n\n{detail}";
            MessageBox(IntPtr.Zero, text, "TaskPeek 需要管理员权限", 0x10);
        }
        catch { }
    }

    public static bool TryRelaunchElevated(string[] args, out string detail)
    {
        detail = "";
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) { detail = "找不到程序路径"; return false; }
            var start = new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory,
                Arguments = string.Join(' ', args.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))
            };
            Process.Start(start);
            return true;
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            return false;
        }
    }

    public static void RequestExit()
    {
        IsExiting = true;
        MainWindow?.Close();
    }
}
