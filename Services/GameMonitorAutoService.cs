using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace TubaWinUi3.Services;

/// <summary>
/// 游戏自动监控（TaskPeek 进程内版，无后端进程 / 无信号文件）：
/// 开启后每 2 秒轮询一次前台窗口，连续 2 次判定为全屏/无边框游戏后抛出
/// <see cref="GameStarted"/>；游戏窗口销毁/最小化后（3 次脱靶宽限）抛出
/// <see cref="GameEnded"/>。页面收到事件后用当前布局自动显示/关闭覆盖层。
///
/// 「是游戏」判据（两重，全部满足才算命中）：
///   a. 前台窗口属于非排除进程（外壳/浏览器/播放器/办公软件一律不算）；
///   b. 窗口接近全屏（≥93% 显示器面积 或 ≥97% 工作区面积，且不带标准标题栏）。
/// 检测线程只做判定，不碰 UI：事件回调里调用方自行 DispatcherQueue.TryEnqueue。
/// </summary>
public static class GameMonitorAutoService
{
    public const string EnabledSettingKey = "GameMonitorAutoEnabled";
    public const string PromptedSettingKey = "GameMonitorAutoPrompted";

    /// <summary>功能是否已开启（设置项）。</summary>
    public static bool IsEnabled => AppSettings.GetBool(EnabledSettingKey, false);

    /// <summary>检测线程当前是否在运行。</summary>
    public static bool IsRunning => Detector.IsRunning;

    /// <summary>首次询问弹窗是否已经展示过。</summary>
    public static bool HasPrompted => AppSettings.Get(PromptedSettingKey) is not null;

    public static void MarkPrompted() => AppSettings.Set(PromptedSettingKey, "1");

    /// <summary>检测到全屏游戏（后台线程回调，参数：窗口句柄、PID、进程名）。</summary>
    public static event Action<IntPtr, uint, string>? GameStarted;

    /// <summary>游戏窗口关闭/最小化（后台线程回调）。</summary>
    public static event Action? GameEnded;

    public static void SetEnabled(bool enabled)
    {
        AppSettings.Set(EnabledSettingKey, enabled);
        AppSettings.Flush();

        if (enabled) Detector.Start();
        else Detector.Stop();
    }

    /// <summary>主程序启动时调用（幂等）：设置里开着就拉起检测线程。</summary>
    public static void EnsureStarted()
    {
        if (IsEnabled) Detector.Start();
    }

    internal static void RaiseGameStarted(IntPtr hwnd, uint pid, string proc) => GameStarted?.Invoke(hwnd, pid, proc);
    internal static void RaiseGameEnded() => GameEnded?.Invoke();

    /// <summary>检测循环（单例线程）。</summary>
    private static class Detector
    {
        private const int PollIntervalMs = 2000;
        private const int ConfirmHits = 2;
        private const int MissTolerance = 3;

        private static readonly object Gate = new();
        private static Thread? _thread;
        private static volatile bool _stop;
        private static volatile bool _running;

        private static int _hits;
        private static int _misses;
        private static IntPtr _activeHwnd;
        private static uint _activePid;

        public static bool IsRunning => _running;

        public static void Start()
        {
            lock (Gate)
            {
                if (_running) return;
                _stop = false;
                _thread = new Thread(Loop)
                {
                    IsBackground = true,
                    Name = "TaskPeek-GameDetector",
                };
                _running = true;
                _thread.Start();
                LogService.Info(LogService.GameOverlay, "游戏自动监控：检测线程已启动");
            }
        }

        public static void Stop()
        {
            lock (Gate)
            {
                if (!_running) return;
                _stop = true;
                _running = false;
                _thread = null;
                _hits = _misses = 0;
                _activeHwnd = IntPtr.Zero;
                _activePid = 0;
                LogService.Info(LogService.GameOverlay, "游戏自动监控：检测线程已停止");
            }
        }

