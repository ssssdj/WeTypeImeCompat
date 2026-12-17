using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Windowing;

namespace WeTypeImeCompat;

internal sealed record SettingsSnapshot(ImeMode Mode, bool Enabled, string State, ScopeSettings Scope,
    ProfileLabels Labels, string ScopeNotice, bool SaveFailed, bool ProtectiveStop,
    int PositiveSamples, int MaxBytes, int AcceptedCancels, int RejectedCancels, int Detaches, int Restores,
    bool HoldsAssociation, bool Measuring, string TimingNotice,
    TimingResult? IsolateTiming, TimingResult? CancelTiming, TimingResult? OffTiming);

internal sealed class SettingsWindow : Window
{
    private readonly Func<SettingsSnapshot> getSettings;
    private readonly Action<ImeMode> setMode;
    private readonly Action<bool> setEnabled;
    private readonly Action<ImeScope> setScope;
    private readonly Action refreshProfile;
    private readonly Action<ImeId, bool> editSelection;
    private readonly Action<int> startTiming;
    private readonly Action stopTiming;
    private int duration = 20;

    internal SettingsWindow(Func<SettingsSnapshot> getSettings, Action<ImeMode> setMode, Action<bool> setEnabled,
        Action<ImeScope> setScope, Action refreshProfile, Action<ImeId, bool> editSelection, Action<int> startTiming, Action stopTiming)
        : base("WeType IME Compat · 设置###WeTypeImeCompatSettings")
    {
        this.getSettings = getSettings;
        this.setMode = setMode;
        this.setEnabled = setEnabled;
        this.setScope = setScope;
        this.refreshProfile = refreshProfile;
        this.editSelection = editSelection;
        this.startTiming = startTiming;
        this.stopTiming = stopTiming;
        Size = new Vector2(685, 610);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(480, 300),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public override void OnOpen() => refreshProfile();

    public override void PreDraw()
    {
        var em = ImGui.GetFontSize();
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(em, em * 0.8f));
    }

    public override void PostDraw() => ImGui.PopStyleVar();

