# 开发与发布

## 本地验证

在 Windows x64 安装 .NET 10 SDK、PowerShell 7.4+。使用自己的 API 15 开发目录或按工作流下载固定版本的 [Dalamud 15.0.4.3](https://raw.githubusercontent.com/goatcorp/dalamud-distrib/def51a4c46309bc091803ca4b83df5154387699c/latest.zip)，核对scripts/ci.ps1 中的 SHA-256 后解压。需能访问 NuGet。

```powershell
$env:DALAMUD_HOME = 'D:\DalamudDev'
dotnet restore source --locked-mode
dotnet build source -c Release --no-restore
./scripts/build.ps1
```

脚本会再次构建、运行配置迁移、模拟 IMM 关联、取消条件与采样统计测试，并检查 Packager 生成的 latest.zip、DLL 架构、版本和 Manifest，校验后复制到 artifacts。SDK 自带 Packager，宿主依赖不随包分发。参考 [API 15](https://dalamud.dev/versions/v15/) 和 [项目布局](https://dalamud.dev/plugin-development/project-layout/)。

在本地插件中加载 source/bin/Release/WeTypeImeCompat.dll，分别复测两种模式、停用、切出游戏、聊天、宏编辑、输入法切换和卸载后的关联恢复。单元测试使用宿主接口替身，不能代替游戏内复测。

## 发布

1. 在 GitHub 建立 fine-grained PAT，仅选择 ssssdj/DalamudPluginRepo，授予 Contents 读写及必需的 Metadata 读取权限。目标 main 须允许该身份写入 repo.json。
2. 在[源码库 Actions Secrets](https://github.com/ssssdj/WeTypeImeCompat/settings/secrets/actions) 添加 PLUGIN_REPO_TOKEN。不要提交或打印凭据。源码库允许工作流写入 Contents，用自带 GITHUB_TOKEN 创建标签和 Release。
3. 推送代码至 main，在 [Release](https://github.com/ssssdj/WeTypeImeCompat/actions/workflows/release.yml) 选择 main，输入四段递增版本号，不带 v。项目 Version 是本地默认值与下限，发布输入通过 MSBuild 覆盖该值，不修改源码。要复现某次发布，检出标签后执行 `./scripts/build.ps1 -Version 0.5.5.0` 并替换版本。
4. 检查发布页、附件和索引回读，确认索引仓库 Validate index 通过。工作流预检能检查 Secret 是否存在和仓库身份权限，实际写入仍受令牌权限及分支保护限制。

若发布后仅索引同步失败，修复权限后保留现有标签与 Release。用已认证 gh 执行以下命令，确保 PLUGIN_REPO_TOKEN 已由安全环境注入。仅对已确认发布的附件执行。

```powershell
$env:VERSION = '0.5.5.0'
gh release download "v$env:VERSION" --pattern "WeTypeImeCompat-v$env:VERSION.zip" --dir artifacts --clobber
gh api "repos/ssssdj/WeTypeImeCompat/releases/tags/v$env:VERSION" > artifacts/release.json
python scripts/index.py
```

索引脚本基于 main 最新文件 SHA 更新，冲突时重新合并，最多尝试五次。重复运行整个发布工作流会被已有标签拦截。