        private static void Loop()
        {
            while (!_stop)
            {
                try { Tick(); }
                catch (Exception ex) { LogService.Warn(LogService.GameOverlay, $"游戏监控：检测轮询异常 {ex.GetType().Name} {ex.Message}"); }
                Thread.Sleep(PollIntervalMs);
            }
        }

        private static void Tick()
        {
            var candidate = DetectForegroundGame();

            if (candidate is not null)
            {
                _misses = 0;
                var (hwnd, pid, proc) = candidate.Value;
                _hits++;
                if (_hits >= ConfirmHits && _activeHwnd != hwnd)
                {
                    _activeHwnd = hwnd;
                    _activePid = pid;
                    LogService.Info(LogService.GameOverlay, $"游戏自动监控：检测到全屏游戏 {proc}（PID {pid}）");
                    RaiseGameStarted(hwnd, pid, proc);
                }
                return;
            }

            _hits = 0;
            if (_activeHwnd == IntPtr.Zero) return;

            // 前台丢失 ≠ 游戏退出：只要游戏窗口还活着且未最小化就继续保留覆盖层。
            bool windowGone = !Native.IsWindow(_activeHwnd)
                              || Native.IsIconic(_activeHwnd)
                              || IsWindowCloaked(_activeHwnd);
            if (!windowGone)
            {
                _misses = 0;
                return;
            }

            _misses++;
            if (_misses >= MissTolerance)
            {
                LogService.Info(LogService.GameOverlay, "游戏自动监控：游戏窗口已关闭/最小化，关闭覆盖层");
                _activeHwnd = IntPtr.Zero;
                _activePid = 0;
                _misses = 0;
                RaiseGameEnded();
            }
        }

        private static (IntPtr Hwnd, uint Pid, string Proc)? DetectForegroundGame()
        {
            var hwnd = Native.GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return null;
            if (!Native.GetWindowThreadProcessId(hwnd, out uint pid) || pid == 0) return null;
            if (pid == (uint)Environment.ProcessId) return null;
            if (!Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd) || IsWindowCloaked(hwnd)) return null;
            if (IsShellWindowClass(hwnd)) return null;

            string? proc = GetProcessName((int)pid);
            if (string.IsNullOrEmpty(proc) || GameProcessFilter.IsExcluded(proc)) return null;
            if (!IsForegroundFullScreen(hwnd)) return null;
            return (hwnd, pid, proc);
        }

        /// <summary>≥93% 显示器面积 / ≥97% 工作区面积，且没有标准标题栏。</summary>
        private static bool IsForegroundFullScreen(IntPtr hwnd)
        {
            if (!Native.GetWindowRect(hwnd, out var wr)) return false;
            long style = Native.GetWindowStyle(hwnd);
            if ((style & Native.WS_CAPTION) != 0) return false;

            var monitor = Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST);
            if (monitor == IntPtr.Zero) return false;
            var mi = new Native.MONITORINFO { cbSize = (uint)Marshal.SizeOf<Native.MONITORINFO>() };
            if (!Native.GetMonitorInfoW(monitor, ref mi)) return false;

            double monitorCover = (double)AreaIntersect(wr, mi.rcMonitor) / Math.Max(1, Area(mi.rcMonitor));
            double workCover = (double)AreaIntersect(wr, mi.rcWork) / Math.Max(1, Area(mi.rcWork));
            return monitorCover >= 0.93 || workCover >= 0.97;

