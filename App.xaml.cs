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
        StartupTrace.Mark("OnLaunched 进入");
        // 免 UAC 链路：先合并计划任务意图参数、处理注册/删除请求，再决定是否转交计划任务拉起提权实例。
        var effectiveArgs = ScheduledElevation.ResolveLaunchArgs(Environment.GetCommandLineArgs().Skip(1).ToArray());
        effectiveArgs = ScheduledElevation.HandleSetupArgs(effectiveArgs);
        LaunchArgs.Initialize(effectiveArgs);
        if (ScheduledElevation.TryRunViaTask(effectiveArgs))
        {
            Environment.Exit(0);
            return;
        }
        StartupTrace.Mark("提权链路判定完成");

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

        // 本地化要扫 Strings 目录建字典（约 120ms），放后台先跑，
        // 主线程同时做注册表校正和窗口骨架，最后再等它。
        var localization = Task.Run(Services.LocalizationService.Initialize);

        // 升级后 LocalAppData 里的旧版本解包副本会一直堆着（每个约 200 MB），
        // 后台清掉非当前版本；正在作为管理员实例运行的旧副本删不掉就跳过。
        // 必须让开首帧：删除上百 MB 目录会和加载 dll 抢磁盘，反而拖慢启动。
        if (ScheduledElevation.IsPackagedContext)
            _ = Task.Delay(TimeSpan.FromSeconds(20)).ContinueWith(_ => CleanupStaleUnpackedCopies(), TaskScheduler.Default);

        // 如果接管已经开启，但注册表里记的是旧的 TaskPeek 路径（比如从 Debug 目录启用过），
        // 发行版启动时自动把 Debugger 修正到当前 exe，避免 Task Manager 一直拉起旧路径。
        try { TaskManagerReplacementService.RefreshPath(); } catch { }
        StartupTrace.Mark("接管路径校正完成");

        // 主题必须在页面创建前应用，否则代码画刷会先固化成错误的颜色。
        _window = new MainWindow();
        StartupTrace.Mark("MainWindow 构造完成");
        Services.ThemeService.ApplySavedTheme();

        // 先把窗口亮出来，再填内容：页面构造要 150ms 以上，
        // 让用户先看到窗口出现，比干等一个完整的首帧更快。
        _window.Activate();
        StartupTrace.Mark("窗口已激活");

        try { localization.GetAwaiter().GetResult(); } catch { }
        StartupTrace.Mark("本地化就绪");

        if (_window is MainWindow mainWindow)
            mainWindow.InitializeContent();
        StartupTrace.Mark("首页内容创建完成");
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

        // MSIX 包内 exe 位于 C:\Program Files\WindowsApps\...，带包标识的进程
        // 永远不可能以提升权限运行（AppModel 硬限制）。对它 ShellExecute(runas)
        // 的结果是：UAC 正常弹出、点“是”之后由 AppModel 拒绝创建进程，
        // 界面上表现为“确认完什么都没发生”。
        // 绕开办法是启动一份包外副本：副本没有包标识，runas 能起真正的管理员进程。
        if (ScheduledElevation.IsPackagedContext)
            return TryRelaunchElevatedFromUnpackedCopy(args, out detail);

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

    /// <summary>MSIX 解包目录根：%LOCALAPPDATA%\TaskPeek\unpacked\&lt;版本号&gt;。</summary>
    private static string UnpackedRoot
    {
        get
        {
            var version = typeof(App).Assembly.GetName().Version?.ToString() ?? "0.0.0.0";
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TaskPeek", "unpacked", version);
        }
    }

    /// <summary>
    /// 把包内容复制到用户目录后提权启动副本。
    /// 副本是无包标识的普通 exe：管理员权限、计划任务、IFEO 接管全部可用。
    /// 首次需要复制（约 1~3 秒），之后直接复用，只在版本变化时重建。
    /// </summary>
    private static bool TryRelaunchElevatedFromUnpackedCopy(string[] args, out string detail)
    {
        detail = "";
        try
        {
            var root = UnpackedRoot;
            var exe = Path.Combine(root, "TaskPeek.exe");
            var ready = Path.Combine(root, ".ready");

            if (!File.Exists(ready) || !File.Exists(exe))
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Directory.CreateDirectory(root);
                CopyDirectory(AppContext.BaseDirectory, root);
                File.WriteAllText(ready, DateTime.UtcNow.ToString("O"));
            }

            var start = new ProcessStartInfo(exe)
            {
                // 这里绝不能用 runas：本方法运行在 MSIX 包内（带包标识），
                // 包内进程发起 ShellExecute(runas) 时 UAC 会正常弹出，但点「是」后
                // AppModel 会拒绝创建提升的进程——没有进程、没有异常、没有事件日志，
                // 用户看到的就是「确认完什么都没发生」。目标 exe 在包外也救不了，限制在发起方。
                // 正确做法：以普通权限拉起包外副本（普通 ShellExecute 不受影响），
                // 副本自己是无包标识进程，它内部再 runas 自己就能正常提权。
                UseShellExecute = true,
                WorkingDirectory = root,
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

    /// <summary>清理非当前版本的解包副本（升级后会留在 LocalAppData，每个约 200 MB）。</summary>
    private static void CleanupStaleUnpackedCopies()
    {
        try
        {
            var root = Path.GetDirectoryName(UnpackedRoot);
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
            var current = Path.GetFileName(UnpackedRoot);
            foreach (var dir in Directory.GetDirectories(root))
            {
                if (string.Equals(Path.GetFileName(dir), current, StringComparison.OrdinalIgnoreCase)) continue;
                try { Directory.Delete(dir, true); } catch { }
            }
        }
        catch { }
    }

    /// <summary>递归复制解包内容；跳过调试符号和残留文件。</summary>
    private static void CopyDirectory(string sourceDir, string targetDir)
    {
        foreach (var dir in Directory.GetDirectories(sourceDir, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceDir, dir);
            // AppX 会在这里放一些只读/虚拟目录，复制会失败，直接跳过
            if (relative.StartsWith("AppX", StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.Combine(targetDir, relative));
        }

        foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceDir, file);
            if (relative.StartsWith("AppX", StringComparison.OrdinalIgnoreCase)) continue;
            var ext = Path.GetExtension(file);
            if (ext.Equals(".pdb", StringComparison.OrdinalIgnoreCase)) continue;

            var destination = Path.Combine(targetDir, relative);
            var parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            File.Copy(file, destination, true);
        }
    }

    public static void RequestExit()
    {
        IsExiting = true;
        MainWindow?.Close();
    }
}
