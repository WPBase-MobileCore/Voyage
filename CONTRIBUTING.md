# 参与 Voyage 开发

请在问题或提交说明中注明受影响的版本、提交 SHA、Windows Build、架构、测试环境和复现步骤。使用合成数据或专用开发账号，勿提交密码、令牌、Cookie、私钥或真实用户资料。

## 开发与持续集成

- 默认分支为 `master`，UWP 工程为 `App/Voyage.csproj`。
- 本仓库 CI 纳入 ARM、x86、x64，最低系统版本为 `10.0.10240.0`。
- 本地测试或编译检查：`dotnet run --project Tests/Probe.csproj -c Release -- checks`。
- CI 使用项目现有 `scripts/Build.ps1`，按 ARM、x86、x64 分别构建 Release 包；`Tests/Probe.csproj -- checks` 包含真实公开接口请求，失败时需区分网络波动与业务缺陷。
- CI 只构建未签名包，不调用 `Sign-Test.ps1` 或 `Sign-MobileCore.ps1`，不创建临时证书，也不读取生产证书。正式签名仍由维护者在本地受控环境执行。

请从默认分支创建独立分支，并在 PR 中列出实际执行的验证、架构和未验证环境。CI 失败时先判断是工作流配置、工具链、网络依赖还是业务缺陷；不要为了“修绿”而跳过测试或修改业务行为。

提交前请运行相关测试、检查 `git diff`、确认没有凭据或真实用户数据，并同步更新 [CHANGELOG](CHANGELOG.md) 的 Unreleased 与必要的 README/验证记录。

## 行为准则

请保持讨论聚焦技术事实，尊重不同设备和验证条件。漏洞和敏感信息按 [SECURITY](SECURITY.md) 私下报告。
