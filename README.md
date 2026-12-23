# 漫游 · WPBase

WPBase 独立维护的原生哔哩哔哩第三方客户端实验版。显示名暂定「漫游」。C#、UWP、XAML，最低平台 10.0.10240.0。无 WebView。没有引用 2233 安装包、私有模块或官方客户端资源。

## 试用

本机生成的 1.2.0.0 ARM（ARM32）、x86 和 x64 签名包位于 `artifacts/1.2.0.0/MobileCore`，对应依赖位于 `Dependencies/<架构>`。此版本尚未发布 GitHub Release。仅在允许侧载且信任发布者的设备上安装；尚未完成 Windows 10 Mobile 真机验收。

本机发布目录为 `artifacts/MobileCore`。这里使用与 WPBase MobileCore Store 一致的签名证书，主题 `CN=MegaApp-UwpProbe-Test`，指纹 `718A5E27677C6F4C33A2B9908A3A054239CA09A5`。这是团队自签证书，并非公共 CA 签发。脚本不修改系统信任。开发用 `artifacts/CoreCLR` 是独立的一次性测试签名，包系列及应用数据与预发布包隔离。切勿将测试证书加入受信任根或分发私钥。

首页横向滑动频道，支持下拉选择搜索类别。视频搜索可直接输入 BV 号，直播搜索可直接输入房间号。播放页按钮栏、视频操作栏支持左右滑动。详情以 Pivot 拆分视频、评论和相关推荐；设置可自选启动首页、刷新按钮、双击播放手势和多种动态磁贴主题。磁贴仅在 Windows 10 开始屏幕支持，选定主题后打开或刷新对应频道更新。进入「我的」可调整主题、弹幕及扫码登录。部分接口会要求额外验证，详见 [测试报告](Reports/验收.md) 和 [已知问题](Reports/已知问题.md)。

## 构建与复测

使用带 UWP XAML 编译器的 Visual Studio Build Tools 2017、Windows 10 SDK 19041 和 PowerShell。解决方案为 [WPBase.sln](WPBase.sln)。本机 MSBuild 在 C:\BT2017，其他环境可传入 -MSBuild。Directory.Build.props 固定版本，避免外部 Version 环境变量污染 NuGet。控制台测试项目另需 .NET 10 SDK。

```powershell
# 这次交付所用的 Release 优化 CoreCLR 配置
./scripts/Build.ps1 -CoreClr
./scripts/Sign-Test.ps1 -Configuration CoreCLR
./scripts/Verify.ps1

# 仅在有本机 MobileCore 签名权限时，对自行构建的 CoreCLR 包执行
./scripts/Sign-MobileCore.ps1
./scripts/Verify.ps1 -Configuration MobileCore

# 标准 Release 路径启用 .NET Native。仅在有足够空间时运行。
./scripts/Build.ps1
./scripts/Sign-Test.ps1 -Configuration Release
./scripts/Verify.ps1 -Configuration Release

# 桌面开发机用 Windows PowerShell 5.1 注册未签名构建的解包目录
./scripts/Build.ps1 -Architecture x64 -Configuration Debug
powershell.exe -NoProfile -File scripts/Desktop.ps1 dash x64 Debug

# 核心库真实请求及协议测试
dotnet run --project Tests/Probe.csproj
dotnet run --project Tests/Probe.csproj -- checks
dotnet run --project Tests/Probe.csproj -- dash
dotnet run --project Tests/Probe.csproj -- live
dotnet run --project Tests/Probe.csproj -- chat
```

Desktop.ps1 用于开发环境。会停止并重新注册当前项目 .local 目录里的测试进程，保留应用数据，拒绝替换其他位置的安装。参数可用 ui、search、dash、mp4、live、flv、chat。测试入口只在 Debug 启用，结果写入应用 LocalState/result.txt。Release 只能选择 ui。若系统代理为回环地址，UWP 网络隔离可能阻止联网，脚本不会自行调整网络隔离。

Build.ps1 默认顺序构建并移除本项目当前架构的 Release 中间产物，-KeepIntermediate 则保留。-CompileOnly 只检查托管编译。签名脚本拒绝覆盖已有输出。已清理的未签名包可由对应构建重新生成。发布包请自行保留副本，尤其不要覆盖上次签名目录。

## 代码结构

- [Core](Core/) 为共享源码 SDK，Core.projitems 同时用于 UWP 和 Probe。Transport 负责限流退避、签名、会话和错误分类，Bili 提供业务调用，Chat 与界面独立，Media 和 DashTrack 负责源排序、Range 读取和分轨解封装。
- [App](App/) 是原生 UWP 宿主。MainPage 负责频道、检索、历史栈和分页，Detail 组织播放详情与评论，Accounts 负责二维码与凭据保管库，Playback 负责恢复、切换和续播，DashSource/LiveSource 对接系统媒体框架，Barrage 用 Win2D 绘制。
- [Reports](Reports/) 收录参考实现审阅、实测记录、限制及可重放命令。有关原作者及第三方依赖见 [来源记录](Reports/调研.md)。
