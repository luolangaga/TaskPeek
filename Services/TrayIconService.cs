namespace TubaWinUi3.Services;

/// <summary>独立版：不常驻托盘，后台任务随窗口关闭一起结束。</summary>
public static class TrayIconService
{
    public static bool IsVisible => false;

    public static void Show(string toolName = "", Action? stopAction = null, Action? restoreAction = null) { }

    public static void Hide() { }

    public static void SetTrayEnabled(bool enabled) { }

    public static void ShowForCloseToTray() { }
}
