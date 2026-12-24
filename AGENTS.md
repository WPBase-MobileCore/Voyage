# Voyage 仓库协作说明

## 范围与约束

- 本仓库是 UWP 客户端。治理改动应限于 CI、文档、模板和开发配置；不要顺手修改业务代码、包身份、Publisher、PhoneProductId、最低系统版本或 LICENSE。
- 不要提交密码、令牌、Cookie、PFX/P12/PVK 私钥、真实用户数据或设备诊断中的敏感信息。
- 共享 CI 固定到组织 `.github` 仓库的已审核提交，不使用浮动分支作为可调用工作流。

## 构建与验证

- 默认分支：`master`。
- UWP 工程：`App/Voyage.csproj`。
- 纳入 CI 的架构：ARM、x86、x64。
- 清单最低系统版本：`10.0.10240.0`。
- 本地测试或编译检查：`dotnet run --project Tests/Probe.csproj -c Release -- checks`。
- CI 使用项目现有 `scripts/Build.ps1`，按 ARM、x86、x64 分别构建 Release 包；`Tests/Probe.csproj -- checks` 在独立 job 运行，包含真实公开接口请求，失败时需区分网络波动与业务缺陷，不阻塞包构建 job。
- `Build-CI.ps1` 仅在构建进程设置 `TargetPlatformVersion` 环境属性，使默认 15063 的 MobileCoreSDK 与 runner 已安装 SDK 对齐；不修改工程文件。

Windows 构建需要带 UWP 工作负载的 MSBuild、对应 Windows SDK 和 PowerShell。不要在没有真机证据时把桌面调试结果写成手机验收结论。

## 提交与 PR

- 从默认分支创建独立分支，一个 PR 只处理一个可审查目标。
- 提交说明使用 `docs:`、`ci:`、`chore:` 等前缀；涉及用户可见变化时同步更新 CHANGELOG 的 Unreleased。
- PR 中列出实际运行的命令、架构、结果和未验证环境；基础设施错误与业务缺陷分开记录。
- 更改 Package Identity、Publisher、回调协议、证书或数据路径时，必须在 PR 中明确说明兼容性和升级影响。
