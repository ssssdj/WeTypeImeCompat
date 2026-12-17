# 更新记录

## v0.5.6.0

- Isolate 每秒核验一次隔离状态，处理输入法上下文延迟出现或被重新关联的情况。卸载时最多尝试三次交还关联，仍失败时提示用户。
- Cancel 在取消组合串前再次检查输入法、窗口焦点及游戏和 Dalamud 的文本输入状态。保留 40 毫秒检查间隔与 80 毫秒等待时间。
- 旧设置导入后即使写入失败，本次仍沿用已读取的模式和开关，并提示重试保存。
- 区分异常临时停用和主动停用。新增 `/wetypeime debug` 输入法标识查询和长按测试的兼容工作帧占比。

## v0.5.5.0

- WeTypeGameInput 更名为 WeTypeImeCompat，显示名称为 WeType IME Compat。保留原命令、两种兼容模式与长按采样逻辑。
- 新配置不存在时尝试导入旧设置，保留旧文件。
- 使用 Dalamud.NET.Sdk 15.0.0 统一 API 15、.NET 10 Windows x64 构建和 DalamudPackager 打包。
- 增加包内版本与文件校验、GitHub Actions 手动发布和跨仓库索引同步。

## v0.5.4.0

更名前的本地版本，提供 Isolate、Cancel、运行统计和长按对照。
