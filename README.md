# Bilibili for UWP

[![UWP CI](https://github.com/WPBase-MobileCore/Voyage/actions/workflows/uwp-ci.yml/badge.svg)](https://github.com/WPBase-MobileCore/Voyage/actions/workflows/uwp-ci.yml)
[![Issues](https://img.shields.io/github/issues/WPBase-MobileCore/Voyage.svg)](https://github.com/WPBase-MobileCore/Voyage/issues)
[![Latest release](https://img.shields.io/github/v/release/WPBase-MobileCore/Voyage.svg)](https://github.com/WPBase-MobileCore/Voyage/releases)


WPBase 独立维护的原生哔哩哔哩第三方客户端。C#、UWP、XAML，最低平台 10.0.10240.0。无 WebView。没有引用 2233 安装包、私有模块或官方客户端资源。

## 试用

1.5.1.2 起，应用列表、默认磁贴、侧栏和设置统一使用 Bilibili for UWP。沿用原来的应用标识和发布签名。已安装 1.5.1.1 预览版的设备可直接升级。

1.5.1.1 恢复了详情页的原生 Pivot，移除独立横向分页，保留切源、恢复和弹幕渲染改进。手机竖屏单击画面显示或隐藏控制栏，左右滑动浏览简介、评论与推荐。横屏全屏时可按设置启用滑动和双击手势。实测范围见 [Pivot 回归记录](Reports/播放器-1.5.1.1.md) 和 [播放器修复与真机检查表](Reports/播放器-1.5.1.md)。

在「播放设置」或「我的与设置」里打开「弹幕与字幕设置」。顶部的样字会随系统字体、粗体、字号、透明度和描边变化。自动对比会给深色字加白边，也可以自行选边色或把粗细调到 0。滚动区域只限制滚动与反向弹幕，固定弹幕可独立开关和调整停留时间。自动行数按画面高度计算，上限 16 行。关闭自动后可以手动限制行数。字幕开启后可单独调字号，弹幕会按实际字幕高度避让。恢复默认样式会保留屏蔽词。

1.4.1.0 改用 APP 方式扫码登录，投币走 APP 接口，可选 1 或 2 枚并同时点赞；此前登录的账号需要重新扫码一次才能投币。弹幕改为独立线程渲染，支持颜色和字号，直播弹幕恢复显示。

1.4.0.0 重做视频页。窄窗口和手机分三页左右滑动：视频与简介、评论、推荐，滑到其他页时继续播放；窗口宽度达到 640 时改为视频在左、内容在右。倍速、清晰度、弹幕开关和全屏直接放在画面上，横屏再加上发弹幕、字幕、循环和音量，其余收进「播放设置」。手机转为横屏自动全屏。

侧栏保留首页、直播、动态、历史与收藏四项，同类频道用 Pivot 切换。直播分为关注的主播（只列正在直播的）和推荐。动态可只看某个 UP 主，详情页可看大图、点赞和评论。视频和直播都能发弹幕。评论显示头像和图片，可按最热或最新排序。列表触摸下拉刷新，滑到底部自动加载。搜索增加图文和动态。动态磁贴配图并在后台定时更新。后台音频暂不支持。仅在允许侧载且信任发布者的设备上安装；尚未完成 Windows 10 Mobile 真机验收。

本机发布目录为 `artifacts/1.5.1.2/MobileCore`。这里使用 WPBase 发布证书（主题保留历史名 `CN=MegaApp-UwpProbe-Test`，指纹 `718A5E27677C6F4C33A2B9908A3A054239CA09A5`）。这是团队自签证书，并非公共 CA 签发。脚本不修改系统信任。开发用 `artifacts/1.5.1.2/CoreCLR` 是独立的一次性测试签名，包系列及应用数据与预发布包隔离。切勿将私钥加入 Git 或 Release。

首页横向滑动频道。搜索分视频、用户、直播、图文、动态、番剧六类，可直接输入 BV 号；视频结果可按综合、播放量、发布时间、弹幕数或收藏数排序；输入房间号后切到「直播」可直接进入。哔哩哔哩没有公开的动态关键词搜索接口，「动态」按匹配到的话题逐个列出其中的动态。设置可自选启动首页、刷新按钮、双击播放手势和多种动态磁贴主题。磁贴仅在 Windows 10 开始屏幕支持，打开应用时更新一次，之后每 30 分钟由后台任务更新，实际间隔由系统和省电设置决定。进入「我的」可调整主题、弹幕及扫码登录。部分接口会要求额外验证，详见 [测试报告](Reports/验收.md) 和 [已知问题](Reports/已知问题.md)。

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
# 用独立的预览身份运行，不影响已安装的正式版
powershell.exe -NoProfile -File scripts/Desktop.ps1 ui x64 Debug -Preview

# 核心库真实请求及协议测试
dotnet run --project Tests/Probe.csproj
dotnet run --project Tests/Probe.csproj -- checks
dotnet run --project Tests/Probe.csproj -- feeds
dotnet run --project Tests/Probe.csproj -- dash
dotnet run --project Tests/Probe.csproj -- live
dotnet run --project Tests/Probe.csproj -- chat
```

Desktop.ps1 用于开发环境。会停止并重新注册当前项目 .local 目录里的测试进程，保留应用数据，拒绝替换其他位置的安装。参数可用 ui、search、dash、mp4、live、flv、chat、post。post 用伪造令牌检查写请求能否通过来源校验，不涉及任何账号。在 LocalState 放一个 phone.txt，Debug 版会按手机处理旋转和触摸控件，便于在桌面上检查。测试入口只在 Debug 启用，结果写入应用 LocalState/result.txt。Release 只能选择 ui。若系统代理为回环地址，UWP 网络隔离可能阻止联网，脚本不会自行调整网络隔离。

Build.ps1 默认顺序构建并移除本项目当前架构的 Release 中间产物，-KeepIntermediate 则保留。-CompileOnly 只检查托管编译。签名脚本拒绝覆盖已有输出。已清理的未签名包可由对应构建重新生成。发布包请自行保留副本，尤其不要覆盖上次签名目录。

## 代码结构

- [Core](Core/) 为共享源码 SDK，Core.projitems 同时用于 UWP 和 Probe。Transport 负责限流退避、签名、会话和错误分类，Bili 提供业务调用，Chat 与界面独立，Media 和 DashTrack 负责源排序、Range 读取和分轨解封装。
- [App](App/) 是原生 UWP 宿主。MainPage 负责频道、检索、历史栈和分页，Detail 组织播放详情、图文与动态，Accounts 负责二维码与凭据保管库，Playback 负责恢复、切换和续播，Controls 负责播放页布局、全屏、旋转和手势，Photos 负责看大图，DashSource/LiveSource 对接系统媒体框架，Barrage 用 Win2D 绘制。
- [Background](Background/) 是磁贴后台任务的 WinRT 组件。TileFeed 负责取数和绘制，同时编译进应用。
- [Reports](Reports/) 收录参考实现审阅、实测记录、限制及可重放命令。有关原作者及第三方依赖见 [来源记录](Reports/调研.md)。

## 持续集成、贡献与安全

- 支持范围：Windows 10 10.0.10240.0 及以上；Windows 10 Mobile 真机尚未完成验收。
- CI 架构：ARM、x86、x64；最低系统版本以 `Package.appxmanifest` 为准。
- CI 使用项目现有 `scripts/Build.ps1`，按 ARM、x86、x64 分别构建 Release 包；`Tests/Probe.csproj -- checks` 在独立 job 运行，包含真实公开接口请求，失败时需区分网络波动与业务缺陷，不阻塞包构建 job。
- `Build-CI.ps1` 仅在构建进程设置 `TargetPlatformVersion` 环境属性，使默认 15063 的 MobileCoreSDK 与 runner 已安装 SDK 对齐；不修改工程文件。
- CI 只构建未签名包，不调用 `Sign-Test.ps1` 或 `Sign-MobileCore.ps1`，不创建临时证书，也不读取生产证书。正式签名仍由维护者在本地受控环境执行。
- 发布入口：[GitHub Releases](https://github.com/WPBase-MobileCore/Voyage/releases)；问题与讨论：[Issues](https://github.com/WPBase-MobileCore/Voyage/issues)。
- 贡献前请阅读 [CONTRIBUTING](CONTRIBUTING.md)、[AGENTS](AGENTS.md) 和 [CHANGELOG](CHANGELOG.md)。
- 安全漏洞请按 [SECURITY](SECURITY.md) 私下报告，不要在公开 issue 中提交凭据或真实用户数据。
- 代码所有者：[@Jimmyxiao2009](https://github.com/Jimmyxiao2009)。

## 许可状态

仓库当前未包含 `LICENSE` 文件，GitHub 也未识别到仓库级许可证；因此不要将本项目源码默认视为 MIT 或其他已授予许可。维护者需要在发布和再分发前明确仓库许可。第三方依赖、二进制、素材和商标仍按各自条款处理。
