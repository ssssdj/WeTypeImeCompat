using System;
using System.Runtime.InteropServices;

namespace WeTypeImeCompat;

internal enum ProfileKind { Unknown, WeType, Other }

internal sealed unsafe class ProfileReader : IDisposable
{
    private static readonly Guid WeTypeClass = new("86598FB9-66A2-463E-B9C2-AEB906D477AD");
    private static readonly Guid WeTypeProfile = new("607FDF85-FCC8-4DBD-A365-41296F980C9C");
    private static readonly Guid KeyboardCategory = new("34745C63-B2F0-4784-8B67-5E12C8701A31");
    private static readonly Guid ProfileManagerInterface = new("71C6E74C-0F28-11D8-A82A-00065B84435C");
    private nint manager;

    internal ProfileKind Read()
    {
        if (manager == 0)
        {
            if (TF_CreateInputProcessorProfiles(out var profiles) < 0 || profiles == 0)
                return ProfileKind.Unknown;
            try
            {
                var iid = ProfileManagerInterface;
                if (Marshal.QueryInterface(profiles, in iid, out manager) < 0)
                    return ProfileKind.Unknown;
            }
            finally { Marshal.Release(profiles); }
        }

        // IUnknown occupies slots 0–2. GetActiveProfile is the eighth manager method.
        var vtable = *(nint**)manager;
        var getActiveProfile = (delegate* unmanaged[Stdcall]<nint, Guid*, InputProfile*, int>)vtable[10];
        var category = KeyboardCategory;
        InputProfile active = default;
        if (getActiveProfile(manager, &category, &active) != 0)
            return ProfileKind.Unknown;
        return active.Class == WeTypeClass && active.Profile == WeTypeProfile
            ? ProfileKind.WeType : ProfileKind.Other;
    }

    public void Dispose()
    {
        if (manager != 0)
            Marshal.Release(manager);
        manager = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InputProfile
    {
        internal uint Type;
        internal ushort Language;
        internal Guid Class, Profile, Category;
        internal nint SubstituteLayout;
        internal uint Capabilities;
        internal nint Layout;
        internal uint Flags;
    }

    [DllImport("msctf.dll", ExactSpelling = true)]
    private static extern int TF_CreateInputProcessorProfiles(out nint profiles);
}

internal enum DetachResult { Detached, MissingContext, Failed }

internal sealed class WindowImeAssociation
{
    internal nint Window { get; private set; }
    private nint original;
    private uint owner;

    internal DetachResult Detach(nint window)
    {
        var thread = NativeIme.GetWindowThreadProcessId(window, out var process);
        if (Window != 0 || thread == 0 || thread != NativeIme.GetCurrentThreadId()
            || process != (uint)Environment.ProcessId)
            return DetachResult.Failed;

        var context = NativeIme.Context(window);
        if (context == 0)
            return DetachResult.MissingContext;
        if (!NativeIme.ImmAssociateContextEx(window, 0, 0))
            return DetachResult.Failed;

        // Keep the original as soon as Windows reports a change, even if verification fails.
        Window = window;
        original = context;
        owner = thread;
        return NativeIme.Context(window) == 0 ? DetachResult.Detached : DetachResult.Failed;
    }

    internal bool Restore()
    {
        if (Window == 0)
            return true;

        var thread = NativeIme.GetWindowThreadProcessId(Window, out var process);
        if (thread == owner && process == (uint)Environment.ProcessId)
        {
            if (thread != NativeIme.GetCurrentThreadId())
                return false;

            // Leave any association the game has already restored or replaced in place.
            if (NativeIme.Context(Window) == 0
                && (!NativeIme.ImmAssociateContextEx(Window, original, 0) || NativeIme.Context(Window) != original))
                return false;
        }

        Window = original = 0;
        owner = 0;
        return true;
    }
}

internal static class NativeIme
{
    private const uint CompositionString = 0x0008;
    private const uint NotifyComposition = 0x0015;
    private const uint CancelComposition = 0x0004;

    internal static nint Context(nint window)
    {
        var context = ImmGetContext(window);
        if (context != 0)
            ImmReleaseContext(window, context);
        return context;
    }

    // A zero-size query returns the size only. Never allocate a buffer for user input.
    internal static int ReadComposition(nint window, bool cancel, out bool cancelled)
    {
        cancelled = false;
        var context = ImmGetContext(window);
        if (context == 0)
            return -1;
        try
        {
            var bytes = ImmGetCompositionStringW(context, CompositionString, 0, 0);
            if (cancel && bytes > 0)
                cancelled = ImmNotifyIME(context, NotifyComposition, CancelComposition, 0);
            return bytes;
        }
        finally { ImmReleaseContext(window, context); }
    }

    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern nint GetFocus();
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetClassName(nint window, System.Text.StringBuilder name, int size);
    [DllImport("kernel32.dll")] internal static extern uint GetCurrentThreadId();
    [DllImport("imm32.dll")] internal static extern bool ImmAssociateContextEx(nint window, nint context, uint flags);
    [DllImport("imm32.dll")] private static extern nint ImmGetContext(nint window);
    [DllImport("imm32.dll")] private static extern bool ImmReleaseContext(nint window, nint context);
    [DllImport("imm32.dll")] private static extern int ImmGetCompositionStringW(nint context, uint index, nint buffer, uint length);
    [DllImport("imm32.dll")] private static extern bool ImmNotifyIME(nint context, uint action, uint index, uint value);
}
