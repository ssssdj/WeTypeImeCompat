using System.Diagnostics;
using WeTypeImeCompat;

internal static class ImeTests
{
    private sealed class FakeIme : IWindowIme
    {
        internal nint Handle;
        internal int Failures, Writes;
        internal uint Thread = 1;
        public uint Owner(nint window, out uint process)
        {
            process = (uint)Environment.ProcessId;
            return 1;
        }
        public uint CurrentThread() => Thread;
        public nint Context(nint window) => Handle;
        public bool Associate(nint window, nint context)
        {
            Writes++;
            if (Failures > 0)
            {
                Failures--;
                return false;
            }
            Handle = context;
            return true;
        }
    }

    private static void TestScope()
    {
        var weType = new ImeId(new("86598FB9-66A2-463E-B9C2-AEB906D477AD"),
            new("607FDF85-FCC8-4DBD-A365-41296F980C9C"), 0x804);
        var other = new ImeId(Guid.NewGuid(), Guid.NewGuid(), 0x804);
        var legacy = System.Text.Json.JsonSerializer.Deserialize<PluginConfiguration>(
            """{"Mode":"cancel","Enabled":false}""");
        var defaults = ScopeSettings.Load(legacy);
        if (!defaults.Allows(ImeMode.Isolate, weType) || defaults.Allows(ImeMode.Isolate, other))
            throw new Exception("Legacy defaults");
        var selected = ScopeSettings.Load(new() { Scope = "selected", SelectedProfiles = ["bad", other.Key, other.Key] });
        if (selected.Selected.Length != 1 || !selected.Allows(ImeMode.Isolate, other)
            || selected.Allows(ImeMode.Isolate, other with { Language = 0x409 })
            || selected.Allows(ImeMode.Isolate, weType)) throw new Exception("Selection");
        var json = System.Text.Json.JsonSerializer.Serialize(PluginConfiguration.Create(ImeMode.Cancel, false, selected));
        var saved = System.Text.Json.JsonSerializer.Deserialize<PluginConfiguration>(json);
        if (PluginConfiguration.Read(saved) != (ImeMode.Cancel, false)
            || !ScopeSettings.Load(saved).Allows(ImeMode.Isolate, other)) throw new Exception("Round trip");
        var empty = selected with { Selected = [] };
        if (empty.Allows(ImeMode.Isolate, weType) || empty.Allows(ImeMode.Isolate, other))
            throw new Exception("Empty list");
        var all = ScopeSettings.Load(new() { Scope = "all" });
        if (!all.Allows(ImeMode.Isolate, other) || !all.Allows(ImeMode.Isolate, weType))
            throw new Exception("All profiles");
        foreach (var scope in new[] { defaults, selected, empty, all })
            if (scope.Allows(ImeMode.Isolate, default) || scope.Allows(ImeMode.Cancel, other)
                || !scope.Allows(ImeMode.Cancel, weType)) throw new Exception("Scope guard");
        Console.WriteLine("Scope and settings tests passed");
    }

    private static void TestActivationAndRecheck()
    {
        var stopped = new ImeActivation(true).Stop();
        var changedMode = stopped.Apply(null);
        var saved = PluginConfiguration.Create(ImeMode.Cancel, changedMode.Requested, ScopeSettings.Load(null));
        if (changedMode.Enabled || !changedMode.Suspended || !saved.Enabled || saved.Mode != "cancel")
            throw new Exception("Mode change persisted a temporary stop");
        if (!stopped.Apply(true).Enabled || stopped.Apply(false).Requested || stopped.Apply(false).Suspended)
            throw new Exception("Explicit on/off must override a temporary stop");
        if (new ImeActivation(false).Apply(null).Requested)
            throw new Exception("Changing mode while disabled");

        // A replacement context appears just before the 1 s check. The last profile
        // check at 990 ms is not due until 1090 ms, but must not authorize a detach.
        if (!ScopeSettings.NeedsProfileCheck(1006, 1090, 1000, true)
            || ScopeSettings.NeedsProfileCheck(999, 1090, 1000, true)
            || ScopeSettings.NeedsProfileCheck(1006, 1090, 0, false)
            || !ScopeSettings.NeedsProfileCheck(1090, 1090, 0, false))
            throw new Exception("Isolation recheck or idle throttle");
        Console.WriteLine("Temporary stop and isolation recheck tests passed");
    }

