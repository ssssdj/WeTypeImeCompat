using System;
using System.Runtime.InteropServices;

namespace WeTypeImeCompat;

internal enum ProfileKind { Unknown, WeType, Other, Keyboard }

internal readonly record struct ImeId(Guid Class, Guid Profile, ushort Language)
{
    internal bool Valid => Class != Guid.Empty && Profile != Guid.Empty;
    internal string Key => $"{Class:D}:{Profile:D}:{Language:X4}";

    internal static bool TryParse(string? key, out ImeId id)
    {
        id = default;
        var parts = key?.Split(':');
        if (parts?.Length != 3 || !Guid.TryParse(parts[0], out var cls)
            || !Guid.TryParse(parts[1], out var profile)
            || !ushort.TryParse(parts[2], System.Globalization.NumberStyles.HexNumber, null, out var lang))
            return false;
        id = new(cls, profile, lang);
        return id.Valid;
    }
}

internal sealed unsafe class ProfileReader : IDisposable
{
    private static readonly Guid WeTypeClass = new("86598FB9-66A2-463E-B9C2-AEB906D477AD");
    private static readonly Guid WeTypeProfile = new("607FDF85-FCC8-4DBD-A365-41296F980C9C");
    private static readonly Guid KeyboardCategory = new("34745C63-B2F0-4784-8B67-5E12C8701A31");
    private static readonly Guid ProfileManagerInterface = new("71C6E74C-0F28-11D8-A82A-00065B84435C");
    private nint manager;

    internal ProfileKind Read() => Read(out _);

    internal ProfileKind Read(out ImeId id)
    {
        id = default;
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
        if (active.Type == 2)
            return ProfileKind.Keyboard;
        if (active.Type != 1)
            return ProfileKind.Unknown;
        id = new(active.Class, active.Profile, active.Language);
        if (!id.Valid)
            return ProfileKind.Unknown;
        return IsWeType(id) ? ProfileKind.WeType : ProfileKind.Other;
    }

    internal static bool IsWeType(ImeId id) => id.Class == WeTypeClass && id.Profile == WeTypeProfile;

    internal static string Describe(ImeId id)
    {
        if (!id.Valid) return "未识别";
        if (IsWeType(id)) return "微信输入法";
        var fallback = $"输入法 {id.Profile.ToString("N")[..8]}";
        if (TF_CreateInputProcessorProfiles(out var profiles) < 0 || profiles == 0)
            return fallback;
        nint text = 0;
        try
        {
            // ITfInputProcessorProfiles::GetLanguageProfileDescription (msctf.h).
            var describe = (delegate* unmanaged[Stdcall]<nint, Guid*, ushort, Guid*, nint*, int>)(*(nint**)profiles)[12];
            var cls = id.Class;
            var profile = id.Profile;
            if (describe(profiles, &cls, id.Language, &profile, &text) != 0 || text == 0)
                return fallback;
            var name = Marshal.PtrToStringBSTR(text);
            return string.IsNullOrWhiteSpace(name) ? fallback : name;
        }
        finally
        {
            if (text != 0) Marshal.FreeBSTR(text);
            Marshal.Release(profiles);
        }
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

internal interface IWindowIme
{
    uint Owner(nint window, out uint process);
    uint CurrentThread();
    nint Context(nint window);
    bool Associate(nint window, nint context);
}

internal sealed class WindowsIme : IWindowIme
{
    public uint Owner(nint window, out uint process) => NativeIme.GetWindowThreadProcessId(window, out process);
    public uint CurrentThread() => NativeIme.GetCurrentThreadId();
    public nint Context(nint window) => NativeIme.Context(window);
    public bool Associate(nint window, nint context) => NativeIme.ImmAssociateContextEx(window, context, 0);
}

internal sealed class WindowImeAssociation(IWindowIme ime)
{
    internal nint Window { get; private set; }
    private nint original;
    private uint owner;

    internal DetachResult Detach(nint window)
    {
        var thread = ime.Owner(window, out var process);
        if (Window != 0 || thread == 0 || thread != ime.CurrentThread()
            || process != (uint)Environment.ProcessId)
            return DetachResult.Failed;

        var context = ime.Context(window);
        if (context == 0)
            return DetachResult.MissingContext;
        if (!ime.Associate(window, 0))
            return DetachResult.Failed;

        // Keep the original as soon as Windows reports a change, even if verification fails.
        Window = window;
        original = context;
        owner = thread;
        return ime.Context(window) == 0 ? DetachResult.Detached : DetachResult.Failed;
    }

    // A replacement belongs to the game. Never restore our stale handle over it.
    internal bool StillDetached()
    {
        if (Window == 0)
            return false;
        if (ime.Context(Window) == 0)
            return true;
        Forget();
        return false;
    }

    private void Forget()
    {
        Window = original = 0;
        owner = 0;
    }

    internal bool Restore(int attempts = 1)
    {
        for (var i = 0; i < attempts; i++)
            if (TryRestore())
                return true;
        return false;
    }

    private bool TryRestore()
    {
        if (Window == 0)
            return true;

        var thread = ime.Owner(Window, out var process);
        if (thread == owner && process == (uint)Environment.ProcessId)
        {
            if (thread != ime.CurrentThread())
                return false;

            // Leave any association the game has already restored or replaced in place.
            if (ime.Context(Window) == 0
                && (!ime.Associate(Window, original) || ime.Context(Window) != original))
                return false;
        }

        Forget();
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

    internal static bool ShouldCancel(int bytes, Func<bool>? canCancel) =>
        bytes > 0 && canCancel != null && canCancel();

    // A zero-size query returns the size only. Never allocate a buffer for user input.
    internal static int ReadComposition(nint window, Func<bool>? canCancel, out bool? cancelled)
    {
        cancelled = null;
        var context = ImmGetContext(window);
        if (context == 0)
            return -1;
        try
        {
            var bytes = ImmGetCompositionStringW(context, CompositionString, 0, 0);
            if (ShouldCancel(bytes, canCancel))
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
