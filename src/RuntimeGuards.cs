// LuckyStarMOGAI Runtime Guards (Version Check & Sonar Requirement), 2026-12-25. AGPL-3.0-or-later.
using Dalamud.Plugin;
using ECommons.DalamudServices;
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LuckyStar;

public sealed class VersionGateClient : IDisposable
{
    private const int MaxResponseBytes = 2 * 1024 * 1024;
    private static readonly JsonSerializerOptions CacheJsonOptions = new() { WriteIndented = false };

    private sealed class PersistedState
    {
        public string? KnownLatestVersion { get; set; }
        public long LastCheckedUnix { get; set; }
    }

    private readonly string cachePath;
    private readonly Version currentVersion;
    private readonly HttpClient http;
    private readonly CancellationTokenSource cts = new();
    private readonly object sync = new();

    private Task? activeTask;
    private Version? knownLatest;
    private long lastCheckedUnix;
    private long nextAllowedCheckUnix;
    private long nextAutoCheckUnix;
    private bool isChecking;
    private string? lastError;
    private VersionGateStatus status;

    public VersionGateClient(string configDirectory)
    {
        cachePath = Path.Combine(configDirectory, "version-state.json");
        var asmVersion = typeof(VersionGateClient).Assembly.GetName().Version;
        currentVersion = asmVersion != null
            ? new Version(Math.Max(0, asmVersion.Major), Math.Max(0, asmVersion.Minor), Math.Max(0, asmVersion.Build), Math.Max(0, asmVersion.Revision))
            : new Version(0, 0, 0, 23);

        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(FarmGateClient.BuildUserAgent(currentVersion.ToString()));
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json");

        LoadCache();
        status = VersionGateRules.Evaluate(currentVersion, knownLatest, lastCheckedUnix, lastError);
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (knownLatest != null && !status.IsOutdated && lastCheckedUnix > 0 &&
            nowUnix >= lastCheckedUnix && nowUnix - lastCheckedUnix < VersionGateRules.AutoCheckIntervalSeconds)
        {
            nextAutoCheckUnix = lastCheckedUnix + VersionGateRules.AutoCheckIntervalSeconds;
        }
        else
        {
            // Kick off one background check on plugin load without delaying startup.
            TryTriggerCheck(manual: false);
        }
    }

    public void Dispose()
    {
        try { cts.Cancel(); }
        catch { }
        Task? pending;
        lock (sync) pending = activeTask;
        if (pending != null)
        {
            try { pending.Wait(1500); }
            catch { }
        }
        http.Dispose();
        cts.Dispose();
    }

    public VersionGateStatus Status
    {
        get { lock (sync) return status; }
    }

    public bool IsOutdated
    {
        get { lock (sync) return status.IsOutdated; }
    }

    public bool IsChecking
    {
        get { lock (sync) return isChecking; }
    }

    public long RemainingManualCooldownSeconds(long nowUnix)
    {
        lock (sync)
        {
            return nowUnix < nextAllowedCheckUnix ? nextAllowedCheckUnix - nowUnix : 0;
        }
    }

