using System.Linq;

namespace Astrolabe.Spyglass;

/// <summary>A bounded source list, without treating index weights as runtime probabilities.</summary>
static class SourceSummary
{
    public static string Format(Entry? entry)
    {
        if (entry == null || entry.Sources.Count == 0) return "No acquisition sources recorded in the data.";
        string text = string.Join("\n", entry.Sources.Take(6).Select(r => $"• {r.Name} — {Lookup.Kind(r)}"));
        if (entry.Sources.Count > 6) text += $"\n+{entry.Sources.Count - 6} more sources in Spyglass";
        return text;
    }
}
