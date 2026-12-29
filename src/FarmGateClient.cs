// LuckyStarMOGAI, 2026-12-20. AGPL-3.0-or-later.
using ECommons.DalamudServices;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LuckyStar;

/// <summary>
/// Manual-only, low-impact gate tracker:
/// Primary: public BearToolkit single-request batch query for the active DC (5-8 worlds) or All-DCs (28 worlds),
///          reusing one anonymous CSRF session.
/// Secondary fallback: public Garland Nest (single ~30KB gzip payload without spawn_scan), only when Bear fails.
/// Zero background polling, 5-minute manual refresh cooldown, 25-minute cache TTL, zero traffic to third-party proxy servers.
/// </summary>
public sealed class FarmGateClient : IDisposable
{
    public const string RepoUrl = "https://github.com/Laficia/LuckyStarMOGAI";
    private const string BearHomeUrl = "https://tracker.beartoolkit.com/";
    private const string BearApiUrl = "https://tracker.beartoolkit.com/api/lastDeathTimers";
    private const string NestUrl = "https://nest.garlandtools.cn/api/hunts/timers?tracker=1&all_worlds=1";
    private const int MaxResponseBytes = 4 * 1024 * 1024;

    private static readonly JsonSerializerOptions CacheJsonOptions = new() { WriteIndented = false };

    private readonly string cachePath;
    private readonly FarmGatePolicy policy = new();
    private readonly CookieContainer cookies = new();
    private readonly HttpClient http;
    private readonly CancellationTokenSource cts = new();
    private readonly object sync = new();

    private Task? activeTask;
    private FarmGateCacheData? cache;
    private int cacheVersion;
    private string? cachedBearCsrf;
    private bool isRefreshing;
    private string statusMessage = $"尚未刷新，请点击右上角「刷新」拉取全四大区 28 服进闸数据（优先熊站，手动冷却 {FarmGatePolicy.MinCooldownMinutes} 分钟，缓存 {FarmGatePolicy.CacheTtlMinutes} 分钟）";
    private bool lastError;
    private bool hasCacheNotice;

    public static string BuildUserAgent(string? fallbackVersion = null)
    {
        var version = typeof(FarmGateClient).Assembly.GetName().Version?.ToString() ?? fallbackVersion ?? "0.0.0.23";
        return $"LuckyStarMOGAI/{version} (+{RepoUrl})";
    }

