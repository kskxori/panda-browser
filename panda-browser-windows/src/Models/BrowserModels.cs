namespace PandaBrowser.Models;

public static class InternalUris
{
    public const string Home = "panda://home";
    public const string History = "panda://history";
    public const string Bookmarks = "panda://bookmarks";
    public const string Passwords = "panda://passwords";

    public static bool IsInternal(string? uri) =>
        !string.IsNullOrWhiteSpace(uri) &&
        uri.StartsWith("panda://", StringComparison.OrdinalIgnoreCase);
}

public enum SearchEngine
{
    DuckDuckGo = 0,
    Startpage = 1,
    Brave = 2,
    Google = 3,
    Wikipedia = 4,
}

public enum CacheProfile
{
    UltraLowRam = 0,
    Balanced = 1,
    Fast = 2,
}

public enum GpuPolicy
{
    OnDemand = 0,
    Always = 1,
    BatterySaver = 2,
}

public enum UserAgentPreset
{
    SafariWebKit = 0,
    FirefoxDesktop = 1,
    ChromeWindows = 2,
}

public sealed class BrowserConfig
{
    public SearchEngine SearchEngine { get; set; } = SearchEngine.DuckDuckGo;
    public CacheProfile CacheProfile { get; set; } = CacheProfile.UltraLowRam;
    public GpuPolicy GpuPolicy { get; set; } = GpuPolicy.OnDemand;
    public UserAgentPreset UaPreset { get; set; } = UserAgentPreset.ChromeWindows;
    public bool ShieldEnabled { get; set; } = true;
    public bool ForceDark { get; set; } = false;
    public bool ShowBookmarksBar { get; set; } = true;
    public bool RestoreSession { get; set; } = true;
    public bool RememberHistory { get; set; } = true;
    public bool RememberPasswords { get; set; } = true;
    public int HibernateMinutes { get; set; } = 5; // 0 = disabled
    public string HomeUrl { get; set; } = InternalUris.Home;
}

public sealed class BookmarkItem
{
    public string Title { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public bool Pinned { get; set; }
}

public sealed class HistoryItem
{
    public string Title { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public long Timestamp { get; set; }
}

public sealed class SessionTab
{
    public string Title { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public bool Pinned { get; set; }
}

public sealed class PasswordEntry
{
    public string Origin { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public long UpdatedAt { get; set; }
}

public sealed class SitePref
{
    public string Host { get; set; } = string.Empty;
    public int ShieldMode { get; set; } = -1; // -1 = global, 0 = force OFF, 1 = force ON
    public int DarkMode { get; set; } = -1;   // -1 = global, 0 = force OFF, 1 = force ON
    public double ZoomLevel { get; set; } = 1.0;
}

public readonly record struct MemoryStats(
    long UiWorkingSetBytes,
    long TotalWorkingSetBytes,
    int WebProcessCount
)
{
    public double TotalMegabytes => TotalWorkingSetBytes / (1024.0 * 1024.0);
    public double UiMegabytes => UiWorkingSetBytes / (1024.0 * 1024.0);
}

public sealed class DownloadRecord
{
    public ulong Id { get; set; }
    public string Filename { get; set; } = string.Empty;
    public string DestPath { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
    public int ProgressPercent { get; set; }
    public bool Finished { get; set; }
    public bool Failed { get; set; }
}
