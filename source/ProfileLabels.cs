using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace WeTypeImeCompat;

internal sealed record ProfileLabel(ImeId Id, string Name)
{
    internal string RemoveButton { get; } = $"移除##ime{Id.Key}";
}

internal sealed record ProfileLabels(ProfileLabel Current, ProfileLabel[] Selected)
{
    internal static readonly ProfileLabels Empty = new(new(default, "未识别"), []);

    // Resolve each identity once per refresh, including when the current profile is also selected.
    internal static ProfileLabels Build(ImeId current, string unavailable, ImeId[] selected,
        Func<ImeId, string> describe, Action<Exception> report)
    {
        var labels = selected.Append(current).Where(id => id.Valid).Distinct()
            .ToDictionary(id => id, id => Resolve(id, describe, report));
        var duplicates = labels.GroupBy(pair => pair.Value, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).ToArray();
        foreach (var group in duplicates)
        {
            foreach (var pair in group)
                labels[pair.Key] = $"{pair.Value} [{ShortId(pair.Key)}]";
        }

        ProfileLabel Label(ImeId id) => new(id, id.Valid ? labels[id] : unavailable);
        return new(Label(current), selected.Select(Label).ToArray());
    }

    internal static string Resolve(ImeId id, Func<ImeId, string> describe, Action<Exception> report)
    {
        if (!id.Valid) return "未识别";
        try
        {
            var name = describe(id)?.Trim();
            if (!string.IsNullOrEmpty(name)) return name;
        }
        catch (Exception ex)
        {
            report(ex);
        }
        return $"输入法 [{ShortId(id)}]";
    }

    // Display only. Matching and removal always use the complete identity.
    private static string ShortId(ImeId id) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id.Key)), 0, 4);
}
