using System;
using System.Linq;
using Dalamud.Configuration;

namespace WeTypeImeCompat;

internal enum ImeMode { Isolate, Cancel }

// A runtime stop suspends processing without changing the user's saved switch.
internal readonly record struct ImeActivation(bool Requested, bool Suspended = false)
{
    internal bool Enabled => Requested && !Suspended;
    internal ImeActivation Apply(bool? request) => request.HasValue ? new(request.Value) : this;
    internal ImeActivation Stop() => this with { Suspended = true };
}

internal enum ImeScope { WeType, Selected, All }

internal sealed record ScopeSettings(ImeScope Scope, ImeId[] Selected)
{
    internal static ScopeSettings Load(PluginConfiguration? config)
    {
        var scope = config?.Scope switch
        {
            "selected" => ImeScope.Selected,
            "all" => ImeScope.All,
            _ => ImeScope.WeType,
        };
        var selected = (config?.SelectedProfiles ?? [])
            .Select(key => ImeId.TryParse(key, out var id) ? id : default)
            .Where(id => id.Valid).Distinct().ToArray();
        return new(scope, selected);
    }

    // Never re-detach a newly associated context based only on a cached allow decision.
    internal static bool NeedsProfileCheck(long now, long nextProfile, long nextIsolationCheck, bool allowed)
        => now >= nextProfile || (allowed && now >= nextIsolationCheck);

    internal bool Allows(ImeMode mode, ImeId id)
    {
        if (!id.Valid) return false;
        if (mode == ImeMode.Cancel) return ProfileReader.IsWeType(id);
        return Scope switch
        {
            ImeScope.All => true,
            ImeScope.Selected => Array.IndexOf(Selected, id) >= 0,
            _ => ProfileReader.IsWeType(id),
        };
    }
}

public sealed class PluginConfiguration : IPluginConfiguration
{
    public int Version { get; set; } = 2;
    public string Mode { get; set; } = "isolate";
    public bool Enabled { get; set; } = true;

    public string Scope { get; set; } = "wetype";
    public string[] SelectedProfiles { get; set; } = [];

    internal static (ImeMode Mode, bool Enabled) Read(PluginConfiguration? configuration)
    {
        var mode = configuration?.Mode?.Trim().ToLowerInvariant();
        return (mode == "cancel" ? ImeMode.Cancel : ImeMode.Isolate,
            (configuration?.Enabled ?? true) && mode is not ("off" or "observe"));
    }

    internal static PluginConfiguration Create(ImeMode mode, bool enabled, ScopeSettings settings) => new()
    {
        Mode = mode == ImeMode.Isolate ? "isolate" : "cancel",
        Enabled = enabled,
        Scope = settings.Scope switch
        {
            ImeScope.Selected => "selected",
            ImeScope.All => "all",
            _ => "wetype",
        },
        SelectedProfiles = settings.Selected.Select(id => id.Key).ToArray(),
    };
}
