using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace WeTypeImeCompat;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/wetypeime";
    private const string ChatTag = "输入法兼容";
    private readonly IFramework framework;
    private readonly Func<bool> canCancel;
    private readonly IClientState client;
    private readonly IChatGui chat;
    private readonly ICommandManager commands;
    private readonly IPluginLog log;
    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ProfileReader profile = new();
    private readonly WindowImeAssociation association = new(new WindowsIme());
    private readonly WindowSystem windows = new("WeTypeImeCompat");
    private readonly SettingsWindow settingsWindow;

    private PluginConfiguration? savedConfiguration;
    private ImeMode mode;
    private ImeActivation activation;
    private bool disposed, settingsVisible;
    private int windowRequest;
    private nint knownForeground, gameWindow;
    private uint windowThread;
    private long nextProfile, nextSample, idleSince = -1;
    private ImeId activeId;
    private bool isolationAllowed;
    private ScopeSettings scope;
    private ProfileLabels labels = ProfileLabels.Empty;
    private string scopeNotice = "";
    private string state = "等待焦点检测";
    private bool saveFailed;
    private int positiveSamples, acceptedCancels, rejectedCancels, maxBytes;
    private long nextIsolationCheck;
    private bool working;
    private long nextRestore, nextSnapshot;
    private int detachCount, restoreCount;
    private FrameTiming? timing;
    private string timingNotice = "";
    private TimingResult? isolateTiming, cancelTiming, offTiming;
    private SettingsSnapshot snapshot;

    public Plugin(IFramework framework, IClientState client, IChatGui chat, ICommandManager commands, IPluginLog log,
        IDalamudPluginInterface pluginInterface)
    {
        this.framework = framework;
        canCancel = CanCancel;
        this.client = client;
        this.chat = chat;
        this.commands = commands;
        this.log = log;
        this.pluginInterface = pluginInterface;
        var loaded = LoadConfiguration();
        scope = ScopeSettings.Load(loaded);
        savedConfiguration = saveFailed ? null : loaded;
        var preference = PluginConfiguration.Read(loaded);
        mode = preference.Mode;
        activation = new(preference.Enabled);
        if (!activation.Enabled)
            state = "已停用";
        snapshot = ReadSettings();
        settingsWindow = new SettingsWindow(() => Volatile.Read(ref snapshot),
            selected => Queue(() => ApplySettings(selected)),
            value => Queue(() => ApplySettings(mode, value)),
            value => Queue(() => ChangeScope(scope with { Scope = value })),
            () => Queue(RefreshDisplayedProfile),
            (id, add) => Queue(() => EditSelection(id, add)),
            seconds => Queue(() => StartTiming(seconds)),
            () => Queue(() => StopTiming("已停止采样。")));
        windows.AddWindow(settingsWindow);

        if (!commands.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "打开设置 | status 查看统计 | debug 输入法标识 | isolate / cancel 切换模式 | on / off 启停 | perf [秒数] 采样",
        }))
            throw new InvalidOperationException("命令 /wetypeime 已被使用。");
        var loadReason = pluginInterface.Reason;
        if ((loadReason & (PluginLoadReason.Boot | PluginLoadReason.Update)) == 0)
            OpenSettings();
        pluginInterface.UiBuilder.Draw += Draw;
        pluginInterface.UiBuilder.OpenConfigUi += OpenSettings;
        framework.Update += OnFrame;
        log.Information($"WeTypeImeCompat {typeof(Plugin).Assembly.GetName().Version} ready. Mode={mode} Enabled={activation.Enabled} LoadReason={loadReason}");
    }

    private PluginConfiguration? LoadConfiguration() =>
        ConfigurationMigration.Load(pluginInterface.ConfigFile,
            () => pluginInterface.GetPluginConfig() as PluginConfiguration,
            value => pluginInterface.SavePluginConfig(value),
            message => log.Information(message),
            ex => log.Error(ex, "WeTypeImeCompat configuration load or migration failed. Using defaults."),
            ex =>
            {
                saveFailed = true;
                log.Error(ex, "WeTypeImeCompat could not save imported settings. Keeping them in memory.");
            });

    private void OpenSettings() => Interlocked.Exchange(ref windowRequest, 1);

    private void Draw()
    {
        if (Volatile.Read(ref disposed))
            return;
        var request = Interlocked.Exchange(ref windowRequest, 0);
        if (request != 0)
            settingsWindow.IsOpen = request == 1;
        windows.Draw();
        Volatile.Write(ref settingsVisible, settingsWindow.IsOpen);
    }

    private void Queue(Action action)
    {
        _ = framework.RunOnFrameworkThread(() =>
        {
            if (!Volatile.Read(ref disposed))
                action();
        });
    }

    private void OnCommand(string command, string arguments)
    {
        var argument = arguments.Trim().ToLowerInvariant();
        if (argument is "" or "settings")
        {
            OpenSettings();
            return;
        }

        Queue(() =>
        {
            switch (argument)
            {
                case "isolate": ApplySettings(ImeMode.Isolate, true); break;
                case "cancel": ApplySettings(ImeMode.Cancel, true); break;
                case "on": ApplySettings(mode, true); break;
                case "off": ApplySettings(mode, false); break;
                case "status": PrintStatus(); return;
                case "debug":
                    var kind = profile.Read(out var id);
                    chat.Print($"TSF {kind} · Class={id.Class} · Profile={id.Profile}", ChatTag);
                    return;
                case "perf stop": StopTiming("已停止采样。"); return;
                case "perf": StartTiming(20); return;
                default:
                    if (argument.StartsWith("perf ", StringComparison.Ordinal)
                        && int.TryParse(argument.AsSpan(5), out var seconds))
                        StartTiming(seconds);
                    else
                        chat.Print("/wetypeime [status | debug | isolate | cancel | on | off | perf [5–60] | perf stop]", ChatTag);
                    return;
            }
            PrintStatus();
        });
    }

    private void ReportProfileError(Exception ex) =>
        log.Warning(ex, "Could not query the input method for display.");

    private ImeId QueryDisplayedProfile(out string unavailable)
    {
        try
        {
            var kind = profile.Read(out var id);
            unavailable = kind == ProfileKind.Keyboard ? "普通键盘布局" : "未识别";
            return id;
        }
        catch (Exception ex)
        {
            ReportProfileError(ex);
            unavailable = "查询失败，请重试";
            return default;
        }
    }

    private void RefreshDisplayedProfile()
    {
        var current = QueryDisplayedProfile(out var unavailable);
        labels = ProfileLabels.Build(current, unavailable, scope.Selected, ProfileReader.Describe, ReportProfileError);
        scopeNotice = "";
        PublishSettings();
    }

    private void EditSelection(ImeId id, bool add)
    {
        if (mode != ImeMode.Isolate || scope.Scope != ImeScope.Selected || !id.Valid)
            return;
        if (add)
        {
            var current = QueryDisplayedProfile(out _);
            if (current != id)
            {
                scopeNotice = "当前输入法已变化或无法识别，请刷新后再添加。";
                PublishSettings();
                return;
            }
        }
        if (scope.Selected.Contains(id) == add) return;
        var list = add ? scope.Selected.Append(id) : scope.Selected.Where(item => item != id);
        ChangeScope(scope with { Selected = list.ToArray() });
    }

    private void ChangeScope(ScopeSettings updated)
    {
        if (mode != ImeMode.Isolate) return;
        var listChanged = !ReferenceEquals(updated.Selected, scope.Selected);
        if (updated != scope)
        {
            StopTiming("适用范围已变化，本轮采样已停止。");
            if (!RestoreAssociation(force: true))
            {
                PublishSettings();
                return;
            }
            scope = updated;
            scopeNotice = "";
            nextProfile = nextIsolationCheck = 0;
            state = activation.Enabled ? "等待焦点检测" : "已停用";
        }
        SaveSettings();
        if (listChanged)
            labels = ProfileLabels.Build(labels.Current.Id, labels.Current.Name, scope.Selected,
                ProfileReader.Describe, ReportProfileError);
        PublishSettings();
    }

    private void ApplySettings(ImeMode selected, bool? request = null)
    {
        var updated = activation.Apply(request);
        if (selected != mode || updated != activation || (!updated.Enabled && association.Window != 0))
        {
            StopTiming("设置已变化，本轮采样已停止。");
            if (!RestoreAssociation(force: true))
            {
                if (request == false)
                {
                    activation = updated;
                    SaveSettings();
                }
                PublishSettings();
                return;
            }

            if (selected != mode)
            {
                positiveSamples = acceptedCancels = rejectedCancels = maxBytes = 0;
                detachCount = restoreCount = 0;
            }
            mode = selected;
            activation = updated;
            state = activation.Enabled ? "等待焦点检测" : "已停用";
            nextIsolationCheck = 0;
            idleSince = -1;
            nextProfile = nextSample = 0;
        }

        SaveSettings();
        PublishSettings();
    }

    private void SaveSettings()
    {
        var updated = PluginConfiguration.Create(mode, activation.Requested, scope);
        if (savedConfiguration?.Version == updated.Version
            && savedConfiguration.Mode == updated.Mode && savedConfiguration.Enabled == updated.Enabled
            && savedConfiguration.Scope == updated.Scope
            && (savedConfiguration.SelectedProfiles ?? []).SequenceEqual(updated.SelectedProfiles))
        {
            saveFailed = false;
            return;
        }

        try
        {
            pluginInterface.SavePluginConfig(updated);
            savedConfiguration = updated;
            saveFailed = false;
        }
        catch (Exception exception)
        {
            saveFailed = true;
            log.Error(exception, "WeTypeImeCompat could not save settings.");
            chat.Print("设置已应用。写入失败，重新加载后可能恢复到上次保存的设置。", ChatTag);
        }
    }

    private void PrintStatus()
    {
        var id = QueryDisplayedProfile(out var unavailable);
        var name = id.Valid ? ProfileLabels.Resolve(id, ProfileReader.Describe, ReportProfileError) : unavailable;
        chat.Print($"{mode} · {state} · 当前输入法 {name} · " +
            $"非文本有组合串 {positiveSamples} 次（最大 {maxBytes} 字节） · " +
            $"取消成功 {acceptedCancels} / 失败 {rejectedCancels} · " +
            $"解除 {detachCount} / 交还 {restoreCount} · " +
            $"持有原关联 {(association.Window != 0 ? "是" : "否")}", ChatTag);
    }

    private void StartTiming(int seconds)
    {
        if (seconds is < 5 or > 60)
        {
            chat.Print("采样时长应为 5–60 秒。", ChatTag);
            return;
        }
        if (timing != null)
        {
            chat.Print("已有采样正在进行。", ChatTag);
            return;
        }
        if (association.Window != 0 && !activation.Enabled)
        {
            chat.Print("请等原关联恢复后再开始采样。", ChatTag);
            return;
        }

        var window = NativeIme.GetForegroundWindow();
        if (!client.IsLoggedIn || GameWindowThread(window) != NativeIme.GetCurrentThreadId())
        {
            timingNotice = "请在已登录的 FF14 前台窗口开始采样。";
            chat.Print(timingNotice, ChatTag);
            PublishSettings();
            return;
        }

        timing = new FrameTiming(window, seconds);
        var label = activation.Enabled ? mode.ToString() : "停用对照";
        timingNotice = $"{label} 将在约 5 秒后开始采样，持续 {seconds} 秒。";
        Interlocked.Exchange(ref windowRequest, -1);
        chat.Print($"{timingNotice} 关闭文本框，固定镜头，重复相同的字母键操作直至采样结束。", ChatTag);
        PublishSettings();
    }

    private void StopTiming(string reason)
    {
        if (timing == null)
            return;
        timing = null;
        timingNotice = reason;
        chat.Print(reason, ChatTag);
        PublishSettings();
    }

    private void OnFrame(IFramework _)
    {
        if (Volatile.Read(ref disposed))
            return;

        working = false;
        var capture = timing;
        var start = capture != null ? Stopwatch.GetTimestamp() : 0;
        try
        {
            if (activation.Enabled)
                UpdateIme();
            else if (association.Window != 0)
                RestoreAssociation();
        }
        catch (Exception exception)
        {
            activation = activation.Stop();
            state = "调用失败，已停用";
            log.Error(exception, "WeTypeImeCompat compatibility mode stopped.");
            RestoreAssociation(force: true);
            StopTiming("兼容功能已停用，本轮采样作废。");
        }

        if (capture != null && timing == capture)
            MeasureFrame(capture, start, Stopwatch.GetTimestamp() - start);

        if (Volatile.Read(ref settingsVisible))
        {
            var now = Environment.TickCount64;
            if (now >= nextSnapshot)
            {
                nextSnapshot = now + 200;
                PublishSettings();
            }
        }
    }

    private void MeasureFrame(FrameTiming capture, long start, long elapsed)
    {
        if (!client.IsLoggedIn)
        {
            StopTiming("已退出角色，本轮采样作废。");
            return;
        }
        if (NativeIme.GetForegroundWindow() != capture.Window)
        {
            StopTiming("游戏离开前台，本轮采样作废。");
            return;
        }
        if (!capture.AddFrame(start, elapsed, working))
            return;

        timing = null;
        var result = capture.Summarize();
        if (result == null)
        {
            timingNotice = "有效帧不足。";
            chat.Print(timingNotice, ChatTag);
            PublishSettings();
            return;
        }
        var label = activation.Enabled ? mode.ToString() : "停用对照";
        if (!activation.Enabled)
            offTiming = result;
        else if (mode == ImeMode.Isolate)
            isolateTiming = result;
        else
            cancelTiming = result;

        timingNotice = result.BufferFull ? $"{label} 缓冲区已满，采样提前结束。" : $"{label} 采样完成。";
        var summary = $"{label} · {result.Format()}";
        chat.Print(summary, ChatTag);
        log.Information($"WeTypeImeCompat perf: {summary}");
        PublishSettings();
        OpenSettings();
    }

    private void PublishSettings() => Volatile.Write(ref snapshot, ReadSettings());

    private SettingsSnapshot ReadSettings() => new(mode, activation.Enabled, state, scope, labels,
        scopeNotice, saveFailed, activation.Suspended && activation.Requested,
        positiveSamples, maxBytes, acceptedCancels, rejectedCancels, detachCount, restoreCount,
        association.Window != 0, timing != null, timingNotice, isolateTiming, cancelTiming, offTiming);

    private void UpdateIme()
    {
        if (!client.IsLoggedIn)
        {
            Suspend("等待登录");
            return;
        }

        var foreground = NativeIme.GetForegroundWindow();
        if (foreground != knownForeground)
        {
            knownForeground = foreground;
            windowThread = GameWindowThread(foreground);
            gameWindow = windowThread != 0 ? foreground : 0;
            nextIsolationCheck = 0;
            idleSince = -1;
            nextProfile = 0;
        }
        if (gameWindow == 0 || windowThread != NativeIme.GetCurrentThreadId() || NativeIme.GetFocus() != gameWindow)
        {
            Suspend(gameWindow == 0 ? "游戏不在前台" : "窗口线程或键盘焦点不匹配");
            return;
        }

        if (!CanProcessInput())
            return;

        var now = Environment.TickCount64;
        if (mode == ImeMode.Isolate)
            UpdateIsolation(now);
        else
            UpdateCancel(now);
    }

    private unsafe bool CanProcessInput()
    {
        var atk = RaptureAtkModule.Instance();
        if (atk == null || !ImGuiHelpers.IsImGuiInitialized || ImGui.GetCurrentContext().IsNull)
        {
            Suspend("文本焦点未知");
            return false;
        }
        var io = ImGui.GetIO();
        if (io.IsNull || io.WantTextInput || io.WantCaptureKeyboard || atk->IsTextInputActive())
        {
            Suspend("游戏或 Dalamud 正在接收键盘输入");
            return false;
        }
        return true;
    }

    private bool CanCancel()
    {
        if (!activation.Enabled || disposed || !client.IsLoggedIn || profile.Read() != ProfileKind.WeType
            || NativeIme.GetForegroundWindow() != gameWindow || NativeIme.GetFocus() != gameWindow)
        {
            nextProfile = 0;
            Suspend("取消前输入环境已变化");
            return false;
        }
        return CanProcessInput();
    }

    private void UpdateCancel(long now)
    {
        if (idleSince < 0)
            idleSince = now;
        if (now >= nextProfile)
        {
            profile.Read(out activeId);
            nextProfile = now + 500;
        }
        if (!scope.Allows(ImeMode.Cancel, activeId))
        {
            Suspend("当前输入法不是已识别的微信输入法");
            return;
        }
        working = true;
        state = "微信输入法，正在检测非文本组合串";
        if (now < nextSample)
            return;
        nextSample = now + 40;

        var bytes = NativeIme.ReadComposition(gameWindow, null, out _);
        if (bytes > 0)
        {
            positiveSamples++;
            maxBytes = Math.Max(maxBytes, bytes);
        }
        if (now - idleSince < 80 || bytes <= 0)
            return;
        if (NativeIme.ReadComposition(gameWindow, canCancel, out var success) > 0 && success.HasValue)
        {
            if (success.Value) acceptedCancels++;
            else rejectedCancels++;
        }
    }

    private void UpdateIsolation(long now)
    {
        if (association.Window != 0 && association.Window != gameWindow && !RestoreAssociation(force: true))
            return;

        // The actual TIP can change even if the keyboard layout stays the same.
        if (ScopeSettings.NeedsProfileCheck(now, nextProfile, nextIsolationCheck, isolationAllowed))
        {
            profile.Read(out var current);
            nextProfile = now + 100;
            if (activeId != current)
            {
                nextIsolationCheck = 0;
                if (!RestoreAssociation(force: true)) return;
                activeId = current;
            }
            isolationAllowed = scope.Allows(ImeMode.Isolate, current);
        }
        if (!isolationAllowed)
        {
            nextIsolationCheck = 0;
            state = "当前输入法不在适用范围内";
            RestoreAssociation(force: true);
            return;
        }

        if (now < nextIsolationCheck)
        {
            working = association.Window != 0;
            return;
        }
        nextIsolationCheck = now + 1000;
        var held = association.Window != 0;
        if (association.StillDetached())
        {
            working = true;
            return;
        }
        if (held)
            restoreCount++;
        if (NativeIme.GetForegroundWindow() != gameWindow || NativeIme.GetFocus() != gameWindow)
        {
            Suspend("前台或键盘焦点已变化");
            return;
        }

        switch (association.Detach(gameWindow))
        {
            case DetachResult.Detached:
                working = true;
                detachCount++;
                state = "已解除 IMM 关联";
                break;
            case DetachResult.MissingContext:
                state = "游戏窗口原本无 IMM 关联";
                break;
            case DetachResult.Failed:
                activation = activation.Stop();
                state = "解除 IMM 关联失败，已停用";
                log.Warning("WeTypeImeCompat could not detach the window's IMM association.");
                RestoreAssociation(force: true);
                StopTiming("解除 IMM 关联失败，本轮采样作废。");
                break;
        }
    }

    private static uint GameWindowThread(nint window)
    {
        var thread = NativeIme.GetWindowThreadProcessId(window, out var process);
        if (thread == 0 || process != (uint)Environment.ProcessId)
            return 0;
        var className = new StringBuilder(32);
        return NativeIme.GetClassName(window, className, className.Capacity) != 0
            && className.ToString() == "FFXIVGAME" ? thread : 0;
    }

    private void Suspend(string reason)
    {
        working = false;
        idleSince = -1;
        state = reason;
        if (mode == ImeMode.Isolate)
        {
            nextIsolationCheck = 0;
            nextProfile = 0;
        }
        RestoreAssociation(force: true);
    }

    private bool RestoreAssociation(bool force = false)
    {
        if (association.Window == 0)
            return true;

        var now = Environment.TickCount64;
        if (!force && now < nextRestore)
            return false;

        var restored = false;
        try
        {
            restored = association.Restore();
        }
        catch (Exception exception)
        {
            log.Error(exception, "WeTypeImeCompat IMM association restore failed.");
        }

        if (!restored)
        {
            if (nextRestore == 0)
                log.Warning("WeTypeImeCompat could not restore the IMM association. Will retry on the window thread.");
            nextRestore = now + 100;
            activation = activation.Stop();
            state = "已停用，正在重试恢复 IMM 关联";
            StopTiming("IMM 关联待恢复，本轮采样作废。");
            return false;
        }

        if (nextRestore != 0)
            state = "已停用，IMM 关联已交还";
        nextRestore = 0;
        restoreCount++;
        return true;
    }

    public void Dispose()
    {
        Volatile.Write(ref disposed, true);
        commands.RemoveHandler(Command);
        pluginInterface.UiBuilder.OpenConfigUi -= OpenSettings;
        pluginInterface.UiBuilder.Draw -= Draw;
        framework.Update -= OnFrame;

        void Cleanup()
        {
            try
            {
                if (!association.Restore(attempts: 3))
                {
                    log.Warning("WeTypeImeCompat could not restore IMM after three attempts.");
                    chat.Print("卸载时未能交还输入法关联。若无法输入中文，请重启游戏。", ChatTag);
                }
            }
            catch (Exception ex)
            {
                log.Error(ex, "WeTypeImeCompat unload failed to restore IMM.");
            }
            finally
            {
                profile.Dispose();
            }
        }

        if (framework.IsInFrameworkUpdateThread)
            Cleanup();
        else
        {
            try
            {
                if (!framework.RunOnFrameworkThread(Cleanup).Wait(TimeSpan.FromSeconds(2)))
                    log.Warning("WeTypeImeCompat IME cleanup is queued on the framework thread.");
            }
            catch (Exception exception)
            {
                log.Error(exception, "WeType IME cleanup failed.");
            }
        }
    }
}