    public void TickAutoCheck()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        lock (sync)
        {
            if (isChecking || now < nextAutoCheckUnix) return;
        }
        TryTriggerCheck(manual: false);
    }

    public bool TryTriggerCheck(bool manual)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        lock (sync)
        {
            if (isChecking) return false;
            if (manual && now < nextAllowedCheckUnix) return false;
            if (!manual && now < nextAutoCheckUnix) return false;
            isChecking = true;
            nextAllowedCheckUnix = now + VersionGateRules.ManualCheckCooldownSeconds;
            if (!manual) nextAutoCheckUnix = now + VersionGateRules.FailureRetrySeconds;
            else nextAutoCheckUnix = Math.Max(nextAutoCheckUnix, now + VersionGateRules.FailureRetrySeconds);
            activeTask = Task.Run(() => CheckAsync(cts.Token));
        }

        return true;
    }

    private async Task CheckAsync(CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, VersionGateRules.FeedUrl);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                CommitFailure($"版本检查失败（HTTP {(int)resp.StatusCode}）");
                return;
            }
            if (resp.Content.Headers.ContentLength is > MaxResponseBytes)
            {
                CommitFailure("订阅清单超出安全大小限制");
                return;
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var ms = new MemoryStream(16384);
            var buffer = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                if (ms.Length + read > MaxResponseBytes)
                {
                    CommitFailure("订阅清单超出安全大小限制");
                    return;
                }
                ms.Write(buffer, 0, read);
            }

            using var doc = JsonDocument.Parse(new ReadOnlyMemory<byte>(ms.GetBuffer(), 0, (int)ms.Length));
            var rawLatest = VersionGateRules.ExtractPluginVersion(doc.RootElement);
            if (!VersionGateRules.TryParseVersion(rawLatest, out var latest))
            {
                CommitFailure("主订阅库中未找到 LuckyStarMOGAI 有效版本号");
                return;
            }

            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            lock (sync)
            {
                knownLatest = latest;
                lastCheckedUnix = now;
                lastError = null;
                isChecking = false;
                nextAutoCheckUnix = now + VersionGateRules.AutoCheckIntervalSeconds;
                status = VersionGateRules.Evaluate(currentVersion, knownLatest, lastCheckedUnix, null);
            }
            SaveCache(latest.ToString(), now);
        }
        catch (OperationCanceledException)
        {
            lock (sync) isChecking = false;
        }
        catch (ObjectDisposedException)
        {
            lock (sync) isChecking = false;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI 版本检查异常");
            CommitFailure($"版本检查失败：{ex.Message}");
        }
    }

    private void CommitFailure(string error)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        lock (sync)
        {
            isChecking = false;
            lastError = error;
            nextAutoCheckUnix = now + VersionGateRules.FailureRetrySeconds;
            status = VersionGateRules.Evaluate(currentVersion, knownLatest, lastCheckedUnix, lastError);
        }
    }

    private void LoadCache()
    {
        try
        {
            if (!File.Exists(cachePath)) return;
            var json = File.ReadAllText(cachePath, Encoding.UTF8);
            var persisted = JsonSerializer.Deserialize<PersistedState>(json);
            if (persisted == null) return;
            if (VersionGateRules.TryParseVersion(persisted.KnownLatestVersion, out var parsed))
            {
                // Ignore stale cache entries from older versions after the user upgrades.
                if (parsed <= currentVersion) return;
                knownLatest = parsed;
                lastCheckedUnix = persisted.LastCheckedUnix;
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI 读取版本状态缓存失败，已忽略");
        }
    }

    private void SaveCache(string latestVersion, long checkedAtUnix)
    {
        try
        {
            var dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = cachePath + ".tmp";
            var json = JsonSerializer.Serialize(new PersistedState
            {
                KnownLatestVersion = latestVersion,
                LastCheckedUnix = checkedAtUnix
            }, CacheJsonOptions);
            File.WriteAllText(tmp, json, Encoding.UTF8);
            File.Move(tmp, cachePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI 写入版本状态缓存失败");
        }
    }
}

public sealed class SonarGuard : IDisposable
{
    private sealed record Snapshot(bool IsLoaded, string? LoadedName);

    private Snapshot state = new(false, null);

    public SonarGuard()
    {
        Svc.PluginInterface.ActivePluginsChanged += OnActivePluginsChanged;
        Refresh();
    }

    public void Dispose()
    {
        Svc.PluginInterface.ActivePluginsChanged -= OnActivePluginsChanged;
    }

    public bool IsLoaded => Volatile.Read(ref state).IsLoaded;
    public string? LoadedName => Volatile.Read(ref state).LoadedName;

    public void Refresh()
    {
        try
        {
            var plugins = Svc.PluginInterface.InstalledPlugins;
            string? found = null;
            foreach (var p in plugins)
            {
                if (p.IsLoaded && SonarRequirementRules.MatchesSonarPlugin(p.InternalName))
                {
                    found = p.InternalName;
                    break;
                }
            }
            Volatile.Write(ref state, new Snapshot(found != null, found));
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI 检查 Sonar 状态失败");
        }
    }

    private void OnActivePluginsChanged(IActivePluginsChangedEventArgs _) => Refresh();
}
