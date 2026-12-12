namespace TubaWinUi3.Services;

/// <summary>
/// 独立版只保留“启动项管理”这一内置工具；其余工具不参与编译。
/// 页面通过 <c>GetById("startup-manager")</c> 取得实例并以 embedded 方式宿主其视图。
/// </summary>
public static class BuiltinToolRegistry
{
    private static readonly Dictionary<string, IBuiltinTool> Tools = new(StringComparer.OrdinalIgnoreCase)
    {
        ["startup-manager"] = new StartupManagerTool()
    };

    public static IBuiltinTool? GetById(string id)
        => Tools.TryGetValue(id, out var tool) ? tool : null;

    public static IReadOnlyList<IBuiltinTool> AllTools => Tools.Values.ToList();

    public static IReadOnlyList<IBuiltinTool> Tools_ => AllTools;
}