    public FarmGateClient(string configDirectory)
    {
        cachePath = Path.Combine(configDirectory, "gate-cache.json");
        var handler = new HttpClientHandler
        {
            CookieContainer = cookies,
            UseCookies = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(BuildUserAgent());
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        LoadDiskCache();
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

    public FarmGateCacheData? Snapshot
    {
        get { lock (sync) return cache; }
    }

    public int CacheVersion
    {
        get { lock (sync) return Volatile.Read(ref cacheVersion); }
    }

    public bool IsRefreshing
    {
        get { lock (sync) return isRefreshing; }
    }

    public string StatusMessage
    {
        get { lock (sync) return statusMessage; }
    }

    public bool HasError
    {
        get { lock (sync) return lastError; }
    }

    public bool HasCacheNotice
    {
        get { lock (sync) return hasCacheNotice; }
    }

    public long RemainingCooldownSeconds(long nowUnix)
    {
        lock (sync)
        {
            return policy.CanRefresh(nowUnix, out var wait) ? 0 : wait;
        }
    }

    public long RemainingCacheSeconds(long nowUnix)
    {
        lock (sync)
        {
            return cache != null && policy.IsCacheFresh(nowUnix, out var remain) ? remain : 0;
        }
    }

    public bool TryRefreshScope(string dcScope, out string feedback)
    {
        var scopeLabel = string.IsNullOrWhiteSpace(dcScope) ? FarmGateSpecs.AllDcScope : dcScope.Trim();
        var worlds = FarmGateSpecs.WorldNamesInScope(scopeLabel);
        return TryRefreshWorlds(scopeLabel, worlds, out feedback);
    }

    public bool TryRefreshWorlds(string scopeLabel, IReadOnlyList<string> targetWorlds, out string feedback)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var worlds = targetWorlds.Where(w => !string.IsNullOrWhiteSpace(w)).Distinct(StringComparer.Ordinal).ToArray();
        lock (sync)
        {
            if (isRefreshing)
            {
                feedback = "正在刷新进闸数据，请稍候";
                return false;
            }
            if (!policy.CanRefresh(now, out var wait))
            {
                feedback = $"手动刷新冷却中，请 {FarmGateEvaluator.FormatDuration(wait)} 后再试";
                return false;
            }
            if (cache != null && policy.IsCacheFresh(now, out var cacheRemain))
            {
                feedback = $"缓存仍在 {FarmGatePolicy.CacheTtlMinutes} 分钟有效期内（剩余 {FarmGateEvaluator.FormatDuration(cacheRemain)}），未发起网络请求";
                hasCacheNotice = true;
                lastError = false;
                statusMessage = feedback;
                return false;
            }
            isRefreshing = true;
            lastError = false;
            hasCacheNotice = false;
            statusMessage = worlds.Length > 0
                ? $"正在从熊站公开源单次拉取「{scopeLabel}」（{worlds.Length} 服 · 仅保留 7 只农怪 S 怪）..."
                : "正在从备用雀巢公开源拉取全服农怪 S 怪进闸数据...";
            policy.RecordAttempt(now);
            activeTask = Task.Run(() => RefreshAsync(scopeLabel, worlds, cts.Token));
        }

        feedback = "已开始刷新";
        return true;
    }

    private async Task RefreshAsync(string scopeLabel, string[] targetWorlds, CancellationToken ct)
    {
        long? retryAfter = null;
        string? bearError = null;
        try
        {
            // 1) Primary: Public BearToolkit single batch POST for the requested DC or All-DCs.
            if (targetWorlds.Length > 0)
            {
                var (bearDoc, err, bearRetry) = await FetchBearWorldsJsonAsync(targetWorlds, ct).ConfigureAwait(false);
                if (bearDoc != null)
                {
                    using (bearDoc)
                    {
                        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        FarmGateCacheData? existing;
                        lock (sync) existing = cache;
                        var parsed = FarmGateParser.ParseBear(bearDoc.RootElement, targetWorlds, now, existing);
                        var matchedWorlds = targetWorlds.Count(w => parsed.Mobs.Values.Any(byW => byW.ContainsKey(w)));
                        if (matchedWorlds > 0)
                        {
                            CommitSuccess(parsed, now, $"熊站直连已同步「{scopeLabel}」（命中 {matchedWorlds}/{targetWorlds.Length} 服 · 仅保留 7 只农怪 S 怪）");
                            return;
                        }
                        bearError = "熊站响应中未包含目标服务器记录";
                    }
                }
                else
                {
                    bearError = err;
                    retryAfter = bearRetry;
                }
            }
            else
            {
                bearError = "未指定服务器范围";
            }

            // 2) Secondary fallback: Public Garland Nest (only if Bear failed and was not rate-limited).
            if (retryAfter == null)
            {
                SetStatus($"熊站暂不可用（{bearError}），自动切换备用雀巢公开源...");
                var (nestDoc, nestErr, nestRetry) = await FetchNestJsonAsync(ct).ConfigureAwait(false);
                if (nestDoc != null)
                {
                    using (nestDoc)
                    {
                        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        var parsed = FarmGateParser.ParseNest(nestDoc.RootElement, now);
                        if (parsed.Mobs.Count > 0)
                        {
                            CommitSuccess(parsed, now, $"熊站暂不可用，已通过备用雀巢同步全四大区（覆盖 {parsed.Worlds.Count} 服 · 仅保留 7 只农怪 S 怪）");
                            return;
                        }
                        nestErr = "雀巢响应中未包含目标 S 怪记录";
                    }
                }
                retryAfter ??= nestRetry;
                CommitFailure($"熊站（{bearError}）与备用雀巢（{nestErr}）均暂不可用，已保留本地缓存；{FarmGatePolicy.MinCooldownMinutes} 分钟后可重试", retryAfter);
                return;
            }

            CommitFailure($"熊站限流或暂不可用（{bearError}），已保留本地缓存；冷却结束后可重试", retryAfter);
        }
        catch (OperationCanceledException)
        {
            lock (sync) isRefreshing = false;
        }
        catch (ObjectDisposedException)
        {
            lock (sync) isRefreshing = false;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI 进闸数据刷新异常");
            CommitFailure($"刷新异常：{ex.Message}，已保留本地缓存", retryAfter);
        }
    }

    private async Task<(JsonDocument? Doc, string? Error, long? RetryAfter)> FetchBearWorldsJsonAsync(string[] worlds, CancellationToken ct)
    {
        try
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (string.IsNullOrEmpty(cachedBearCsrf))
                {
                    var (csrf, err, homeRetry) = await BootstrapBearCsrfAsync(ct).ConfigureAwait(false);
                    if (string.IsNullOrEmpty(csrf))
                        return (null, err, homeRetry);
                    cachedBearCsrf = csrf;
                }

                var payload = JsonSerializer.Serialize(new
                {
                    QueryDeathTimers = worlds,
                    RankType = "sRank"
                });

                using var apiReq = new HttpRequestMessage(HttpMethod.Post, BearApiUrl)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json")
                };
                apiReq.Headers.TryAddWithoutValidation("X-CSRFToken", cachedBearCsrf);
                apiReq.Headers.Referrer = new Uri("https://tracker.beartoolkit.com/srank");

                using var apiResp = await http.SendAsync(apiReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                var apiRetry = ParseRetryAfter(apiResp);
                if (apiResp.StatusCode == HttpStatusCode.Forbidden && attempt == 0 && await LooksLikeCsrfFailureAsync(apiResp, ct).ConfigureAwait(false))
                {
                    // Cached anonymous CSRF expired; refresh once and retry (skip blind retry on WAF/IP 403 blocks).
                    cachedBearCsrf = null;
                    continue;
                }
                if (!apiResp.IsSuccessStatusCode)
                    return (null, $"接口 HTTP {(int)apiResp.StatusCode}", apiRetry);

                var doc = await ReadBoundedJsonAsync(apiResp, ct).ConfigureAwait(false);
                return (doc, null, null);
            }
            return (null, "CSRF 会话验证失败", null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (null, "请求超时", null);
        }
        catch (HttpRequestException ex)
        {
            return (null, ex.Message, null);
        }
    }

