# WeType IME Compat

在 FF14 国服使用微信输入法时，长按移动键可能积累未提交的拼音。本插件减少打开聊天框时带入的旧拼音，保留正常的中文输入。

A Dalamud API 15 plugin for Windows that helps prevent stale WeType composition after movement in FFXIV.

## 安装

需要 Windows x64、微信输入法和 Dalamud API 15。登录角色后，输入 `/xlplugins` 确认能打开插件列表。以下两种安装方式任选其一。

> 从 WeTypeGameInput 升级时，请先停用旧版。首次启动若没有新版配置，插件会尝试导入旧设置并保留原文件。

### 在线安装（推荐）

1. 在游戏聊天框输入 `/xlsettings`，打开「插件 → 自定义插件仓库」。
2. 粘贴以下地址，点击「＋」，确认已勾选并保存。仓库只需添加一次。

   ```text
   https://raw.githubusercontent.com/ssssdj/DalamudPluginRepo/main/repo.json
   ```

3. 输入 `/xlplugins`，刷新列表，搜索 **WeType IME Compat**，安装并启用。以后可在插件列表中更新。

### 本地安装

1. 打开 [GitHub 最新发布页](https://github.com/ssssdj/WeTypeImeCompat/releases/latest)，在 **Assets** 中下载文件名以 `WeTypeImeCompat-v` 开头的 ZIP 安装包。
2. 解压到固定目录，确保 `WeTypeImeCompat.dll` 和 `WeTypeImeCompat.json` 在同一文件夹中。
3. 输入 `/xlsettings`，打开「插件 → 本地插件」，填写 DLL 的完整路径。例如：

   ```text
   D:\FFXIVPlugins\WeTypeImeCompat\WeTypeImeCompat.dll
   ```

4. 点击「＋」，确认路径已勾选并保存。在 `/xlplugins` 中找到 **WeType IME Compat** 并启用。

本地更新时，先停用插件，将新版 ZIP 中的 DLL 和 JSON 一起替换到原目录，再重新启用。

## 首次使用

输入 `/wetypeime` 打开设置。全新安装默认勾选「启用微信输入法兼容」，模式为 **Isolate**。启用状态和模式会自动保存。

切到微信输入法中文模式，关闭设置和聊天框，按住 W 几秒后松开。按 Enter 打开聊天框，输入 `ni`，检查是否有旧拼音、能否从第一个字母开始组字。如果偶尔漏掉首字母，切换到 **Cancel** 再试。

## 模式与设置

插件只处理前台游戏窗口。角色已登录、窗口和线程匹配、检测到微信输入法，且游戏和 Dalamud 没有接收文本或捕获键盘时，兼容逻辑才会运行。插件只查询组合串长度，不读取拼音内容。

| 模式 | 工作方式 | 设置窗口中的统计 |
| --- | --- | --- |
| Isolate（默认） | 非文本操作期间临时解除游戏窗口的 IMM 输入法关联。进入文本框、切出游戏、切换输入法或停用时尝试交还原关联。 | 解除关联次数、交还次数、当前是否持有原关联 |
| Cancel | 保留关联，约每 40 毫秒检查一次组合串长度。非文本状态持续至少 80 毫秒后，复核输入法并请求取消非空组合串。长按时拼音可能短暂出现。 | 非空采样、取消成功与失败次数 |

## 常用命令

| 命令 | 作用 |
| --- | --- |
| `/wetypeime` | 打开设置 |
| `/wetypeime debug` | 查看当前输入法的 TSF 类和配置标识，便于排查识别问题 |
| `/wetypeime status` | 查看状态和运行统计 |
| `/wetypeime isolate` | 切换到 Isolate 并启用 |
| `/wetypeime cancel` | 切换到 Cancel 并启用 |
| `/wetypeime off` | 停用兼容并尝试交还关联，保留模式选择 |
| `/wetypeime on` | 重新启用所选模式 |
| `/wetypeime perf 20` | 开始长按采样，可选 5–60 秒，省略秒数时默认 20 秒 |
| `/wetypeime perf stop` | 停止当前采样 |

<details>
<summary>如何做长按对照测试</summary>

1. 在人少的区域找一个墙角，贴墙站稳，固定镜头。保持微信输入法中文模式、画质和帧率上限一致。
2. 在设置中选择模式和时长，点击开始。窗口收起后有约 5 秒准备时间，关闭聊天框，面向墙角按住 W，直到采样完成。
3. 分别测试 Isolate、Cancel 和停用状态。每组用相同时长测 2–3 次。切出游戏、退出角色或更改模式及启用状态会中止当前采样。
4. 采样完成后设置窗口自动打开，显示各组最近一次有效结果。完整结果也会写入聊天和 `dalamud.log`。测试结束后记得重新启用所选模式。

先检查「兼容工作帧」占比。它表示插件判定隔离生效或 Cancel 检测启用的样本比例，停用对照应为 0%。启用时比例偏低，请检查输入法和文本焦点后再测。

比较相同时长下的更新间隔 P99、最大值和尖峰次数。P99 表示约 99% 的更新间隔不超过该值。≥25 毫秒和 ≥33.33 毫秒两组计数有重叠。插件更新耗时仅统计兼容逻辑，不含窗口绘制和输入法自身的全部开销。

</details>

## 常见问题

- **异常停用后怎么办？** 插件会提示临时停用并尝试交还输入法关联。检查输入是否恢复后，可用 `/wetypeime on` 重试，或用 `/wetypeime off` 保存停用状态。

- **打开设置后为何暂停？** Dalamud 可能暂时捕获键盘，关闭设置窗口后再试。
- **如何卸载？** 先执行 `/wetypeime off`。使用 Isolate 时确认设置中显示「无需交还」，再在 `/xlplugins` 中停用插件。在线安装的版本可直接卸载，本地安装的版本还需在 `/xlsettings` 的「本地插件」中移除 DLL 路径。若输入法关联持续无法恢复，请重启游戏。
- **如何反馈？** 在 [Issues](https://github.com/ssssdj/WeTypeImeCompat/issues) 提供游戏与插件版本、模式、复现步骤和脱敏日志。

## 开发与发布

安装 .NET 10 x64 SDK 和 PowerShell 7.4+，将 `DALAMUD_HOME` 指向含 `Dalamud.dll` 的 API 15 目录，在项目根目录运行 `./scripts/build.ps1`。发布时在 Actions → Release → Run workflow 选择 `main` 并输入四段版本号。详见[开发与发布](DEVELOPING.md)和[更新记录](CHANGELOG.md)。