    public override void Draw()
    {
        var settings = getSettings();
        var em = ImGui.GetFontSize();
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(em * 0.8f, em * 0.45f));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(em * 0.55f, em * 0.25f));
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(em * 0.4f, em * 0.25f));
        try
        {
            DrawStatus(settings);
            ImGui.Spacing();
            if (!ImGui.BeginTabBar("##settingsTabs")) return;
            try
            {
                if (ImGui.BeginTabItem("兼容设置"))
                {
                    try { DrawCompatibility(settings); }
                    finally { ImGui.EndTabItem(); }
                }
                if (ImGui.BeginTabItem("性能测试"))
                {
                    try { DrawPerformance(settings); }
                    finally { ImGui.EndTabItem(); }
                }
            }
            finally { ImGui.EndTabBar(); }
        }
        finally { ImGui.PopStyleVar(3); }
    }

    private static void DrawSection(string title)
    {
        ImGui.Separator();
        ImGui.TextColored(ImGuiColors.DalamudYellow, title);
    }

    private static void SameLineIfFits(float width)
    {
        if (ImGui.GetItemRectSize().X + ImGui.GetStyle().ItemSpacing.X + width <= ImGui.GetContentRegionAvail().X)
            ImGui.SameLine();
    }

    private void DrawStatus(SettingsSnapshot settings)
    {
        var enabled = settings.Enabled;
        if (ImGui.Checkbox("启用输入法兼容", ref enabled))
            setEnabled(enabled);
        var hint = settings.Enabled ? "更改自动保存" : "已停用，仍可预选模式";
        SameLineIfFits(ImGui.CalcTextSize(hint).X);
        ImGui.TextDisabled(hint);
        ImGui.TextWrapped($"当前状态：{settings.State}");
        if (settings.ProtectiveStop)
            ImGui.TextWrapped("异常保护已临时停用兼容，未更改已保存的开关。可用 /wetypeime off 保存停用状态。");
        if (settings.SaveFailed)
            ImGui.TextWrapped("设置写入失败。再次选择模式可重试保存。");
    }

    private void DrawCompatibility(SettingsSnapshot settings)
    {
        ImGui.Spacing();
        ImGui.TextWrapped("减少游戏操作时按下的字母被带入聊天框或其他输入框的情况。无法解决输入法本身的组字、候选词或上屏问题。");
        ImGui.Spacing();
        DrawSection("兼容模式");
        if (ImGui.RadioButton("隔离输入法  Isolate（推荐）", settings.Mode == ImeMode.Isolate))
            setMode(ImeMode.Isolate);
        const string cancel = "清理组合串  Cancel";
        SameLineIfFits(ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize(cancel).X);
        if (ImGui.RadioButton(cancel, settings.Mode == ImeMode.Cancel))
            setMode(ImeMode.Cancel);
        ImGui.TextWrapped(settings.Mode == ImeMode.Isolate
            ? "离开文本框时临时解除输入法关联，进入时恢复。微信输入法若漏掉首字母，可改用 Cancel。"
            : "保留输入法关联，离开文本框后约每 40 毫秒检查并尝试取消拼音。拼音可能短暂出现。");
        ImGui.Spacing();
        DrawSection("适用范围");
        if (ImGui.Button("刷新当前输入法"))
            refreshProfile();
        var profile = $"上次查询：{settings.Labels.Current.Name}";
        SameLineIfFits(ImGui.CalcTextSize(profile).X);
        ImGui.TextWrapped(profile);
        DrawScope(settings);

        ImGui.Spacing();
        DrawSection("运行统计");
        if (settings.Mode == ImeMode.Isolate || settings.HoldsAssociation)
        {
            var association = settings.HoldsAssociation ? "暂时持有原关联" : "无需交还";
            ImGui.TextWrapped($"解除关联 {settings.Detaches} 次  /  交还 {settings.Restores} 次  ·  {association}");
        }
        else
        {
            ImGui.TextWrapped($"检出非空组合串 {settings.PositiveSamples} 次（最大 {settings.MaxBytes} 字节）");
            ImGui.TextWrapped($"取消成功 {settings.AcceptedCancels} 次  /  失败 {settings.RejectedCancels} 次");
        }

        ImGui.TextDisabled("切换模式或重载后重新计数");
    }

    private void DrawScope(SettingsSnapshot settings)
    {
        if (settings.Mode == ImeMode.Cancel)
        {
            ImGui.TextWrapped("Cancel 仅支持微信输入法。切回 Isolate 后恢复原来的适用范围。");
            return;
        }

        var scope = settings.Scope;
        if (ImGui.RadioButton("仅微信输入法（推荐）", scope.Scope == ImeScope.WeType))
            setScope(ImeScope.WeType);
        if (ImGui.RadioButton("指定输入法", scope.Scope == ImeScope.Selected))
            setScope(ImeScope.Selected);
        if (ImGui.RadioButton("所有输入法（实验性）", scope.Scope == ImeScope.All))
            setScope(ImeScope.All);

        if (scope.Scope == ImeScope.All)
            ImGui.TextWrapped("适用于可识别的 TSF 输入法。若输入异常，请切回仅微信输入法。");
        if (scope.Scope != ImeScope.Selected) return;
        ImGui.TextWrapped("切换输入法后，请先刷新再添加。只处理列表中的输入法，空列表不生效。");
        if (!settings.Labels.Current.Id.Valid)
            ImGui.TextDisabled("当前没有可添加的输入法");
        else if (Array.IndexOf(scope.Selected, settings.Labels.Current.Id) >= 0)
            ImGui.TextDisabled("当前输入法已添加");
        else if (ImGui.Button("添加当前输入法"))
            editSelection(settings.Labels.Current.Id, true);
        if (settings.ScopeNotice.Length != 0)
            ImGui.TextWrapped(settings.ScopeNotice);
        foreach (var entry in settings.Labels.Selected)
        {
            if (ImGui.SmallButton(entry.RemoveButton))
                editSelection(entry.Id, false);
            ImGui.SameLine();
            ImGui.TextWrapped(entry.Name);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(entry.Id.Key);
        }
    }

    private void DrawPerformance(SettingsSnapshot settings)
    {
        ImGui.Spacing();
        ImGui.TextWrapped("选择场景稳定的区域，固定镜头。各轮使用相同的输入法、按键操作、画质、帧率上限和采样时长。");
        ImGui.TextWrapped("点击开始后窗口会收起。请在 5 秒内关闭文本框，然后重复相同的游戏字母键操作。采样完成后窗口会自动打开。期间避免转动镜头、打开菜单或切出游戏。");
        ImGui.Spacing();
        if (settings.Measuring)
        {
            if (ImGui.Button("停止采样"))
                stopTiming();
        }
        else
        {
            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 9);
            ImGui.SliderInt("时长（秒）", ref duration, 5, 60, "%d", ImGuiSliderFlags.AlwaysClamp);
            var start = settings.Enabled ? $"开始测试 {settings.Mode}" : "开始测试停用对照";
            SameLineIfFits(ImGui.CalcTextSize(start).X + 2 * ImGui.GetStyle().FramePadding.X);
            if (ImGui.Button(start))
                startTiming(duration);
        }

        if (settings.TimingNotice.Length != 0)
            ImGui.TextWrapped(settings.TimingNotice);

        ImGui.Spacing();
        DrawSection("各模式最近一次结果");
        if (settings.IsolateTiming == null && settings.CancelTiming == null && settings.OffTiming == null)
            ImGui.TextDisabled("完成首次测试后，这里将显示对照表。");
        else
            DrawTimingTable(settings);

        ImGui.Spacing();
        if (ImGui.CollapsingHeader("如何对照和解读结果"))
        {
            ImGui.TextWrapped("用相同画面和时长分别测试 Isolate、Cancel 和停用对照，每组建议重复 2–3 次。取消勾选顶部开关即可测停用对照。表格保留本次加载中各组的最新结果。");
            ImGui.TextWrapped("采样时长 / 样本数显示实际测了多久，以及记录了多少次游戏框架更新间隔。");
            ImGui.TextWrapped("兼容工作帧表示隔离生效或 Cancel 检测已启用的帧。比例偏低时请确认输入法、适用范围和焦点后重测。");
            ImGui.TextWrapped("更新 P99 表示约 99% 的游戏框架更新间隔不超过这个值。更新最大值表示本轮最慢的一次更新间隔。两项都以毫秒计。");
            ImGui.TextWrapped("达到 25 / 33.33 ms 的次数用于比较尖峰。达到 33.33 ms 的样本也会计入 25 ms 那一行。");
            ImGui.TextWrapped("插件 P99 和插件最大值分别表示兼容逻辑单次耗时的第 99 百分位和最大值，单位是毫秒。");
            ImGui.TextWrapped("比较多轮的更新 P99 和尖峰次数，可判断差异是否稳定。单次最大值容易受场景变化影响。");
        }
    }

    private static void DrawTimingTable(SettingsSnapshot settings)
    {
        if (!ImGui.BeginTable("##perfResultsByMetric", 4,
                ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg))
            return;
        try
        {
            ImGui.TableSetupColumn("指标", ImGuiTableColumnFlags.WidthStretch, 1.5f);
            ImGui.TableSetupColumn("Isolate");
            ImGui.TableSetupColumn("Cancel");
            ImGui.TableSetupColumn("停用对照");
            ImGui.TableHeadersRow();
            DrawTimingRow("采样时长 / 样本数", settings, static result => $"{result.Duration:F1} s / {result.Count}");
            DrawTimingRow("兼容工作帧", settings, static result => $"{result.Active} ({(double)result.Active / result.Count:P1})");
            DrawTimingRow("更新 P99（ms）", settings, static result => $"{result.P99:F2}");
            DrawTimingRow("更新最大值（ms）", settings, static result => $"{result.Max:F2}");
            DrawTimingRow("≥25 ms（次）", settings, static result => $"{result.Spikes}");
            DrawTimingRow("≥33.33 ms（次）", settings, static result => $"{result.SlowFrames}");
            DrawTimingRow("插件 P99（ms）", settings, static result => $"{result.UpdateP99:F3}");
            DrawTimingRow("插件最大值（ms）", settings, static result => $"{result.UpdateMax:F3}");
        }
        finally { ImGui.EndTable(); }
    }

    private static void DrawTimingRow(string label, SettingsSnapshot settings, Func<TimingResult, string> format)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextWrapped(label);
        ImGui.TableNextColumn();
        ImGui.TextWrapped(settings.IsolateTiming is { } isolate ? format(isolate) : "—");
        ImGui.TableNextColumn();
        ImGui.TextWrapped(settings.CancelTiming is { } cancel ? format(cancel) : "—");
        ImGui.TableNextColumn();
        ImGui.TextWrapped(settings.OffTiming is { } off ? format(off) : "—");
    }
}
