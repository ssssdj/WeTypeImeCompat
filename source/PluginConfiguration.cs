using Dalamud.Configuration;

namespace WeTypeImeCompat;

internal enum ImeMode { Isolate, Cancel }

public sealed class PluginConfiguration : IPluginConfiguration
{
    public int Version { get; set; } = 2;
    public string Mode { get; set; } = "isolate";
    public bool Enabled { get; set; } = true;

    internal static (ImeMode Mode, bool Enabled) Read(PluginConfiguration? configuration)
    {
        var mode = configuration?.Mode?.Trim().ToLowerInvariant();
        return (mode == "cancel" ? ImeMode.Cancel : ImeMode.Isolate,
            (configuration?.Enabled ?? true) && mode is not ("off" or "observe"));
    }

    internal static PluginConfiguration Create(ImeMode mode, bool enabled) => new()
    {
        Mode = mode == ImeMode.Isolate ? "isolate" : "cancel",
        Enabled = enabled,
    };
}
