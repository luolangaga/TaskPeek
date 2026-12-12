using System.IO;

namespace TubaWinUi3.Services;

/// <summary>独立版数据目录：%LOCALAPPDATA%\TaskPeek。</summary>
public static class ConfigManager
{
    private static string Root =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TaskPeek");

    public static string GetDataDir()
    {
        Directory.CreateDirectory(Root);
        return Root;
    }

    public static string GetSettingsPath() => Path.Combine(GetDataDir(), "settings.json");

    public static string GetSensorDumpPath() => Path.Combine(GetDataDir(), "sensor_dump.txt");
}
