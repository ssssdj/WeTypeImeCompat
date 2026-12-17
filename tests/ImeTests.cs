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

    internal static void Run()
    {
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