    private async Task<(string? Token, string? Error, long? RetryAfter)> BootstrapBearCsrfAsync(CancellationToken ct)
    {
        using var homeReq = new HttpRequestMessage(HttpMethod.Get, BearHomeUrl);
        using var homeResp = await http.SendAsync(homeReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        var homeRetry = ParseRetryAfter(homeResp);
        if (!homeResp.IsSuccessStatusCode)
            return (null, $"首页 HTTP {(int)homeResp.StatusCode}", homeRetry);

        using var ms = await ReadBoundedStreamAsync(homeResp, ct).ConfigureAwait(false);
        var html = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
        var csrf = FarmGateParser.ExtractBearCsrfToken(html);
        if (string.IsNullOrEmpty(csrf))
            return (null, "未提取到 CSRF 令牌", null);
        return (csrf, null, null);
    }

    private async Task<(JsonDocument? Doc, string? Error, long? RetryAfter)> FetchNestJsonAsync(CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, NestUrl);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var retry = ParseRetryAfter(resp);
            if (!resp.IsSuccessStatusCode)
                return (null, $"HTTP {(int)resp.StatusCode}", retry);
            var doc = await ReadBoundedJsonAsync(resp, ct).ConfigureAwait(false);
            return (doc, null, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (null, "请求超时", null);
        }
        catch (HttpRequestException ex)
        {
            return (null, ex.Message, null);
        }
    }

