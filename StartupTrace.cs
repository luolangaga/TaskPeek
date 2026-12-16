using System.Diagnostics;

namespace TubaWinUi3;

/// <summary>
/// 启动耗时打点：只在启动链路上写十几行日志，用来定位首帧到底卡在哪一段。
/// 两个数值分别是「进程创建至今」和「本类首次引用至今」，后者用于比较类内各阶段。
/// </summary>
public static class StartupTrace
{
    private static readonly Stopwatch Watch = Stopwatch.StartNew();
    private static readonly DateTime ProcessStart = ReadProcessStart();

    private static DateTime ReadProcessStart()
    {
        try { return Process.GetCurrentProcess().StartTime; }
        catch { return DateTime.Now; }
    }

    /// <summary>标记一个阶段，日志形如 [Startup] MainWindow 构造完成 @412ms(进程 980ms)。</summary>
    public static void Mark(string stage)
    {
        var sinceProcess = (DateTime.Now - ProcessStart).TotalMilliseconds;
        Log.Write("Startup", $"{stage} @{Watch.ElapsedMilliseconds}ms(进程 {sinceProcess:F0}ms)");
    }
}