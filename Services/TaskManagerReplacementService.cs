using System.Diagnostics;
using System.Security.Principal;
using Microsoft.Win32;

namespace TubaWinUi3.Services;

/// <summary>
/// 系统任务管理器接管：通过 IFEO（Image File Execution Options）把 taskmgr.exe 的
/// 调试器指向 TaskPeek，使 Ctrl+Shift+Esc、Ctrl+Alt+Del、Win+X、任务栏右键等
/// 所有最终启动 taskmgr.exe 的入口都落到这里。整个过程可逆，首次启用会备份
/// 机器上已有的 Debugger 值，恢复时原样写回。
/// </summary>
public static class TaskManagerReplacementService
{
    private const string IfeoKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\taskmgr.exe";
    private const string BackupCapturedKey = "TaskMgrReplacement.BackupCaptured";
    private const string OriginalExistsKey = "TaskMgrReplacement.OriginalExists";
    private const string OriginalValueKey = "TaskMgrReplacement.OriginalValue";

    public static bool IsElevated
    {
        get
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }

    public static string ExecutablePath
    {
        get
        {
            // MSIX 包内 exe 的路径带版本号，升级即失效；对外统一使用稳定启动器路径。
            if (ScheduledElevation.IsPackagedContext) return LauncherPath;
            try
            {
                var path = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(path)) return Path.GetFullPath(path);
            }
            catch { }
            try { return Process.GetCurrentProcess().MainModule?.FileName ?? ""; }
            catch { return ""; }
        }
    }

    public static TaskManagerReplacementStatus GetStatus()
    {
        try
        {
            var debugger = ReadDebugger();
            var current = ExecutablePath;
            var replacedByUs = !string.IsNullOrWhiteSpace(debugger)
                && PathsEqual(ExtractExecutable(debugger), current);
            var replacedByOther = !string.IsNullOrWhiteSpace(debugger) && !replacedByUs;
            return new TaskManagerReplacementStatus(
                IsElevated, replacedByUs, replacedByOther, debugger, current, null);
        }
        catch (Exception ex)
        {
            return new TaskManagerReplacementStatus(
                IsElevated, false, false, null, ExecutablePath,
                $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    public static void Enable()
    {
        if (ScheduledElevation.IsPackagedContext)
        {
            // MSIX 包路径随版本变化，IFEO 必须指向路径稳定的启动器；启动器再通过
            // 当前包的 AUMID 拉起已安装的版本。写 HKLM 需要一次管理员授权。
            EnsureLauncherDeployed();
            RunLauncherElevated("--apply-ifeo", "启用替换需要管理员授权（写入系统注册表）");
            return;
        }

        RequireElevation();
        var current = ExecutablePath;
        if (string.IsNullOrWhiteSpace(current))
            throw new InvalidOperationException("无法确定当前 TaskPeek 程序路径。");

        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = baseKey.CreateSubKey(IfeoKey, true)
            ?? throw new InvalidOperationException("无法打开任务管理器 IFEO 注册表项。");

        // 只在第一次启用时保存机器原值；后续切换只更新路径，不能把备份覆盖成自己的值。
        if (!AppSettings.GetBool(BackupCapturedKey))
        {
            var existing = key.GetValue("Debugger", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            AppSettings.Set(OriginalExistsKey, existing is not null);
            if (existing is not null) AppSettings.Set(OriginalValueKey, existing);
            else AppSettings.Remove(OriginalValueKey);
            AppSettings.Set(BackupCapturedKey, true);
        }

        key.SetValue("Debugger", $"\"{current}\"", RegistryValueKind.String);
    }

    public static void Disable()
    {
        if (ScheduledElevation.IsPackagedContext)
        {
            EnsureLauncherDeployed();
            var current = ReadDebugger();
            if (!string.IsNullOrWhiteSpace(current) && !PathsEqual(ExtractExecutable(current), LauncherPath))
                throw new InvalidOperationException("taskmgr.exe 当前由其他程序接管，TaskPeek 不会删除它。请先确认来源后再操作。");
            RunLauncherElevated("--remove-ifeo", "关闭替换需要管理员授权");
            return;
        }

        RequireElevation();

        // 如果 Debugger 由别的程序设置、而 TaskPeek 没备份过它，绝不擅自删除别人的接管。
        var existing = ReadDebugger();
        if (!string.IsNullOrWhiteSpace(existing)
            && !PathsEqual(ExtractExecutable(existing), ExecutablePath)
            && !AppSettings.GetBool(BackupCapturedKey))
            throw new InvalidOperationException("taskmgr.exe 当前由其他程序接管，TaskPeek 不会删除它。请先确认来源后再操作。");

        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(IfeoKey, true);
        if (key is not null)
        {
            if (AppSettings.GetBool(BackupCapturedKey) && AppSettings.GetBool(OriginalExistsKey))
            {
                var original = AppSettings.Get(OriginalValueKey);
                if (!string.IsNullOrWhiteSpace(original))
                    key.SetValue("Debugger", original, RegistryValueKind.String);
                else
                    key.DeleteValue("Debugger", false);
            }
            else
            {
                key.DeleteValue("Debugger", false);
            }
        }

        AppSettings.Set(BackupCapturedKey, false);
        AppSettings.Set(OriginalExistsKey, false);
        AppSettings.Remove(OriginalValueKey);
    }

    /// <summary>把已启用的接管路径更新为当前 exe（程序目录变动后调用）。</summary>
    public static void RefreshPath()
    {
        // MSIX 走稳定启动器，路径不随版本变化，无需也不允许自动提权修正。
        if (ScheduledElevation.IsPackagedContext) return;
        if (!IsElevated) return;
        if (!AppSettings.GetBool(BackupCapturedKey)) return;

        var existing = ReadDebugger();
        if (string.IsNullOrWhiteSpace(existing)) return;

        var existingExe = ExtractExecutable(existing);
        if (PathsEqual(existingExe, ExecutablePath)) return;

        // 只接管仍然指向 TaskPeek 的旧路径；别的程序的接管绝不碰。
        if (!string.Equals(Path.GetFileName(existingExe), "TaskPeek.exe", StringComparison.OrdinalIgnoreCase))
            return;

        // 开发目录里的 Debug 构建不反向覆盖发行版的路径。
        if (ExecutablePath.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase)) return;

        Enable();
    }

    private static string LauncherDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TaskPeek", "launcher");

    private static string LauncherPath => Path.Combine(LauncherDirectory, "TaskPeekLauncher.exe");

    /// <summary>
    /// 把包内稳定启动器部署到 LocalAppData，并写入当前包的 AUMID。
    /// 启动器路径不随 MSIX 版本变化，IFEO 指向它即可在升级后继续工作。
    /// </summary>
    public static string EnsureLauncherDeployed()
    {
        var source = Path.Combine(AppContext.BaseDirectory, "Assets", "Launcher", "TaskPeekLauncher.exe");
        if (!File.Exists(source))
            throw new InvalidOperationException("安装包缺少稳定启动器文件，无法启用替换。");

        Directory.CreateDirectory(LauncherDirectory);
        try
        {
            File.Copy(source, LauncherPath, true);
        }
        catch (IOException) when (File.Exists(LauncherPath))
        {
            // 启动器正被 IFEO 调用时无法覆盖；同版本文件已在位，忽略即可。
        }

        var aumid = Windows.ApplicationModel.Package.Current.Id.FamilyName + "!App";
        File.WriteAllText(Path.Combine(LauncherDirectory, "aumid.txt"), aumid);
        return LauncherPath;
    }

    /// <summary>以管理员身份运行稳定启动器完成 IFEO 写入/删除（一次 UAC 授权）。</summary>
    private static void RunLauncherElevated(string argument, string failureHint)
    {
        if (!File.Exists(LauncherPath))
            throw new InvalidOperationException("稳定启动器未部署，无法写入系统注册表。");
        try
        {
            var psi = new ProcessStartInfo(LauncherPath, argument)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = LauncherDirectory
            };
            using var process = Process.Start(psi);
            if (process is null) throw new InvalidOperationException(failureHint);
            process.WaitForExit(60000);
            if (!process.HasExited) throw new InvalidOperationException($"{failureHint}：授权等待超时。");
            if (process.ExitCode != 0) throw new InvalidOperationException($"{failureHint}（错误码 {process.ExitCode}）。");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new UnauthorizedAccessException("已取消管理员授权，替换设置未更改。");
        }
    }

    private static string? ReadDebugger()
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(IfeoKey, false);
        return key?.GetValue("Debugger", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    private static void RequireElevation()
    {
        if (!IsElevated)
            throw new UnauthorizedAccessException("替换系统任务管理器需要管理员权限，请以管理员身份运行 TaskPeek。");
    }

    private static string ExtractExecutable(string command)
    {
        var value = command.Trim();
        if (value.Length == 0) return "";
        if (value[0] == '"')
        {
            var end = value.IndexOf('"', 1);
            return end > 1 ? value.Substring(1, end - 1) : value.Trim('"');
        }

        // 未加引号的路径可能带参数；优先按完整字符串判断是否存在文件。
        if (File.Exists(value)) return value;
        var space = value.IndexOf(' ');
        return space > 0 ? value[..space] : value;
    }

    private static bool PathsEqual(string left, string right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right)) return false;
        try
        {
            return string.Equals(
                Path.GetFullPath(left.Trim().Trim('"')),
                Path.GetFullPath(right.Trim().Trim('"')),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(left.Trim().Trim('"'), right.Trim().Trim('"'), StringComparison.OrdinalIgnoreCase);
        }
    }
}

public sealed record TaskManagerReplacementStatus(
    bool IsElevated,
    bool Enabled,
    bool ReplacedByOther,
    string? Debugger,
    string ExecutablePath,
    string? Error);
