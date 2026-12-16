using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TubaWinUi3.Pages;
using TubaWinUi3.Services;
using Windows.Graphics;

namespace TubaWinUi3;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        StartupTrace.Mark("MainWindow 构造开始");
        InitializeComponent();
        StartupTrace.Mark("MainWindow InitializeComponent 完成");
        Title = "TaskPeek 任务管理器";

        TryApplyBackdrop();
        TryApplyNativeShell();
        ApplyWindowPreferences();
        ApplyPageTransitionPreference();
        AppWindow.Changed += (_, _) => UpdateTaskbarVisibility();

        RootGrid.ActualThemeChanged += (_, _) => ApplyTitleBarTheme(RootGrid.ActualTheme);
        Activated += (_, _) =>
        {
            ApplyTitleBarTheme(RootGrid.ActualTheme);
            if (!_sized) SizeToWorkArea();
        };

        AppWindow.SetIcon("Assets/AppIcon.ico");
        // 顶栏搜索随窗口宽度伸缩：窄窗口先收品牌文字，再缩搜索胶囊。
        TitleBarRoot.SizeChanged += (_, e) => UpdateTitleBarLayout(e.NewSize.Width);
        LocalizationService.LanguageChanged += ApplyLocalization;
        // 构造里不再刷一次文案：启动时本地化还在后台跑，此刻只能拿到 fallback，
        // 白跑一遍还要走几十次字典查询；统一放到 InitializeContent 里补。
        StartupTrace.Mark("MainWindow 构造完成");
    }

    /// <summary>
    /// 页面内容延后到主题应用之后创建，避免页面里的代码画刷在系统主题与
    /// 用户选择不一致时先以错误主题初始化。
    /// </summary>
    public void InitializeContent()
    {
        // 启动时本地化在后台跑，窗口骨架先出来；这里补一次文案刷新。
        ApplyLocalization();
        if (ContentFrame.Content is null)
            ContentFrame.Navigate(typeof(HardwareDetailPage));
        AttachPageSearch();
        StartupTrace.Mark("首页内容填充完成");
    }

    #region 顶栏搜索

    private void AttachPageSearch()
    {
        if (CurrentPage is not { } page) return;
        page.ModeChanged -= Page_ModeChanged;
        page.ModeChanged += Page_ModeChanged;
        UpdateSearchVisibility(page.CurrentMode);
        page.SyncSearchFromShell(TitleSearchBox.Text);
    }

    private void Page_ModeChanged(string mode) => UpdateSearchVisibility(mode);

    /// <summary>搜索只过滤进程列表：只有进程页让顶栏搜索出现，其他页把位置让给拖动区。</summary>
    private void UpdateSearchVisibility(string mode)
    {
        TitleSearchBox.Visibility = mode == "Processes" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TitleSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        => CurrentPage?.SyncSearchFromShell(TitleSearchBox.Text);

    private void TitleSearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        // 不做建议列表：输入即过滤进程列表（和任务管理器搜进程一致）。
        sender.IsSuggestionListOpen = false;
        CurrentPage?.SyncSearchFromShell(sender.Text);
    }

    /// <summary>窄窗口顶栏：先隐藏品牌文字，再把搜索框缩窄，保证不被系统按钮挤压。</summary>
    private void UpdateTitleBarLayout(double width)
    {
        if (width <= 0) return;
        BrandPanel.Visibility = width >= 900 ? Visibility.Visible : Visibility.Collapsed;
        // 极窄时先收掉“更多”，把顶栏位置留给置顶按钮，避免右侧按钮被裁出窗口。
        MoreButton.Visibility = width < 640 ? Visibility.Collapsed : Visibility.Visible;
        TitleSearchBox.Width = width < 460 ? 88 : width < 560 ? 120 : width < 900 ? 200 : 280;
        TitleSearchBox.Margin = width < 460
            ? new Thickness(4, 0, 4, 0)
            : width < 900 ? new Thickness(8, 0, 6, 0) : new Thickness(14, 0, 10, 0);
        // 太窄时占位文案退回两字，保证不被省略成“搜索…”。
        TitleSearchBox.PlaceholderText = width < 560
            ? L("SearchShort", "搜索")
            : L("SearchPlaceholder", "搜索进程名称或 PID");
    }

    #endregion

    /// <summary>标题栏、更多菜单和“关于”对话框跟随界面语言。</summary>
    private void ApplyLocalization()
    {
        Title = L("TP_WindowTitle", "TaskPeek 任务管理器");
        BrandSubtitle.Text = L("TP_BrandSubtitle", "任务管理器");
        ToolTipService.SetToolTip(NavToggleButton, L("TP_TogglePaneTip", "展开 / 收起导航栏"));
        AutomationProperties.SetName(NavToggleButton, L("TP_TogglePane", "展开或收起导航"));
        ToolTipService.SetToolTip(MoreButton, L("TP_MoreTip", "更多选项"));
        AutomationProperties.SetName(MoreButton, L("TP_More", "更多选项"));
        TitleSearchBox.PlaceholderText = L("SearchPlaceholder", "搜索进程名称或 PID");
        UpdateTitleBarLayout(TitleBarRoot.ActualWidth);

        MenuRefreshItem.Text = L("TP_MenuRefresh", "刷新全部    F5");
        MenuExportItem.Text = L("TP_MenuExport", "导出硬件报告");
        MenuModeSubItem.Text = L("TP_MenuSwitch", "切换到");
        MenuModeProcesses.Text = L("TP_NavProcesses", "进程");
        MenuModePerformance.Text = L("TP_NavPerformance", "性能");
        MenuModeCoreAnalysis.Text = L("TP_NavCoreAnalysis", "核心分析");
        MenuModeNetwork.Text = L("TP_NavNetwork", "网络详情");
        MenuModeStartup.Text = L("TP_NavStartup", "启动项");
        MenuModeUsers.Text = L("TP_NavUsers", "用户");
        MenuModeServices.Text = L("TP_NavServices", "服务");
        MenuModeParams.Text = L("TP_NavParams", "硬件参数");
        MenuModeMonitor.Text = L("TP_NavMonitor", "游戏监控");
        MenuSettingsItem.Text = L("TP_NavSettings", "设置");
        MenuAboutItem.Text = L("TP_MenuAbout", "关于 TaskPeek");
        MenuExitItem.Text = L("TP_MenuExit", "退出");
    }

    private static string L(string key, string fallback)
        => LocalizationService.L(key, fallback);

    /// <summary>Windows 11 原生窗体：隐藏系统标题栏，内容延伸到标题栏区域，保留系统胶囊按钮。</summary>
    private void TryApplyNativeShell()
    {
        try
        {
            var titleBar = AppWindow.TitleBar;
            titleBar.ExtendsContentIntoTitleBar = true;
            titleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
            SetTitleBar(TitleBarDragRegion);
        }
        catch { }
    }

    private bool _sized;

    private HardwareDetailPage? CurrentPage => ContentFrame.Content as HardwareDetailPage;

    private void TogglePane_Click(object sender, RoutedEventArgs e) => CurrentPage?.ToggleShellPane();

    private void RefreshAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        CurrentPage?.RefreshFromShell();
    }

    private void MenuRefresh_Click(object sender, RoutedEventArgs e) => CurrentPage?.RefreshFromShell();

    private void MenuExport_Click(object sender, RoutedEventArgs e) => CurrentPage?.ExportFromShell();

    private void MenuMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: string mode })
            CurrentPage?.ShowModeFromShell(mode);
    }

    private void MenuExit_Click(object sender, RoutedEventArgs e) => Close();

    private async void MenuAbout_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = L("TP_AboutTitle", "关于 TaskPeek"),
                CloseButtonText = L("TP_Close", "关闭"),
                DefaultButton = ContentDialogButton.Close,
                Content = new StackPanel
                {
                    Spacing = 8,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = L("TP_AboutProduct", "TaskPeek 任务管理器"),
                            FontSize = 20,
                            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
                        },
                        new TextBlock
                        {
                            Text = L("TP_AboutDescription", "Windows 资源监视、进程管理、启动项与硬件参数整合工具。"),
                            TextWrapping = TextWrapping.Wrap,
                            Opacity = .72
                        },
                        new TextBlock
                        {
                            Text = L("TP_AboutVersion", "版本 1.0.0"),
                            Opacity = .58
                        }
                    }
                }
            };
            await dialog.ShowAsync();
        }
        catch { }
    }

    /// <summary>标题栏按钮前景色随主题切换（原版窗口同名方法）。</summary>
    public void ApplyTitleBarTheme(ElementTheme theme)
    {
        try
        {
            var tb = AppWindow.TitleBar;
            bool dark = theme switch
            {
                ElementTheme.Dark => true,
                ElementTheme.Light => false,
                _ => (Content as FrameworkElement)?.ActualTheme == ElementTheme.Dark
            };

            tb.ButtonBackgroundColor = Colors.Transparent;
            tb.ButtonInactiveBackgroundColor = Colors.Transparent;
            tb.ButtonForegroundColor = dark ? Colors.White : Colors.Black;
            tb.ButtonHoverBackgroundColor = dark
                ? Windows.UI.Color.FromArgb(24, 255, 255, 255)
                : Windows.UI.Color.FromArgb(24, 0, 0, 0);
            tb.ButtonPressedBackgroundColor = dark
                ? Windows.UI.Color.FromArgb(40, 255, 255, 255)
                : Windows.UI.Color.FromArgb(40, 0, 0, 0);
            tb.InactiveForegroundColor = dark
                ? Windows.UI.Color.FromArgb(255, 200, 200, 200)
                : Windows.UI.Color.FromArgb(255, 90, 90, 90);
        }
        catch { }
    }

    private void TryApplyBackdrop()
    {
        try { SystemBackdrop = new MicaBackdrop(); }
        catch
        {
            try { SystemBackdrop = new DesktopAcrylicBackdrop(); }
            catch { }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public WinRect Monitor;
        public WinRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);

    /// <summary>设置页的“页面切换动画”同时控制 Frame 导航过渡。</summary>
    public void ApplyPageTransitionPreference()
    {
        ContentFrame.ContentTransitions = AppSettings.GetBool("PageTransitionEnabled", true)
            ? new TransitionCollection { new NavigationThemeTransition() }
            : null;
    }

    /// <summary>设置页修改窗口选项后立即恢复/应用，不需要重启。</summary>
    public void ApplyWindowPreferences()
    {
        try
        {
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsAlwaysOnTop = AppSettings.GetBool("TaskMgr_AlwaysOnTop", false);
                UpdateTopmostButton(presenter.IsAlwaysOnTop);
            }
        }
        catch { }
        UpdateTaskbarVisibility();
    }

    /// <summary>顶栏图钉：点一下置顶，再点取消置顶。</summary>
    private void TopmostButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (AppWindow.Presenter is not OverlappedPresenter presenter) return;
            presenter.IsAlwaysOnTop = !presenter.IsAlwaysOnTop;
            AppSettings.Set("TaskMgr_AlwaysOnTop", presenter.IsAlwaysOnTop);
            UpdateTopmostButton(presenter.IsAlwaysOnTop);
        }
        catch { }
    }

    private void UpdateTopmostButton(bool on)
    {
        TopmostIcon.Glyph = on ? "\uE840" : "\uE718";
        // 关闭时清掉显式前景/背景，交回按钮模板跟随明暗主题，避免图标看不见。
        if (on)
        {
            var accent = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 95, 184));
            TopmostIcon.Foreground = accent;
            TopmostButton.Foreground = accent;
            TopmostButton.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(24, 0, 95, 184));
        }
        else
        {
            TopmostIcon.ClearValue(IconElement.ForegroundProperty);
            TopmostButton.ClearValue(Control.ForegroundProperty);
            TopmostButton.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
        }
        ToolTipService.SetToolTip(TopmostButton, on ? "取消置顶" : "置顶窗口");
        AutomationProperties.SetName(TopmostButton, on ? "取消置顶" : "置顶窗口");
    }

    /// <summary>“最小化时隐藏”：最小化后从任务栏移除，恢复窗口时再出现。</summary>
    private void UpdateTaskbarVisibility()
    {
        try
        {
            bool minimized = AppWindow.Presenter is OverlappedPresenter
            {
                State: OverlappedPresenterState.Minimized
            };
            bool hide = minimized && AppSettings.GetBool("TaskMgr_HideWhenMinimized", false);
            AppWindow.IsShownInSwitchers = !hide;
        }
        catch { }
    }

    /// <summary>“使用时最小化”：执行切换/结束任务等动作后，把窗口收起。</summary>
    public void MinimizeForUseIfEnabled()
    {
        if (!AppSettings.GetBool("TaskMgr_MinimizeOnUse", false)) return;
        try
        {
            if (AppWindow.Presenter is OverlappedPresenter presenter)
                presenter.Minimize();
        }
        catch { }
    }

    private void SizeToWorkArea()
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var monitor = MonitorFromWindow(hwnd, 2);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(monitor, ref info)) return;

            double scale = Math.Max(1.0, GetDpiForWindow(hwnd) / 96.0);
            int workWidth = info.Work.Right - info.Work.Left;
            int workHeight = info.Work.Bottom - info.Work.Top;

            int width = (int)Math.Min(1320 * scale, workWidth * 0.96);
            int height = (int)Math.Min(860 * scale, workHeight * 0.94);
            int x = info.Work.Left + (workWidth - width) / 2;
            int y = info.Work.Top + (workHeight - height) / 2;

            AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
            _sized = true;
        }
        catch { }
    }
}
