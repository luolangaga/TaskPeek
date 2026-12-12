using SkiaSharp;

namespace TubaWinUi3.Services;

/// <summary>SkiaSharp 初始化（此前的 LiveCharts 配置未参与独立版）。</summary>
public static class ChartInitializer
{
    private static int _configured;

    public static void EnsureConfigured()
    {
        if (Interlocked.Exchange(ref _configured, 1) == 0)
        {
            _ = SKColors.Black;
        }
    }
}
