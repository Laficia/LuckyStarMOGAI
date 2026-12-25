// LuckyStarMOGAI Runtime Rules, 2026-12-25. AGPL-3.0-or-later.
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace LuckyStar;

public enum VersionGateState
{
    Unknown,
    UpToDate,
    Outdated
}

public sealed record VersionGateStatus(
    VersionGateState State,
    string CurrentVersion,
    string? LatestVersion,
    long LastCheckedUnix,
    string? Error)
{
    public bool IsOutdated => State == VersionGateState.Outdated;
}

public static class VersionGateRules
{
    public const string PluginInternalName = "LuckyStarMOGAI";
    public const string FeedUrl = "https://raw.githubusercontent.com/Laficia/DalamudPlugins/main/pluginmaster.json";
    public const long AutoCheckIntervalSeconds = 1800;
    public const long FailureRetrySeconds = 300;
    public const long ManualCheckCooldownSeconds = 30;

    public static bool TryParseVersion(string? raw, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var text = raw.Trim();
        if (text.StartsWith('v') || text.StartsWith('V'))
            text = text[1..];
        if (!Version.TryParse(text, out var parsed) || parsed == null) return false;
        // Normalize 2/3-part versions to 4-part so 1.0 == 1.0.0.0 comparisons stay consistent.
        version = new Version(
            Math.Max(0, parsed.Major),
            Math.Max(0, parsed.Minor),
            Math.Max(0, parsed.Build),
            Math.Max(0, parsed.Revision));
        return true;
    }

    public static bool IsOutdated(Version current, Version latest) => latest > current;

    public static string? ExtractPluginVersion(JsonElement root, string internalName = PluginInternalName)
    {
        if (root.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in root.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            if (!item.TryGetProperty("InternalName", out var nameProp) || nameProp.ValueKind != JsonValueKind.String)
                continue;
            if (!string.Equals(nameProp.GetString(), internalName, StringComparison.Ordinal))
                continue;
            if (item.TryGetProperty("AssemblyVersion", out var verProp) && verProp.ValueKind == JsonValueKind.String)
                return verProp.GetString()?.Trim();
            return null;
        }
        return null;
    }

    public static VersionGateStatus Evaluate(
        Version current,
        Version? knownLatest,
        long lastCheckedUnix,
        string? error = null)
    {
        if (knownLatest != null)
        {
            var state = IsOutdated(current, knownLatest) ? VersionGateState.Outdated : VersionGateState.UpToDate;
            return new VersionGateStatus(state, current.ToString(), knownLatest.ToString(), lastCheckedUnix, error);
        }
        return new VersionGateStatus(VersionGateState.Unknown, current.ToString(), null, lastCheckedUnix, error);
    }
}

public static class SonarRequirementRules
{
    public const string OfficialRepoUrl = "https://raw.githubusercontent.com/FFXIV-Sonar/SonarRepo/main/pluginmaster.json";

    public static readonly string[] KnownInternalNames =
    [
        "SonarPlugin",
        "SonarPlugin-preview",
        "SonarPlugin-cn",
        "Sonar"
    ];

    public static bool MatchesSonarPlugin(string? internalName)
    {
        if (string.IsNullOrWhiteSpace(internalName)) return false;
        var trimmed = internalName.Trim();
        for (var i = 0; i < KnownInternalNames.Length; i++)
        {
            if (string.Equals(trimmed, KnownInternalNames[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static bool IsSonarLoaded(IEnumerable<(string InternalName, bool IsLoaded)> plugins, out string? loadedName)
    {
        foreach (var (internalName, isLoaded) in plugins)
        {
            if (isLoaded && MatchesSonarPlugin(internalName))
            {
                loadedName = internalName;
                return true;
            }
        }
        loadedName = null;
        return false;
    }
}