            static long Area(Native.RECT r) => (long)Math.Max(0, r.Right - r.Left) * Math.Max(0, r.Bottom - r.Top);
            static long AreaIntersect(Native.RECT a, Native.RECT b) => Area(new Native.RECT
            {
                Left = Math.Max(a.Left, b.Left),
                Top = Math.Max(a.Top, b.Top),
                Right = Math.Min(a.Right, b.Right),
                Bottom = Math.Min(a.Bottom, b.Bottom),
            });
        }

        private static bool IsShellWindowClass(IntPtr hwnd)
        {
            var buffer = new StringBuilder(256);
            if (Native.GetClassNameW(hwnd, buffer, buffer.Capacity) <= 0) return false;
            return GameProcessFilter.IsExcludedWindowClass(buffer.ToString());
        }

        private static bool IsWindowCloaked(IntPtr hwnd)
        {
            try
            {
                int cloaked = 0;
                int hr = Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_CLOAKED, out cloaked, sizeof(int));
                return hr == 0 && cloaked != 0;
            }
            catch { return false; }
        }

        private static string? GetProcessName(int pid)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                return p.ProcessName;
            }
            catch { return null; }
        }
    }

    private static class Native
    {
        public const uint MONITOR_DEFAULTTONEAREST = 2;
        public const int DWMWA_CLOAKED = 14;
        public const int GWL_STYLE = -16;
        public const long WS_CAPTION = 0x00C00000;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO
        {
            public uint cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO info);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

        public static long GetWindowStyle(IntPtr hwnd) =>
            IntPtr.Size == 8 ? (long)GetWindowLongPtr64(hwnd, GWL_STYLE) : GetWindowLong32(hwnd, GWL_STYLE);
    }
}

/// <summary>
/// 进程排除名单（游戏判定专用）：统计层可以记录浏览器帧数，
/// 但自动覆盖层绝不把浏览器 / 播放器 / 系统外壳当成游戏。
/// </summary>
internal static class GameProcessFilter
{
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    {
        // 桌面外壳与系统
        "explorer", "dwm", "winlogon", "csrss", "smss", "services", "lsass", "wininit",
        "svchost", "dllhost", "conhost", "taskhostw", "sihost", "ctfmon", "fontdrvhost",
        "RuntimeBroker", "ApplicationFrameHost", "SearchHost", "SearchApp",
        "ShellExperienceHost", "StartMenuExperienceHost", "TextInputHost",
        "ShellHost", "ShellHostApp", "ShellHostCore", "Widgets", "WidgetService", "msedgewebview2",
        // Xbox Game Bar 浮层
        "GameBar", "GameBarFTServer", "XboxGameBarWidgets",
        // 锁屏 / 登录界面
        "LockApp", "LogonUI", "Windows.UI.Logon", "CredentialUIBroker",
        // 系统 AI / 截屏辅助覆盖层
        "ClickToDo", "SnippingTool", "ScreenSketch", "ScreenClippingHost",
        // 浏览器（全屏视频/网页游戏会误报）
        "msedge", "chrome", "firefox", "iexplore", "opera", "brave", "vivaldi", "360se",
        "360chrome", "QQBrowser", "SogouExplorer", "baidunetdisk",
        // 视频/媒体播放器
        "vlc", "potplayer", "wmplayer", "mpc-hc", "mpc-hc64", "cinema", "dandanplay",
        "bilibili", "Netease_Music", "CloudMusic", "QQMusic", "KuGou", "KwMusic",
        // 工具箱 / 任务管理器自身
        "TubaWinUi3", "TaskPeek", "LiteMonitor",
        // 教学白板
        "EasyWhiteBoard", "EasiNote", "EasiCamera", "Seewo",
        // 通讯与办公
        "Teams", "WeChat", "QQ", "DingTalk", "Feishu", "Lark", "Zoom", "wemeetapp",
        "WINWORD", "EXCEL", "POWERPNT", "OUTLOOK", "mspaint", "notepad",
        // 系统与调试
        "System", "Idle", "MemCompression", "Registry", "Taskmgr", "devenv", "MSBuild",
        "PerfWatson2", "ServiceHub", "Code", "WindowsTerminal", "OpenConsole",
    };

    public static bool IsExcluded(string processName) => Excluded.Contains(processName);

    private static readonly HashSet<string> ExcludedWindowClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW",
        "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "TaskSwitcherWnd", "ForegroundStaging",
    };

    public static bool IsExcludedWindowClass(string className) => ExcludedWindowClasses.Contains(className);
}