    private static async Task<bool> LooksLikeCsrfFailureAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        var media = resp.Content.Headers.ContentType?.MediaType;
        if (media == null || (!media.Contains("html", StringComparison.OrdinalIgnoreCase) && !media.Contains("text", StringComparison.OrdinalIgnoreCase)))
            return false;
        try
        {
            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var buf = new byte[8192];
            var total = 0;
            while (total < buf.Length)
            {
                var read = await stream.ReadAsync(buf.AsMemory(total, buf.Length - total), ct).ConfigureAwait(false);
                if (read <= 0) break;
                total += read;
            }
            var snippet = Encoding.UTF8.GetString(buf, 0, total);
            return snippet.Contains("csrf", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static async Task<JsonDocument> ReadBoundedJsonAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        using var ms = await ReadBoundedStreamAsync(resp, ct).ConfigureAwait(false);
        return JsonDocument.Parse(new ReadOnlyMemory<byte>(ms.GetBuffer(), 0, (int)ms.Length));
    }

    private static async Task<MemoryStream> ReadBoundedStreamAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        if (resp.Content.Headers.ContentLength is > MaxResponseBytes)
            throw new InvalidOperationException("响应体超过安全大小限制");

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var ms = new MemoryStream(resp.Content.Headers.ContentLength is > 0 and <= MaxResponseBytes
            ? (int)resp.Content.Headers.ContentLength
            : 16384);
        var buffer = new byte[16384];
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                if (ms.Length + read > MaxResponseBytes)
                    throw new InvalidOperationException("响应体超过安全大小限制");
                ms.Write(buffer, 0, read);
            }
            return ms;
        }
        catch
        {
            ms.Dispose();
            throw;
        }
    }

    private static long? ParseRetryAfter(HttpResponseMessage resp)
    {
        if ((int)resp.StatusCode is not (429 or 503)) return null;
        var ra = resp.Headers.RetryAfter;
        if (ra?.Delta is { } delta) return Math.Max(1, (long)Math.Ceiling(delta.TotalSeconds));
        if (ra?.Date is { } date) return Math.Max(1, (long)Math.Ceiling((date - DateTimeOffset.UtcNow).TotalSeconds));
        return FarmGatePolicy.MinCooldownSeconds;
    }

    private void SetStatus(string msg)
    {
        lock (sync) statusMessage = msg;
    }

    private void CommitSuccess(FarmGateCacheData parsed, long nowUnix, string msg)
    {
        lock (sync)
        {
            cache = parsed;
            cacheVersion++;
            isRefreshing = false;
            lastError = false;
            hasCacheNotice = false;
            statusMessage = msg;
            policy.RecordSuccess(nowUnix);
        }
        SaveDiskCache(parsed);
    }

    private void CommitFailure(string msg, long? retryAfter)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        lock (sync)
        {
            isRefreshing = false;
            lastError = true;
            hasCacheNotice = false;
            statusMessage = msg;
            policy.RecordFailure(now, retryAfter);
        }
    }

    private void LoadDiskCache()
    {
        try
        {
            if (!File.Exists(cachePath)) return;
            var text = File.ReadAllText(cachePath, Encoding.UTF8);
            var loaded = JsonSerializer.Deserialize<FarmGateCacheData>(text);
            if (loaded == null || loaded.SchemaVersion != 1 || loaded.Mobs.Count == 0) return;
            lock (sync)
            {
                cache = loaded;
                cacheVersion++;
                policy.SeedFromCache(loaded.FetchedAtUnix);
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                statusMessage = $"已载入本地缓存（{loaded.Source} · {FarmGateEvaluator.FormatAge(loaded.FetchedAtUnix, now)}更新，未发起网络请求）";
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI 读取进闸本地缓存失败，已忽略");
        }
    }

    private void SaveDiskCache(FarmGateCacheData data)
    {
        try
        {
            var dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = cachePath + ".tmp";
            var json = JsonSerializer.Serialize(data, CacheJsonOptions);
            File.WriteAllText(tmp, json, Encoding.UTF8);
            File.Move(tmp, cachePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI 写入进闸本地缓存失败");
        }
    }
}
