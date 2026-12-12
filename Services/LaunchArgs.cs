namespace TubaWinUi3.Services;

/// <summary>
/// 本次进程的「有效启动参数」。App.OnLaunched 在创建窗口前把计划任务的意图参数
/// 合并进来（见 <see cref="ScheduledElevation.ResolveLaunchArgs"/>），提权重启
/// 从这里读，而不是直接读 Environment.GetCommandLineArgs()，
/// 否则计划任务实例只能看到 --from-scheduled-task，丢掉原始启动意图。
/// </summary>
internal static class LaunchArgs
{
    private static string[] s_args = Environment.GetCommandLineArgs().Skip(1).ToArray();

    /// <summary>不含 exe 路径的参数（与 Environment.GetCommandLineArgs().Skip(1) 等价）。</summary>
    internal static string[] All => s_args;

    /// <summary>含 exe 路径的参数（与 Environment.GetCommandLineArgs() 等价）。</summary>
    internal static string[] WithExe =>
        [Environment.ProcessPath ?? Environment.GetCommandLineArgs()[0], .. s_args];

    internal static void Initialize(string[] args) => s_args = args;
}
