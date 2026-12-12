# TaskPeek 任务管理器

一个用 WinUI 3 / .NET 10 编写的 Windows 任务管理器，向系统原版任务管理器看齐，同时补齐原版缺的细节。

## 特色功能

- **进程管理**：进程树、CPU/内存/磁盘/网络/GPU 占用、命令行、启动项、服务、用户会话，支持结束进程与打开文件位置。
- **性能监视**：CPU、内存、磁盘、网络、GPU 实时曲线，含每核心负载与硬件传感器读数。
- **硬件详情**：CPU、主板、内存、显卡、硬盘、显示器完整信息，数据来自 LibreHardwareMonitor。
- **内置小工具**：启动项管理、服务管理、网络连接、计划任务等常用维护入口。
- **免 UAC**：通过计划任务提权，一次授权后以管理员身份常驻，不再反复弹 UAC。
- **原生观感**：Fluent / Mica 材质、WinUI 3 原生搜索框嵌入顶栏、紧凑布局自适应窄窗口、置顶按钮。

## 构建

需要 Windows 10 19041+、.NET 10 SDK、Windows App SDK 2.6+。

```powershell
dotnet build TaskPeek.csproj -c Release -r win-x64
```

打包 MSIX（需 Windows SDK 的 makeappx/signtool）：

```powershell
.\build-msix.ps1 -Version 1.1.14.0 -Arch x64
```

## 下载

在 [Releases](../../releases) 中获取签名的 MSIX 安装包。

## 第三方组件

- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)（MPL-2.0）— 硬件传感器读取，位于 `third_party/LibreHardwareMonitor`。
- WinUI 3 / Windows App SDK、CommunityToolkit、LiveChartsCore、SkiaSharp、TraceEvent 等，通过 NuGet 引用。