    private static void TestProfileLabels()
    {
        var first = new ImeId(Guid.NewGuid(), Guid.NewGuid(), 0x804);
        var second = first with { Class = Guid.NewGuid() };
        var third = first with { Language = 0x409 };
        ImeId[] selected = [first, second, third];
        int errors = 0, calls = 0;
        string Describe(ImeId id)
        {
            calls++;
            if (id == second) throw new InvalidOperationException("Unavailable");
            return "示例输入法";
        }

        var initial = ProfileLabels.Build(third, "", selected, Describe, _ => errors++);
        if (errors != 1 || calls != 3 || initial.Selected[1].Name.Length == 0
            || !initial.Selected.Select(item => item.Id).SequenceEqual(selected)
            || initial.Selected.Select(item => item.Name).Distinct().Count() != 3
            || initial.Current != initial.Selected[2])
            throw new Exception("Name lookup failure or duplicate label");

        var refreshed = ProfileLabels.Build(default, "查询失败", selected,
            id => id == first ? "新名称" : id == second ? "已恢复" : "  ", _ => errors++);
        if (refreshed.Current.Id.Valid || refreshed.Current.Name != "查询失败"
            || refreshed.Selected[0].Name != "新名称" || refreshed.Selected[1].Name != "已恢复"
            || string.IsNullOrWhiteSpace(refreshed.Selected[2].Name)
            || refreshed.Selected[0].RemoveButton != initial.Selected[0].RemoveButton)
            throw new Exception("Manual refresh or stable removal identity");

        var duplicate = ProfileLabels.Build(third, "", [first], _ => "同名", _ => errors++);
        if (duplicate.Current.Name == duplicate.Selected[0].Name
            || duplicate.Current.Name == "同名" || duplicate.Selected[0].Name == "同名")
            throw new Exception("Unlisted current profile shares a name");
        Console.WriteLine("Profile label fallback, refresh and identity tests passed");
    }

    internal static void Run()
    {
        TestProfileLabels();
        TestScope();
        TestActivationAndRecheck();
        var ime = new FakeIme();
        var link = new WindowImeAssociation(ime);
        if (link.Detach(1) != DetachResult.MissingContext) throw new Exception("Missing context");
        ime.Handle = 11;
        if (link.Detach(1) != DetachResult.Detached || !link.StillDetached()) throw new Exception("Detach");
        ime.Handle = 22;
        if (link.StillDetached() || link.Window != 0 || ime.Handle != 22) throw new Exception("Replacement");
        if (link.Detach(1) != DetachResult.Detached) throw new Exception("Re-isolate");
        ime.Thread = 2;
        if (link.Restore(3) || ime.Writes != 2) throw new Exception("Wrong thread");
        ime.Thread = 1;
        ime.Failures = 2;
        if (!link.Restore(3) || ime.Writes != 5 || ime.Handle != 22) throw new Exception("Retry");
        link.Detach(1);
        ime.Failures = 4;
        if (link.Restore(3) || ime.Failures != 1 || link.Window != 1) throw new Exception("Bounded retry");
        ime.Handle = 33;
        if (!link.Restore() || ime.Handle != 33) throw new Exception("Leave replacement intact");

        bool focus = true;
        bool CanCancel() => focus;
        if (!NativeIme.ShouldCancel(2, CanCancel)) throw new Exception("Cancel");
        focus = false;
        if (NativeIme.ShouldCancel(2, CanCancel) || NativeIme.ShouldCancel(2, null)
            || NativeIme.ShouldCancel(0, () => throw new Exception("Unexpected check")))
            throw new Exception("Focus changed");

        var timing = new FrameTiming(1, 5);
        var start = Stopwatch.GetTimestamp() + 6 * Stopwatch.Frequency;
        timing.AddFrame(start, 1, false);
        timing.AddFrame(start + Stopwatch.Frequency, 2, true);
        timing.AddFrame(start + 4 * Stopwatch.Frequency, 3, false);
        if (timing.Summarize() is not { Count: 2, Active: 1 }) throw new Exception("Active ratio");
        Console.WriteLine("IME association, cancellation and timing tests passed");
    }
}
