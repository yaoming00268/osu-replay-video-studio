using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using osu.Framework.IO.Stores;

namespace OsuReplayRenderer.Engine;

/// <summary>
/// Resolves osu! OnlineIDs and pre-caches player avatars (https://a.ppy.sh/{id}) to disk so
/// DrawableAvatar renders real player avatars synchronously on frame 1 during offline video capture.
/// </summary>
public static class AvatarCacheService
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = true })
    {
        Timeout = TimeSpan.FromSeconds(4)
    };

    private static readonly Regex UserIdRedirectRegex = new(@"/users/(\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex UserIdJsonRegex = new(@"""id""\s*:\s*(\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly object CacheLock = new();

    public static string CacheDirectory
    {
        get
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string baseDir = !string.IsNullOrEmpty(appData)
                ? Path.Combine(appData, "OsuReplayStudio", "avatar_cache")
                : Path.Combine(Path.GetTempPath(), "OsuReplayRenderer", "avatar_cache");
            Directory.CreateDirectory(baseDir);
            return baseDir;
        }
    }

    private static string UserIdCachePath => Path.Combine(CacheDirectory, "user_ids.json");

    public static string GetAvatarFilePath(int userId) =>
        Path.Combine(CacheDirectory, $"{userId}.img");

    public static int ResolveUserId(string username, Dictionary<string, int> localMap)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Equals("Guest", StringComparison.OrdinalIgnoreCase))
            return 1;

        if (localMap.TryGetValue(username, out int localId) && localId > 1)
            return localId;

        var diskMap = LoadUserIdCache();
        if (diskMap.TryGetValue(username, out int cachedId) && cachedId > 1)
        {
            localMap[username] = cachedId;
            return cachedId;
        }

        // Best-effort online lookup via osu! profile redirect (gracefully falls back to 1 when offline).
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://osu.ppy.sh/users/{Uri.EscapeDataString(username)}");
            req.Headers.TryAddWithoutValidation("User-Agent", "OsuReplayVideoStudio/1.0");
            using var resp = Http.SendAsync(req).GetAwaiter().GetResult();
            string finalUri = resp.RequestMessage?.RequestUri?.AbsolutePath ?? string.Empty;
            var m = UserIdRedirectRegex.Match(finalUri);
            if (m.Success && int.TryParse(m.Groups[1].Value, out int parsedId) && parsedId > 1)
            {
                localMap[username] = parsedId;
                SaveUserIdToCache(username, parsedId);
                return parsedId;
            }

            if (resp.IsSuccessStatusCode)
            {
                string body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                var jm = UserIdJsonRegex.Match(body);
                if (jm.Success && int.TryParse(jm.Groups[1].Value, out int jsonId) && jsonId > 1)
                {
                    localMap[username] = jsonId;
                    SaveUserIdToCache(username, jsonId);
                    return jsonId;
                }
            }
        }
        catch { }

        return 1;
    }

    public static int PrefetchAvatars(IEnumerable<int> userIds)
    {
        var targets = userIds.Where(id => id > 1).Distinct().Take(30).ToList();
        if (targets.Count == 0)
            return 0;

        int ready = 0;
        var toDownload = new List<int>();
        foreach (int id in targets)
        {
            string path = GetAvatarFilePath(id);
            if (File.Exists(path) && new FileInfo(path).Length > 128)
                ready++;
            else
                toDownload.Add(id);
        }

        if (toDownload.Count > 0)
        {
            var downloaded = new ConcurrentBag<int>();
            Parallel.ForEach(
                toDownload,
                new ParallelOptions { MaxDegreeOfParallelism = 4 },
                id =>
                {
                    try
                    {
                        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://a.ppy.sh/{id}");
                        req.Headers.TryAddWithoutValidation("User-Agent", "OsuReplayVideoStudio/1.0");
                        using var resp = Http.SendAsync(req).GetAwaiter().GetResult();
                        if (!resp.IsSuccessStatusCode)
                            return;

                        byte[] bytes = resp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                        if (bytes.Length < 128)
                            return;

                        string path = GetAvatarFilePath(id);
                        string tmp = path + ".tmp";
                        File.WriteAllBytes(tmp, bytes);
                        File.Move(tmp, path, overwrite: true);
                        downloaded.Add(id);
                    }
                    catch { }
                });
            ready += downloaded.Count;
        }

        return ready;
    }

    public static byte[]? TryReadCachedAvatar(string nameOrUrl)
    {
        if (string.IsNullOrWhiteSpace(nameOrUrl))
            return null;

        int userId = ExtractUserId(nameOrUrl);
        if (userId <= 1)
            return null;

        string path = GetAvatarFilePath(userId);
        try
        {
            if (File.Exists(path))
            {
                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length > 128)
                    return bytes;
            }
        }
        catch { }

        return null;
    }

    private static int ExtractUserId(string nameOrUrl)
    {
        string s = nameOrUrl.Trim();
        int q = s.IndexOf('?');
        if (q >= 0)
            s = s[..q];

        if (s.StartsWith("https://a.ppy.sh/", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("http://a.ppy.sh/", StringComparison.OrdinalIgnoreCase))
        {
            int slash = s.LastIndexOf('/');
            if (slash >= 0)
            {
                string tail = s[(slash + 1)..];
                int us = tail.IndexOf('_');
                if (us > 0) tail = tail[..us];
                if (int.TryParse(tail, out int id))
                    return id;
            }
        }
        else if (int.TryParse(s, out int rawId))
        {
            return rawId;
        }

        return 0;
    }

    private static Dictionary<string, int> LoadUserIdCache()
    {
        lock (CacheLock)
        {
            try
            {
                if (File.Exists(UserIdCachePath))
                {
                    string json = File.ReadAllText(UserIdCachePath);
                    return JsonSerializer.Deserialize<Dictionary<string, int>>(json)
                        ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                }
            }
            catch { }
            return new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static void SaveUserIdToCache(string username, int userId)
    {
        lock (CacheLock)
        {
            try
            {
                var map = LoadUserIdCache();
                map[username] = userId;
                string json = JsonSerializer.Serialize(map);
                string tmp = UserIdCachePath + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, UserIdCachePath, overwrite: true);
            }
            catch { }
        }
    }
}

/// <summary>
/// Serves pre-cached avatar bytes from disk for https://a.ppy.sh/{id} requests so DrawableAvatar
/// never hits the network or stalls during offline frame capture.
/// </summary>
public sealed class CachedAvatarResourceStore : IResourceStore<byte[]>
{
    public byte[] Get(string name) => AvatarCacheService.TryReadCachedAvatar(name) ?? null!;

    public Task<byte[]> GetAsync(string name, CancellationToken cancellationToken = default) =>
        Task.FromResult(Get(name));

    public Stream? GetStream(string name)
    {
        byte[]? bytes = AvatarCacheService.TryReadCachedAvatar(name);
        return bytes != null ? new MemoryStream(bytes, writable: false) : null;
    }

    public IEnumerable<string> GetAvailableResources() => Array.Empty<string>();

    public void Dispose() { }
}
