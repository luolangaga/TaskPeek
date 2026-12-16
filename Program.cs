using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using WinRT;

namespace TubaWinUi3;

/// <summary>
/// 自定义程序入口（替代 XAML 自动生成的 Main）。
///
/// 两种运行形态必须共存：
///   1. MSIX 包内（有包身份）——由 AppModel 解析 WindowsAppRuntime 框架依赖，直接启动；
///   2. 包外解包副本（无包身份）——MSIX 包内进程无法以管理员运行，提权只能靠这个副本，
///      它必须自己通过 Windows App SDK bootstrap 找到系统安装的 WindowsAppRuntime，
///      否则加载 Microsoft.UI.Xaml.dll 失败、进程静默退出（表现为「UAC 点完没反应」）。
/// 包内绝不能调用 Bootstrap，有包身份时初始化会抛异常。
/// </summary>
public static class Program
{
    /// <summary>0x00020006 = Windows App SDK 2.6，与 csproj 的 Microsoft.WindowsAppSDK 版本对应。</summary>
    private const uint WindowsAppSdkVersion = 0x00020006;

    private const int AppModelErrorNoPackage = 15700;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, StringBuilder? packageFullName);

    /// <summary>WinUI 要求的进程前置检查，缺了它 Application.Start 会静默失败（窗口永不出现）。</summary>
    [DllImport("Microsoft.ui.xaml.dll")]
    private static extern void XamlCheckProcessRequirements();

    private static bool HasPackageIdentity()
    {
        try
        {
            uint length = 0;
            return GetCurrentPackageFullName(ref length, null) != AppModelErrorNoPackage;
        }
        catch
        {
            return false;
        }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        if (!HasPackageIdentity())
        {
            try
            {
                Microsoft.Windows.ApplicationModel.DynamicDependency.Bootstrap.Initialize(WindowsAppSdkVersion);
            }
            catch
            {
                // 初始化失败不在这里拦：让 WinUI 抛出更具体的错误，便于日志定位。
            }
        }

        XamlCheckProcessRequirements();
        // WinRT 对象包装：缺了它 WinRT 激活会失败，进程/服务/硬件等大量 API 直接不可用。
        ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            // UI 线程同步上下文：缺了它 await 回来的代码会落到线程池线程，
            // 界面绑定与数据回填全部静默失效（表现为所有数值一直是「--」）。
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
    }
}