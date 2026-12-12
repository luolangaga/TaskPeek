using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

/// <summary>
/// TaskPeek 稳定启动器。
///
/// MSIX 包的 exe 位于 C:\Program Files\WindowsApps\..._版本号_...，升级即失效，
/// 所以 IFEO 的 Debugger 不能直接指向包内 exe。本启动器部署在
/// %LOCALAPPDATA%\TaskPeek\launcher\ 下，路径不随版本变化：
///   - 被 IFEO 当调试器调用（无参数 / 系统附加原 exe 路径）→ 通过 AUMID 启动当前已安装的 MSIX 版 TaskPeek；
///   - --apply-ifeo（管理员）→ 把 IFEO Debugger 指向本启动器；
///   - --remove-ifeo（管理员）→ 删除 Debugger，恢复系统任务管理器。
/// AUMID 由主程序部署时写入同目录的 aumid.txt。
/// </summary>
static class TaskPeekLauncher
{
    private const string IfeoKey =
        @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\taskmgr.exe";

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            string mode = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "";

            if (mode == "--apply-ifeo") return ApplyIfeo();
            if (mode == "--remove-ifeo") return RemoveIfeo();

            string aumid = "";
            string aumidFile = Path.Combine(dir, "aumid.txt");
            if (File.Exists(aumidFile)) aumid = File.ReadAllText(aumidFile).Trim();
            if (aumid.Length == 0) return 2;

            Process.Start(new ProcessStartInfo
            {
                FileName = "shell:AppsFolder\\" + aumid,
                UseShellExecute = true
            });
            return 0;
        }
        catch
        {
            return 1;
        }
    }

    private static int ApplyIfeo()
    {
        string exe = Assembly.GetExecutingAssembly().Location;
        using (RegistryKey key = Registry.LocalMachine.CreateSubKey(IfeoKey, true))
        {
            if (key == null) return 3;
            key.SetValue("Debugger", "\"" + exe + "\"", RegistryValueKind.String);
        }
        return 0;
    }

    private static int RemoveIfeo()
    {
        using (RegistryKey key = Registry.LocalMachine.OpenSubKey(IfeoKey, true))
        {
            if (key == null) return 0;
            key.DeleteValue("Debugger", false);
        }
        return 0;
    }
}
