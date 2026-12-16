# WeType IME Compat

减少 FF14 国服中使用 Windows 微信输入法时，长按移动键后聊天框带入旧拼音的问题。

A Dalamud API 15 plugin for Windows that helps prevent stale WeType composition after movement in FFXIV.

## 安装与首次使用

需要 Windows x64、微信输入法和运行 Dalamud API 15 的游戏客户端。先停用旧版，避免同时注册 `/wetypeime`。请保留旧版配置。

1. 输入 `/xlsettings`，进入「插件」中的自定义插件仓库，添加以下地址，点击「＋」并保存。只需添加一次。

   `https://raw.githubusercontent.com/ssssdj/DalamudPluginRepo/main/repo.json`

2. 在 `/xlplugins` 刷新列表，找到 **WeType IME Compat** 并安装。首版须等 [Release](https://github.com/ssssdj/WeTypeImeCompat/releases) 和索引同步成功后才会显示。
3. 登录角色，输入 `/wetypeime`。首次使用默认启用 Isolate。关闭设置与文本框，切到微信输入法中文模式，按住 W 数秒后松开，按 Enter 输入 ni。检查有没有旧拼音、首字母是否完整。

## 原理与设置

长按移动键时，输入法可能积累尚未提交的组合串。插件逐帧检查登录状态、前台窗口、窗口线程、微信输入法及游戏和 ImGui 输入状态。在文本输入或键盘被捕获时暂停处理。只查询组合串长度，不读取拼音内容。

| 模式 | 行为 | 观察指标 |
| --- | --- | --- |
| Isolate | 非文本状态临时解除游戏窗口的 IMM 关联，进入文本框、切出游戏或停用时尝试交还 | 解除关联、交还、是否持有原关联 |
| Cancel | 保持关联，约每 40 ms 检查长度，非文本状态持续至少 80 ms 后复核并取消非空组合串 | 非空采样、成功与失败次数 |

设置窗口可切换模式、启停兼容、查看状态和运行长按对照。用 `/wetypeime status` 查看统计，`isolate` 或 `cancel` 选择并启用模式，`off` 停用，`on` 恢复上次选择。用 `/wetypeime perf 20` 开始 20 秒采样，`/wetypeime perf stop` 中止。详见[对照测试与命令](使用说明.txt)。

## 配置迁移

启停和模式由 Dalamud 保存。新版优先使用现有配置。仅当没有新配置时，读取宿主 ConfigFile 同目录下的 `WeTypeGameInput.json`，忽略旧类型元数据，用当前模型读取 Version、Mode、Enabled，再通过 SavePluginConfig 保存为 `WeTypeImeCompat.json`。缺失字段默认是 2、isolate、true。历史 off 和 observe 按停用处理。旧文件保留，新文件存在时不会重复导入。读取或保存异常会写入日志并使用默认设置。没有其他独立配置文件。

## 常见问题

- **聊天漏首字母怎么办？** 焦点按帧检测，试用 `/wetypeime cancel`。该模式可能短暂显示拼音。
- **打开设置后为何暂停？** ImGui 可能捕获键盘。关闭窗口再试。
- **如何停用或回退？** 先执行 `/wetypeime off`，确认没有持有原关联，再在插件列表停用或卸载。恢复持续失败时重启游戏。不要同时启用两个版本。
- **如何反馈？** 在 [Issues](https://github.com/ssssdj/WeTypeImeCompat/issues) 提供游戏与插件版本、模式、复现步骤和脱敏日志。

## 开发与发布

安装 .NET 10 x64 SDK 和 PowerShell 7.4+，将 DALAMUD_HOME 指向含 Dalamud.dll 的 API 15 目录，在项目根目录运行 `./scripts/build.ps1`。手动调试可将生成的 DLL 路径加入本地插件。发布时在 Actions → Release → Run workflow 选择 main 并输入四段版本号。详见[开发与发布](DEVELOPING.md)和[更新记录](CHANGELOG.md)。
