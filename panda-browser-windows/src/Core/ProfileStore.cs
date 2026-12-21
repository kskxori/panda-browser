using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using PandaBrowser.Models;

namespace PandaBrowser.Core;

public sealed class ProfileStore
{
    private const int MaxHistoryEntries = 1000;
    private const string VaultMagic = "PANDA-VAULT-1:";

    public string ConfigDir { get; }
    public string DataDir { get; }
    public string CacheDir { get; }

    public ProfileStore()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        ConfigDir = Path.Combine(appData, "PandaBrowser");
        DataDir = Path.Combine(appData, "PandaBrowser", "data");
        CacheDir = Path.Combine(localAppData, "PandaBrowser", "cache");

        Directory.CreateDirectory(ConfigDir);
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(CacheDir);
    }

    public BrowserConfig LoadConfig()
    {
        var cfg = new BrowserConfig();
        var path = Path.Combine(ConfigDir, "config.ini");
        if (!File.Exists(path)) return cfg;

        foreach (var rawLine in File.ReadAllLines(path))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';') || line.StartsWith('['))
                continue;

            int eq = line.IndexOf('=');
            if (eq <= 0) continue;

            var key = line[..eq].Trim();
            var val = line[(eq + 1)..].Trim();

            switch (key)
            {
                case "search_engine" when int.TryParse(val, out var se) && se is >= 0 and <= 4:
                    cfg.SearchEngine = (SearchEngine)se;
                    break;
                case "cache_profile" when int.TryParse(val, out var cp) && cp is >= 0 and <= 2:
                    cfg.CacheProfile = (CacheProfile)cp;
                    break;
                case "gpu_policy" when int.TryParse(val, out var gp) && gp is >= 0 and <= 2:
                    cfg.GpuPolicy = (GpuPolicy)gp;
                    break;
                case "ua_preset" when int.TryParse(val, out var ua) && ua is >= 0 and <= 2:
                    cfg.UaPreset = (UserAgentPreset)ua;
                    break;
                case "shield_enabled":
                    cfg.ShieldEnabled = ParseIniBool(val, cfg.ShieldEnabled);
                    break;
                case "force_dark":
                    cfg.ForceDark = ParseIniBool(val, cfg.ForceDark);
                    break;
                case "show_bookmarks_bar":
                    cfg.ShowBookmarksBar = ParseIniBool(val, cfg.ShowBookmarksBar);
                    break;
                case "restore_session":
                    cfg.RestoreSession = ParseIniBool(val, cfg.RestoreSession);
                    break;
                case "remember_history":
                    cfg.RememberHistory = ParseIniBool(val, cfg.RememberHistory);
                    break;
                case "remember_passwords":
                    cfg.RememberPasswords = ParseIniBool(val, cfg.RememberPasswords);
                    break;
                case "hibernate_minutes" when int.TryParse(val, out var hm):
                    cfg.HibernateMinutes = Math.Max(0, hm);
                    break;
                case "home_url" when !string.IsNullOrWhiteSpace(val):
                    cfg.HomeUrl = val;
                    break;
            }
        }

        return cfg;
    }

    public void SaveConfig(BrowserConfig cfg)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[General]");
        sb.AppendLine($"search_engine={(int)cfg.SearchEngine}");
        sb.AppendLine($"cache_profile={(int)cfg.CacheProfile}");
        sb.AppendLine($"gpu_policy={(int)cfg.GpuPolicy}");
        sb.AppendLine($"ua_preset={(int)cfg.UaPreset}");
        sb.AppendLine($"shield_enabled={(cfg.ShieldEnabled ? "true" : "false")}");
        sb.AppendLine($"force_dark={(cfg.ForceDark ? "true" : "false")}");
        sb.AppendLine($"show_bookmarks_bar={(cfg.ShowBookmarksBar ? "true" : "false")}");
        sb.AppendLine($"restore_session={(cfg.RestoreSession ? "true" : "false")}");
        sb.AppendLine($"remember_history={(cfg.RememberHistory ? "true" : "false")}");
        sb.AppendLine($"remember_passwords={(cfg.RememberPasswords ? "true" : "false")}");
        sb.AppendLine($"hibernate_minutes={cfg.HibernateMinutes}");
        sb.AppendLine($"home_url={cfg.HomeUrl}");

        File.WriteAllText(Path.Combine(ConfigDir, "config.ini"), sb.ToString(), Encoding.UTF8);
    }

    public List<BookmarkItem> LoadBookmarks()
    {
        var path = Path.Combine(DataDir, "bookmarks.tsv");
        if (!File.Exists(path))
        {
            return
            [
                new BookmarkItem { Title = "DuckDuckGo", Url = "https://duckduckgo.com", Pinned = true },
                new BookmarkItem { Title = "Wikipedia", Url = "https://en.wikipedia.org", Pinned = true },
                new BookmarkItem { Title = "YouTube", Url = "https://www.youtube.com", Pinned = true },
                new BookmarkItem { Title = "Canva", Url = "https://www.canva.com", Pinned = true },
                new BookmarkItem { Title = "GitHub", Url = "https://github.com", Pinned = true },
            ];
        }

        var items = new List<BookmarkItem>();
        foreach (var line in File.ReadAllLines(path))
        {
            if (string.IsNullOrEmpty(line)) continue;
            var cols = line.Split('\t');
            if (cols.Length >= 2 && !string.IsNullOrWhiteSpace(cols[1]))
            {
                items.Add(new BookmarkItem
                {
                    Title = cols[0],
                    Url = cols[1],
                    Pinned = cols.Length >= 3 && cols[2] == "1",
                });
            }
        }
        return items;
    }

    public void SaveBookmarks(IEnumerable<BookmarkItem> items)
    {
        var sb = new StringBuilder();
        foreach (var bm in items)
        {
            sb.Append(SanitizeTsv(bm.Title)).Append('\t')
              .Append(SanitizeTsv(bm.Url)).Append('\t')
              .Append(bm.Pinned ? '1' : '0').Append('\n');
        }
        File.WriteAllText(Path.Combine(DataDir, "bookmarks.tsv"), sb.ToString(), Encoding.UTF8);
    }

    public List<HistoryItem> LoadHistory()
    {
        var items = new List<HistoryItem>();
        var path = Path.Combine(DataDir, "history.tsv");
        if (!File.Exists(path)) return items;

        foreach (var line in File.ReadAllLines(path))
        {
            if (string.IsNullOrEmpty(line)) continue;
            var cols = line.Split('\t');
            if (cols.Length >= 3 && !string.IsNullOrWhiteSpace(cols[2]))
            {
                _ = long.TryParse(cols[0], out var ts);
                items.Add(new HistoryItem
                {
                    Timestamp = ts,
                    Title = cols[1],
                    Url = cols[2],
                });
            }
        }
        return items;
    }

    public void SaveHistory(IReadOnlyList<HistoryItem> items)
    {
        var sb = new StringBuilder();
        int start = Math.Max(0, items.Count - MaxHistoryEntries);
        for (int i = start; i < items.Count; i++)
        {
            sb.Append(items[i].Timestamp).Append('\t')
              .Append(SanitizeTsv(items[i].Title)).Append('\t')
              .Append(SanitizeTsv(items[i].Url)).Append('\n');
        }
        File.WriteAllText(Path.Combine(DataDir, "history.tsv"), sb.ToString(), Encoding.UTF8);
    }

    public void UpsertHistory(List<HistoryItem> cache, string title, string url)
    {
        if (string.IsNullOrWhiteSpace(url) || InternalUris.IsInternal(url)) return;

        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? url : title;

        int existing = cache.FindIndex(h => string.Equals(h.Url, url, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
        {
            cache.RemoveAt(existing);
        }

        cache.Add(new HistoryItem { Timestamp = now, Title = cleanTitle, Url = url });
        if (cache.Count > MaxHistoryEntries)
        {
            cache.RemoveRange(0, cache.Count - MaxHistoryEntries);
        }

        SaveHistory(cache);
    }

    public void ClearHistory()
    {
        var path = Path.Combine(DataDir, "history.tsv");
        if (File.Exists(path)) File.Delete(path);
    }

    public void ClearHistorySince(List<HistoryItem> cache, long cutoffEpoch)
    {
        cache.RemoveAll(h => h.Timestamp >= cutoffEpoch);
        SaveHistory(cache);
    }

    public List<SessionTab> LoadSession()
    {
        var tabs = new List<SessionTab>();
        var path = Path.Combine(DataDir, "session.tsv");
        if (!File.Exists(path)) return tabs;

        foreach (var line in File.ReadAllLines(path))
        {
            if (string.IsNullOrEmpty(line)) continue;
            var cols = line.Split('\t');
            if (cols.Length >= 2 && !string.IsNullOrWhiteSpace(cols[1]))
            {
                tabs.Add(new SessionTab
                {
                    Title = cols[0],
                    Url = cols[1],
                    Pinned = cols.Length >= 3 && cols[2] == "1",
                });
            }
        }
        return tabs;
    }

    public void SaveSession(IEnumerable<SessionTab> tabs)
    {
        var sb = new StringBuilder();
        foreach (var t in tabs)
        {
            sb.Append(SanitizeTsv(t.Title)).Append('\t')
              .Append(SanitizeTsv(t.Url)).Append('\t')
              .Append(t.Pinned ? '1' : '0').Append('\n');
        }
        File.WriteAllText(Path.Combine(DataDir, "session.tsv"), sb.ToString(), Encoding.UTF8);
    }

    public List<PasswordEntry> LoadPasswords()
    {
        var entries = new List<PasswordEntry>();
        var path = Path.Combine(DataDir, "passwords.dat");
        if (!File.Exists(path)) return entries;

        var raw = File.ReadAllText(path, Encoding.UTF8).Trim();
        if (!raw.StartsWith(VaultMagic, StringComparison.Ordinal)) return entries;

        var key = LoadOrCreateVaultKey();
        if (!TryDecryptSecret(key, raw[VaultMagic.Length..], out var plaintext))
            return entries;

        foreach (var line in plaintext.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var cols = line.Split('\t');
            if (cols.Length >= 4 && !string.IsNullOrEmpty(cols[0]))
            {
                _ = long.TryParse(cols[3], out var updatedAt);
                entries.Add(new PasswordEntry
                {
                    Origin = cols[0],
                    Username = cols[1],
                    Password = cols[2],
                    UpdatedAt = updatedAt,
                });
            }
        }
        return entries;
    }

    public bool SavePasswords(IEnumerable<PasswordEntry> entries)
    {
        try
        {
            var key = LoadOrCreateVaultKey();
            var sb = new StringBuilder();
            foreach (var e in entries)
            {
                sb.Append(SanitizeTsv(e.Origin)).Append('\t')
                  .Append(SanitizeTsv(e.Username)).Append('\t')
                  .Append(SanitizeTsv(e.Password)).Append('\t')
                  .Append(e.UpdatedAt).Append('\n');
            }

            var encoded = VaultMagic + EncryptSecret(key, sb.ToString());
            File.WriteAllText(Path.Combine(DataDir, "passwords.dat"), encoded, Encoding.UTF8);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public List<string> LoadNeverSaveOrigins()
    {
        var path = Path.Combine(DataDir, "passwords_never.txt");
        if (!File.Exists(path)) return [];
        return File.ReadAllLines(path)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public void AddNeverSaveOrigin(string origin)
    {
        if (string.IsNullOrWhiteSpace(origin)) return;
        var list = LoadNeverSaveOrigins();
        if (!list.Contains(origin, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(SanitizeTsv(origin));
            File.WriteAllLines(Path.Combine(DataDir, "passwords_never.txt"), list, Encoding.UTF8);
        }
    }

    public List<SitePref> LoadSitePrefs()
    {
        var prefs = new List<SitePref>();
        var path = Path.Combine(DataDir, "site_prefs.tsv");
        if (!File.Exists(path)) return prefs;

        foreach (var line in File.ReadAllLines(path))
        {
            if (string.IsNullOrEmpty(line)) continue;
            var cols = line.Split('\t');
            if (cols.Length >= 4 && !string.IsNullOrWhiteSpace(cols[0]))
            {
                _ = int.TryParse(cols[1], out var shield);
                _ = int.TryParse(cols[2], out var dark);
                _ = double.TryParse(cols[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var zoom);

                prefs.Add(new SitePref
                {
                    Host = cols[0],
                    ShieldMode = Math.Clamp(shield, -1, 1),
                    DarkMode = Math.Clamp(dark, -1, 1),
                    ZoomLevel = zoom is >= 0.3 and <= 3.0 ? zoom : 1.0,
                });
            }
        }
        return prefs;
    }

    public void SaveSitePrefs(IEnumerable<SitePref> prefs)
    {
        var sb = new StringBuilder();
        foreach (var sp in prefs)
        {
            if (string.IsNullOrWhiteSpace(sp.Host)) continue;
            if (sp.ShieldMode == -1 && sp.DarkMode == -1 && Math.Abs(sp.ZoomLevel - 1.0) < 0.01)
                continue;

            sb.Append(SanitizeTsv(sp.Host)).Append('\t')
              .Append(Math.Clamp(sp.ShieldMode, -1, 1)).Append('\t')
              .Append(Math.Clamp(sp.DarkMode, -1, 1)).Append('\t')
              .Append(sp.ZoomLevel.ToString("0.00", CultureInfo.InvariantCulture))
              .Append('\n');
        }
        File.WriteAllText(Path.Combine(DataDir, "site_prefs.tsv"), sb.ToString(), Encoding.UTF8);
    }

    public string ReadOptionalFile(string path) =>
        File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : string.Empty;

    public string BuildSearchUrl(SearchEngine engine, string query)
    {
        var q = Uri.EscapeDataString(query);
        return engine switch
        {
            SearchEngine.Startpage => $"https://www.startpage.com/sp/search?query={q}",
            SearchEngine.Brave => $"https://search.brave.com/search?q={q}",
            SearchEngine.Google => $"https://www.google.com/search?q={q}",
            SearchEngine.Wikipedia => $"https://en.wikipedia.org/w/index.php?search={q}",
            _ => $"https://duckduckgo.com/?q={q}",
        };
    }

    public string GetUserAgentString(UserAgentPreset preset) => preset switch
    {
        UserAgentPreset.FirefoxDesktop =>
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:134.0) Gecko/20100101 Firefox/134.0",
        UserAgentPreset.SafariWebKit =>
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15",
        _ =>
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/132.0.0.0 Safari/537.36",
    };

    public MemoryStats SampleMemoryStats()
    {
        long uiBytes = 0;
        long totalBytes = 0;
        int webCount = 0;

        try
        {
            using var current = Process.GetCurrentProcess();
            uiBytes = current.WorkingSet64;
            totalBytes += uiBytes;
        }
        catch { }

        try
        {
            foreach (var proc in Process.GetProcessesByName("msedgewebview2"))
            {
                using (proc)
                {
                    try
                    {
                        totalBytes += proc.WorkingSet64;
                        webCount++;
                    }
                    catch { }
                }
            }
        }
        catch { }

        return new MemoryStats(uiBytes, totalBytes, webCount);
    }

    private byte[] LoadOrCreateVaultKey()
    {
        var keyPath = Path.Combine(DataDir, ".vault.key");
        if (File.Exists(keyPath))
        {
            var existing = File.ReadAllBytes(keyPath);
            if (existing.Length == 32) return existing;
        }

        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(keyPath, key);
        File.SetAttributes(keyPath, File.GetAttributes(keyPath) | FileAttributes.Hidden);
        return key;
    }

    // Compatible with Linux panda-browser HMAC-SHA256-CTR + Encrypt-then-MAC format
    private static string EncryptSecret(byte[] key, string plaintext)
    {
        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(16);
        var cipher = XorKeystream(key, nonce, plainBytes);
        var tag = ComputeTag(key, nonce, cipher);

        var combined = new byte[nonce.Length + cipher.Length + tag.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, nonce.Length);
        Buffer.BlockCopy(cipher, 0, combined, nonce.Length, cipher.Length);
        Buffer.BlockCopy(tag, 0, combined, nonce.Length + cipher.Length, tag.Length);
        return Convert.ToBase64String(combined);
    }

    private static bool TryDecryptSecret(byte[] key, string b64, out string plaintext)
    {
        plaintext = string.Empty;
        byte[] blob;
        try
        {
            blob = Convert.FromBase64String(b64);
        }
        catch
        {
            return false;
        }

        if (blob.Length < 16 + 32) return false;

        var nonce = blob.AsSpan(0, 16);
        var cipher = blob.AsSpan(16, blob.Length - 48);
        var tag = blob.AsSpan(blob.Length - 32, 32);

        var expected = ComputeTag(key, nonce, cipher);
        if (!CryptographicOperations.FixedTimeEquals(tag, expected))
            return false;

        var plainBytes = XorKeystream(key, nonce, cipher);
        plaintext = Encoding.UTF8.GetString(plainBytes);
        return true;
    }

    private static byte[] XorKeystream(byte[] key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> input)
    {
        var output = new byte[input.Length];
        Span<byte> counter = stackalloc byte[4];
        Span<byte> msg = stackalloc byte[20];
        nonce.CopyTo(msg[..16]);

        uint blockIndex = 0;
        int offset = 0;
        while (offset < input.Length)
        {
            counter[0] = (byte)(blockIndex & 0xFF);
            counter[1] = (byte)((blockIndex >> 8) & 0xFF);
            counter[2] = (byte)((blockIndex >> 16) & 0xFF);
            counter[3] = (byte)((blockIndex >> 24) & 0xFF);
            counter.CopyTo(msg[16..]);

            var block = HMACSHA256.HashData(key, msg);
            int take = Math.Min(block.Length, input.Length - offset);
            for (int i = 0; i < take; i++)
            {
                output[offset + i] = (byte)(input[offset + i] ^ block[i]);
            }

            offset += take;
            blockIndex++;
        }

        return output;
    }

    private static byte[] ComputeTag(byte[] key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> cipher)
    {
        var combined = new byte[nonce.Length + cipher.Length];
        nonce.CopyTo(combined.AsSpan(0, nonce.Length));
        cipher.CopyTo(combined.AsSpan(nonce.Length));
        return HMACSHA256.HashData(key, combined);
    }

    private static bool ParseIniBool(string val, bool fallback) =>
        val.Equals("true", StringComparison.OrdinalIgnoreCase) || val == "1"
            ? true
            : val.Equals("false", StringComparison.OrdinalIgnoreCase) || val == "0"
                ? false
                : fallback;

    private static string SanitizeTsv(string input) =>
        input.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
}
