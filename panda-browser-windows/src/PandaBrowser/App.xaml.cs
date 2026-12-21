using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PandaBrowser.Core;
using PandaBrowser.Models;

namespace PandaBrowser.UI;

public sealed class BrowserTabState
{
    public required TabItem TabItem { get; init; }
    public required Grid Container { get; init; }
    public required TextBlock TitleBlock { get; init; }
    public WebView2? WebView { get; set; }
    public bool WebViewInitialized { get; set; }
    public FrameworkElement? InternalView { get; set; }
    public string InternalUri { get; set; } = string.Empty;
    public string? PreviousInternalUri { get; set; }
    public string CurrentUrl { get; set; } = InternalUris.Home;
    public string Title { get; set; } = "New Tab";
    public string? SuspendedUrl { get; set; }
    public bool Suspended { get; set; }
    public bool Pinned { get; set; }
    public DateTime LastActiveUtc { get; set; } = DateTime.UtcNow;
}

public partial class MainWindow : Window
{
    public bool IsPrivate { get; }
    public ProfileStore Store { get; } = new();
    public BrowserConfig Config { get; set; }
    public List<BookmarkItem> Bookmarks { get; }
    public List<HistoryItem> History { get; }
    public List<PasswordEntry> Passwords { get; }
    public List<string> NeverSaveOrigins { get; }
    public List<SitePref> SitePrefs { get; }
    public List<DownloadRecord> Downloads { get; } = [];
    public MemoryStats CachedMem { get; private set; }

    private readonly Stack<string> _closedTabs = new();
    private readonly List<BrowserTabState> _tabs = [];
    private readonly DispatcherTimer _memoryTimer;
    private readonly DispatcherTimer _hibernateTimer;
    private readonly string _customUserCss;
    private readonly string _customUserJs;
    private string? _privateTempFolder;
    private CoreWebView2Environment? _sharedEnv;
    private ulong _nextDownloadId = 1;
    private bool _suppressUrlEvents;

    private string _pendingOrigin = string.Empty;
    private string _pendingUser = string.Empty;
    private string _pendingSecret = string.Empty;

    public MainWindow(string? initialUrl, bool isPrivate)
    {
        InitializeComponent();

        IsPrivate = isPrivate;
        Config = Store.LoadConfig();
        Bookmarks = Store.LoadBookmarks();
        History = isPrivate ? [] : Store.LoadHistory();
        Passwords = isPrivate ? [] : Store.LoadPasswords();
        NeverSaveOrigins = isPrivate ? [] : Store.LoadNeverSaveOrigins();
        SitePrefs = isPrivate ? [] : Store.LoadSitePrefs();

        _customUserCss = Store.ReadOptionalFile(Path.Combine(Store.ConfigDir, "user.css"));
        _customUserJs = Store.ReadOptionalFile(Path.Combine(Store.ConfigDir, "user.js"));

        if (isPrivate)
        {
            Title = "Panda Browser — Private";
            _privateTempFolder = Path.Combine(Path.GetTempPath(), "PandaBrowser_Private_" + Guid.NewGuid().ToString("N"));
        }

        ShieldToggle.IsChecked = Config.ShieldEnabled;
        DarkToggle.IsChecked = Config.ForceDark;
        BookmarksBarBorder.Visibility = Config.ShowBookmarksBar ? Visibility.Visible : Visibility.Collapsed;
        RebuildBookmarksBar();

        _memoryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _memoryTimer.Tick += (_, _) => RefreshMemoryStats();
        _memoryTimer.Start();
        RefreshMemoryStats();

        _hibernateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _hibernateTimer.Tick += (_, _) => HibernateIdleTabs();
        _hibernateTimer.Start();

        Loaded += (_, _) => InitializeInitialTabs(initialUrl);
    }

    private void InitializeInitialTabs(string? initialUrl)
    {
        if (!string.IsNullOrWhiteSpace(initialUrl))
        {
            OpenTab(initialUrl, switchTo: true);
            return;
        }

        if (!IsPrivate && Config.RestoreSession)
        {
            var saved = Store.LoadSession();
            if (saved.Count > 0)
            {
                for (int i = 0; i < saved.Count; i++)
                {
                    var s = saved[i];
                    bool isFirst = i == 0;
                    OpenTab(s.Url, switchTo: isFirst, pinned: s.Pinned, startSuspended: !isFirst, suspendedTitle: s.Title);
                }
                return;
            }
        }

        OpenTab(Config.HomeUrl, switchTo: true);
    }

    private async Task<CoreWebView2Environment> EnsureEnvironmentAsync()
    {
        if (_sharedEnv is not null) return _sharedEnv;

        var flags = new List<string>
        {
            "--disable-background-networking",
            "--disable-breakpad",
            "--disable-component-extensions-with-background-pages",
            "--disable-sync",
        };

        switch (Config.CacheProfile)
        {
            case CacheProfile.UltraLowRam:
                flags.Add("--disk-cache-size=67108864"); // 64 MB
                flags.Add("--js-flags=--max-old-space-size=256");
                break;
            case CacheProfile.Balanced:
                flags.Add("--disk-cache-size=268435456"); // 256 MB
                flags.Add("--js-flags=--max-old-space-size=512");
                break;
            case CacheProfile.Fast:
                flags.Add("--disk-cache-size=536870912"); // 512 MB
                break;
        }

        switch (Config.GpuPolicy)
        {
            case GpuPolicy.BatterySaver:
                flags.Add("--disable-gpu");
                flags.Add("--disable-gpu-compositing");
                break;
            case GpuPolicy.OnDemand:
                flags.Add("--enable-low-end-device-mode");
                break;
        }

        var options = new CoreWebView2EnvironmentOptions(string.Join(' ', flags));
        var dataFolder = IsPrivate ? _privateTempFolder! : Store.CacheDir;
        Directory.CreateDirectory(dataFolder);

        _sharedEnv = await CoreWebView2Environment.CreateAsync(userDataFolder: dataFolder, options: options);
        return _sharedEnv;
    }

    public BrowserTabState? ActiveTab =>
        BrowserTabs.SelectedItem is TabItem item
            ? _tabs.FirstOrDefault(t => ReferenceEquals(t.TabItem, item))
            : null;

    public BrowserTabState OpenTab(
        string? url,
        bool switchTo = true,
        bool pinned = false,
        bool startSuspended = false,
        string? suspendedTitle = null)
    {
        var target = string.IsNullOrWhiteSpace(url) ? Config.HomeUrl : url;
        var container = new Grid { Background = (Brush)FindResource("CanvasBrush") };

        var headerPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var titleBlock = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(suspendedTitle) ? (pinned ? "Pin" : "New Tab") : suspendedTitle,
            MaxWidth = pinned ? 80 : 170,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12,
        };
        headerPanel.Children.Add(titleBlock);

        var tabItem = new TabItem
        {
            Header = headerPanel,
            Content = container,
            Padding = new Thickness(8, 4, 8, 4),
        };

        var state = new BrowserTabState
        {
            TabItem = tabItem,
            Container = container,
            TitleBlock = titleBlock,
            Pinned = pinned,
            CurrentUrl = target,
            Title = titleBlock.Text,
            LastActiveUtc = DateTime.UtcNow,
        };

        if (!pinned)
        {
            var closeBtn = new Button
            {
                Content = "×",
                Margin = new Thickness(6, 0, 0, 0),
                Padding = new Thickness(4, 0, 4, 0),
                Background = Brushes.Transparent,
                Foreground = (Brush)FindResource("TextMutedBrush"),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                FontSize = 13,
            };
            closeBtn.Click += (_, ev) =>
            {
                ev.Handled = true;
                CloseTab(state);
            };
            headerPanel.Children.Add(closeBtn);
        }

        tabItem.ContextMenu = BuildTabContextMenu(state);

        _tabs.Add(state);
        BrowserTabs.Items.Add(tabItem);
        if (switchTo) BrowserTabs.SelectedItem = tabItem;

        if (startSuspended && !InternalUris.IsInternal(target))
        {
            state.Suspended = true;
            state.SuspendedUrl = target;
            state.TitleBlock.Text = "💤 " + (suspendedTitle ?? ExtractHost(target));
        }
        else
        {
            LoadUserInput(state, target);
        }

        SyncToolbar();
        return state;
    }

    private ContextMenu BuildTabContextMenu(BrowserTabState tab)
    {
        var menu = new ContextMenu();
        var pin = new MenuItem { Header = tab.Pinned ? "Unpin Tab" : "Pin Tab" };
        pin.Click += (_, _) =>
        {
            tab.Pinned = !tab.Pinned;
            tab.TitleBlock.MaxWidth = tab.Pinned ? 80 : 170;
            SetStatus(tab.Pinned ? "Tab pinned" : "Tab unpinned");
        };
        var sleep = new MenuItem { Header = "Sleep Tab (Free RAM)" };
        sleep.Click += (_, _) => SuspendTab(tab);
        var close = new MenuItem { Header = "Close Tab" };
        close.Click += (_, _) => CloseTab(tab);
        menu.Items.Add(pin);
        menu.Items.Add(sleep);
        menu.Items.Add(new Separator());
        menu.Items.Add(close);
        return menu;
    }

    public void CloseTab(BrowserTabState tab)
    {
        if (tab.Pinned)
        {
            SetStatus("Unpin tab before closing");
            return;
        }

        if (!string.IsNullOrWhiteSpace(tab.CurrentUrl))
            _closedTabs.Push(tab.CurrentUrl);

        tab.WebView?.Dispose();
        tab.WebView = null;
        _tabs.Remove(tab);
        BrowserTabs.Items.Remove(tab.TabItem);

        if (_tabs.Count == 0)
        {
            OpenTab(Config.HomeUrl, switchTo: true);
        }
        else
        {
            SyncToolbar();
        }
    }

    public void ReopenClosedTab()
    {
        if (_closedTabs.Count == 0)
        {
            SetStatus("No recently closed tabs");
            return;
        }
        OpenTab(_closedTabs.Pop(), switchTo: true);
    }

    public void LoadUserInput(BrowserTabState tab, string raw)
    {
        var input = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(input)) return;

        tab.Suspended = false;
        tab.SuspendedUrl = null;
        tab.LastActiveUtc = DateTime.UtcNow;

        if (InternalUris.IsInternal(input))
        {
            ShowInternalPage(tab, input);
            return;
        }

        var url = ResolveToUrl(input);
        if (!string.IsNullOrEmpty(tab.InternalUri))
        {
            tab.PreviousInternalUri = tab.InternalUri;
            tab.InternalUri = string.Empty;
        }

        _ = NavigateWebAsync(tab, url);
    }

    private string ResolveToUrl(string input)
    {
        if (input.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            input.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            input.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
            input.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
        {
            return input;
        }

        if (!input.Contains(' ') &&
            (input.Contains('.') || input.StartsWith("localhost", StringComparison.OrdinalIgnoreCase)))
        {
            var scheme = input.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) ? "http://" : "https://";
            return scheme + input;
        }

        return Store.BuildSearchUrl(Config.SearchEngine, input);
    }

    public void ShowInternalPage(BrowserTabState tab, string uri)
    {
        tab.Container.Children.Clear();
        tab.InternalUri = uri.ToLowerInvariant();
        tab.CurrentUrl = tab.InternalUri;

        FrameworkElement view;
        if (tab.InternalUri.StartsWith(InternalUris.History))
        {
            tab.Title = "History";
            view = InternalPages.BuildHistoryView(this, tab);
        }
        else if (tab.InternalUri.StartsWith(InternalUris.Bookmarks))
        {
            tab.Title = "Bookmarks";
            view = InternalPages.BuildBookmarksView(this, tab);
        }
        else if (tab.InternalUri.StartsWith(InternalUris.Passwords))
        {
            tab.Title = "Saved Passwords";
            view = InternalPages.BuildPasswordsView(this, tab);
        }
        else
        {
            tab.InternalUri = InternalUris.Home;
            tab.CurrentUrl = InternalUris.Home;
            tab.Title = "New Tab";
            view = InternalPages.BuildHomeView(this, tab);
        }

        tab.InternalView = view;
        tab.TitleBlock.Text = tab.Title;
        tab.Container.Children.Add(view);
        SyncToolbar();
    }

    private async Task NavigateWebAsync(BrowserTabState tab, string url)
    {
        try
        {
            if (tab.WebView is null)
            {
                tab.WebView = new WebView2();
            }

            if (!tab.Container.Children.Contains(tab.WebView))
            {
                tab.Container.Children.Clear();
                tab.Container.Children.Add(tab.WebView);
            }

            if (!tab.WebViewInitialized)
            {
                if (!EnsureWebView2RuntimeInstalled())
                {
                    ShowInternalPage(tab, InternalUris.Home);
                    return;
                }

                var env = await EnsureEnvironmentAsync();
                await tab.WebView.EnsureCoreWebView2Async(env);
                ConfigureCoreWebView(tab, tab.WebView.CoreWebView2);
                tab.WebViewInitialized = true;
            }

            tab.CurrentUrl = url;
            tab.WebView.CoreWebView2.Navigate(url);
            SyncToolbar();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            PromptWebView2RuntimeInstall();
            ShowInternalPage(tab, InternalUris.Home);
        }
        catch (Exception ex)
        {
            SetStatus($"Navigation failed: {ex.Message}");
        }
    }

    private bool EnsureWebView2RuntimeInstalled()
    {
        try
        {
            var version = CoreWebView2Environment.GetAvailableBrowserVersionString();
            return !string.IsNullOrWhiteSpace(version);
        }
        catch
        {
            PromptWebView2RuntimeInstall();
            return false;
        }
    }

    private void PromptWebView2RuntimeInstall()
    {
        SetStatus("WebView2 Runtime required on Windows 10/11");
        var choice = MessageBox.Show(
            this,
            "Microsoft Edge WebView2 Evergreen Runtime is not installed on this Windows PC.\n\n" +
            "Windows 11 includes it by default; older Windows 10 installs may need the free Microsoft bootstrapper.\n\n" +
            "Open the official download link in your default browser?",
            "WebView2 Runtime Required",
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);

        if (choice == MessageBoxResult.Yes)
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "https://go.microsoft.com/fwlink/p/?LinkId=2124703",
                UseShellExecute = true,
            });
        }
    }

    private void ConfigureCoreWebView(BrowserTabState tab, CoreWebView2 core)
    {
        core.Settings.UserAgent = Store.GetUserAgentString(Config.UaPreset);
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreDevToolsEnabled = true;

        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            var host = ExtractHost(tab.CurrentUrl);
            if (!EffectiveShieldForHost(host)) return;

            if (ContentBlocker.ShouldBlockUrl(e.Request.Uri))
            {
                e.Response = _sharedEnv?.CreateWebResourceResponse(null, 403, "Blocked", "Content-Type: text/plain");
            }
        };

        core.DocumentTitleChanged += (_, _) =>
        {
            tab.Title = string.IsNullOrWhiteSpace(core.DocumentTitle) ? ExtractHost(core.Source) : core.DocumentTitle;
            tab.TitleBlock.Text = tab.Title;
            if (ReferenceEquals(tab, ActiveTab)) SyncToolbar();
        };

        core.SourceChanged += (_, _) =>
        {
            tab.CurrentUrl = core.Source;
            ApplySitePrefsToTab(tab);
            if (ReferenceEquals(tab, ActiveTab)) SyncToolbar();
        };

        core.NavigationCompleted += async (_, e) =>
        {
            if (!e.IsSuccess) return;
            tab.CurrentUrl = core.Source;
            tab.Title = string.IsNullOrWhiteSpace(core.DocumentTitle) ? tab.CurrentUrl : core.DocumentTitle;
            tab.TitleBlock.Text = tab.Title;

            if (!IsPrivate && Config.RememberHistory && !InternalUris.IsInternal(tab.CurrentUrl))
            {
                Store.UpsertHistory(History, tab.Title, tab.CurrentUrl);
            }

            var host = ExtractHost(tab.CurrentUrl);
            await ContentBlocker.ApplyDynamicStylesAsync(core, EffectiveDarkForHost(host), _customUserCss);

            // Exact-origin autofill
            if (!IsPrivate && Config.RememberPasswords)
            {
                var origin = ExtractOrigin(tab.CurrentUrl);
                var match = Passwords.FirstOrDefault(p => string.Equals(p.Origin, origin, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                {
                    await PasswordAutofill.TryAutofillAsync(core, match.Username, match.Password);
                }
            }

            if (ReferenceEquals(tab, ActiveTab)) SyncToolbar();
        };

        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            OpenTab(e.Uri, switchTo: true);
        };

        core.DownloadStarting += (_, e) =>
        {
            var rec = new DownloadRecord
            {
                Id = _nextDownloadId++,
                Filename = Path.GetFileName(e.ResultFilePath),
                DestPath = e.ResultFilePath,
            };
            Downloads.Insert(0, rec);
            SetStatus($"Downloading {rec.Filename}...");

            var op = e.DownloadOperation;
            op.BytesReceivedChanged += (_, _) =>
            {
                if (op.TotalBytesToReceive is > 0)
                {
                    rec.ProgressPercent = (int)Math.Clamp(op.BytesReceived * 100UL / op.TotalBytesToReceive.Value, 0, 100);
                }
            };
            op.StateChanged += (_, _) =>
            {
                if (op.State == CoreWebView2DownloadState.Completed)
                {
                    rec.ProgressPercent = 100;
                    rec.Finished = true;
                    SetStatus($"Downloaded {rec.Filename}");
                }
                else if (op.State == CoreWebView2DownloadState.Interrupted)
                {
                    rec.Failed = true;
                    rec.ErrorMessage = op.InterruptReason.ToString();
                    SetStatus($"Download failed: {rec.Filename}");
                }
            };
        };

        core.WebMessageReceived += (_, e) => HandlePasswordMessage(e.TryGetWebMessageAsString());

        _ = core.AddScriptToExecuteOnDocumentCreatedAsync(PasswordAutofill.CaptureScript);
        if (!string.IsNullOrWhiteSpace(_customUserJs))
        {
            _ = core.AddScriptToExecuteOnDocumentCreatedAsync(_customUserJs);
        }
    }

    private void HandlePasswordMessage(string json)
    {
        if (IsPrivate || !Config.RememberPasswords || string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.GetProperty("type").GetString() != "capture") return;

            var origin = root.GetProperty("origin").GetString() ?? string.Empty;
            var user = root.GetProperty("username").GetString() ?? string.Empty;
            var pass = root.GetProperty("password").GetString() ?? string.Empty;
            if (string.IsNullOrEmpty(origin) || string.IsNullOrEmpty(pass)) return;
            if (NeverSaveOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase)) return;

            var existing = Passwords.FirstOrDefault(p =>
                string.Equals(p.Origin, origin, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(p.Username, user, StringComparison.OrdinalIgnoreCase));
            if (existing is not null && existing.Password == pass) return;

            _pendingOrigin = origin;
            _pendingUser = user;
            _pendingSecret = pass;
            PasswordPromptLabel.Text = existing is null
                ? $"Save login for {origin} ({(string.IsNullOrEmpty(user) ? "no username" : user)})?"
                : $"Update password for {origin} ({user})?";
            PasswordPromptBar.Visibility = Visibility.Visible;
        }
        catch { }
    }

    private void SavePasswordConfirm_Click(object sender, RoutedEventArgs e)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var existing = Passwords.FirstOrDefault(p =>
            string.Equals(p.Origin, _pendingOrigin, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(p.Username, _pendingUser, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            existing.Password = _pendingSecret;
            existing.UpdatedAt = now;
        }
        else
        {
            Passwords.Add(new PasswordEntry
            {
                Origin = _pendingOrigin,
                Username = _pendingUser,
                Password = _pendingSecret,
                UpdatedAt = now,
            });
        }

        Store.SavePasswords(Passwords);
        PasswordPromptBar.Visibility = Visibility.Collapsed;
        SetStatus($"Password saved for {_pendingOrigin}");
    }

    private void NeverSavePassword_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_pendingOrigin))
        {
            NeverSaveOrigins.Add(_pendingOrigin);
            Store.AddNeverSaveOrigin(_pendingOrigin);
        }
        PasswordPromptBar.Visibility = Visibility.Collapsed;
    }

    private void DismissPasswordPrompt_Click(object sender, RoutedEventArgs e) =>
        PasswordPromptBar.Visibility = Visibility.Collapsed;

    public SitePref? FindSitePref(string host) =>
        string.IsNullOrWhiteSpace(host)
            ? null
            : SitePrefs.FirstOrDefault(p => string.Equals(p.Host, host, StringComparison.OrdinalIgnoreCase));

    public SitePref UpsertSitePref(string host)
    {
        var pref = FindSitePref(host);
        if (pref is null)
        {
            pref = new SitePref { Host = host };
            SitePrefs.Add(pref);
        }
        return pref;
    }

    public bool EffectiveShieldForHost(string host)
    {
        var pref = FindSitePref(host);
        return pref?.ShieldMode switch { 0 => false, 1 => true, _ => Config.ShieldEnabled };
    }

    public bool EffectiveDarkForHost(string host)
    {
        var pref = FindSitePref(host);
        return pref?.DarkMode switch { 0 => false, 1 => true, _ => Config.ForceDark };
    }

    public double EffectiveZoomForHost(string host) =>
        FindSitePref(host)?.ZoomLevel ?? 1.0;

    public void ApplySitePrefsToTab(BrowserTabState tab)
    {
        if (tab.WebView?.CoreWebView2 is null || InternalUris.IsInternal(tab.CurrentUrl)) return;
        var host = ExtractHost(tab.CurrentUrl);
        tab.WebView.ZoomFactor = EffectiveZoomForHost(host);
        _ = ContentBlocker.ApplyDynamicStylesAsync(tab.WebView.CoreWebView2, EffectiveDarkForHost(host), _customUserCss);
    }

    public void SetActiveTabZoom(double zoom)
    {
        var tab = ActiveTab;
        if (tab?.WebView is null || InternalUris.IsInternal(tab.CurrentUrl)) return;
        var clamped = Math.Clamp(zoom, 0.3, 3.0);
        tab.WebView.ZoomFactor = clamped;

        var host = ExtractHost(tab.CurrentUrl);
        if (!IsPrivate && !string.IsNullOrEmpty(host))
        {
            UpsertSitePref(host).ZoomLevel = clamped;
            Store.SaveSitePrefs(SitePrefs);
        }
        SetStatus($"Zoom: {Math.Round(clamped * 100)}%");
    }

    public void SuspendTab(BrowserTabState tab)
    {
        if (ReferenceEquals(tab, ActiveTab) || tab.Pinned || InternalUris.IsInternal(tab.CurrentUrl) || tab.Suspended)
            return;

        tab.SuspendedUrl = tab.CurrentUrl;
        tab.Suspended = true;
        tab.WebView?.Dispose();
        tab.WebView = null;
        tab.WebViewInitialized = false;
        tab.Container.Children.Clear();
        tab.TitleBlock.Text = "💤 " + ExtractHost(tab.SuspendedUrl);
    }

    public void SleepAllBackgroundTabs()
    {
        int slept = 0;
        foreach (var tab in _tabs)
        {
            if (!ReferenceEquals(tab, ActiveTab) && !tab.Pinned && !InternalUris.IsInternal(tab.CurrentUrl) && !tab.Suspended)
            {
                SuspendTab(tab);
                slept++;
            }
        }
        SetStatus($"Slept {slept} background tab(s)");
        RefreshMemoryStats();
    }

    private void HibernateIdleTabs()
    {
        if (Config.HibernateMinutes <= 0) return;
        var cutoff = TimeSpan.FromMinutes(Config.HibernateMinutes);
        var now = DateTime.UtcNow;
        foreach (var tab in _tabs)
        {
            if (!ReferenceEquals(tab, ActiveTab) && !tab.Pinned && !tab.Suspended &&
                !InternalUris.IsInternal(tab.CurrentUrl) && now - tab.LastActiveUtc >= cutoff)
            {
                SuspendTab(tab);
            }
        }
    }

    public void RebuildBookmarksBar()
    {
        BookmarksBarPanel.Children.Clear();
        foreach (var bm in Bookmarks)
        {
            var btn = new Button
            {
                Content = bm.Title,
                Style = (Style)FindResource("ToolbarButtonStyle"),
                FontSize = 12,
                Padding = new Thickness(8, 3, 8, 3),
                ToolTip = bm.Url,
            };
            btn.Click += (_, _) =>
            {
                if (ActiveTab is not null) LoadUserInput(ActiveTab, bm.Url);
            };
            BookmarksBarPanel.Children.Add(btn);
        }
    }

    public void SyncToolbar()
    {
        var tab = ActiveTab;
        if (tab is null) return;

        _suppressUrlEvents = true;
        UrlTextBox.Text = tab.CurrentUrl;
        _suppressUrlEvents = false;

        bool isBookmarked = Bookmarks.Any(b => string.Equals(b.Url, tab.CurrentUrl, StringComparison.OrdinalIgnoreCase));
        BookmarkStarButton.Content = isBookmarked ? "★" : "☆";

        SiteInfoButton.Content = tab.CurrentUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? "HTTPS"
            : tab.CurrentUrl.StartsWith("panda://", StringComparison.OrdinalIgnoreCase)
                ? "Local"
                : "HTTP";

        Title = IsPrivate ? $"{tab.Title} — Panda Private" : $"{tab.Title} — Panda Browser";
    }

    public void SetStatus(string msg) => StatusLabel.Text = msg;

    private void RefreshMemoryStats()
    {
        CachedMem = Store.SampleMemoryStats();
        RamLabel.Text = $"RAM: {CachedMem.TotalMegabytes:F1} MB ({CachedMem.WebProcessCount} proc)";
    }

    public void GoBackActiveTab()
    {
        var tab = ActiveTab;
        if (tab is null) return;

        if (!string.IsNullOrEmpty(tab.InternalUri)) return;
        if (tab.WebView?.CoreWebView2?.CanGoBack == true)
        {
            tab.WebView.CoreWebView2.GoBack();
        }
        else if (!string.IsNullOrEmpty(tab.PreviousInternalUri))
        {
            ShowInternalPage(tab, tab.PreviousInternalUri);
        }
    }

    public void GoForwardActiveTab()
    {
        var tab = ActiveTab;
        if (tab?.WebView?.CoreWebView2?.CanGoForward == true)
        {
            tab.WebView.CoreWebView2.GoForward();
        }
    }

    public void ReloadActiveTab(bool hard = false)
    {
        var tab = ActiveTab;
        if (tab is null) return;
        if (!string.IsNullOrEmpty(tab.InternalUri))
        {
            ShowInternalPage(tab, tab.InternalUri);
            return;
        }
        if (tab.WebView?.CoreWebView2 is null) return;
        if (hard)
            tab.WebView.CoreWebView2.ExecuteScriptAsync("location.reload(true)");
        else
            tab.WebView.CoreWebView2.Reload();
    }

    public void ToggleBookmarkActiveTab()
    {
        var tab = ActiveTab;
        if (tab is null || InternalUris.IsInternal(tab.CurrentUrl)) return;

        int existing = Bookmarks.FindIndex(b => string.Equals(b.Url, tab.CurrentUrl, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
        {
            Bookmarks.RemoveAt(existing);
            SetStatus("Bookmark removed");
        }
        else
        {
            Bookmarks.Add(new BookmarkItem { Title = tab.Title, Url = tab.CurrentUrl, Pinned = true });
            SetStatus("Bookmarked " + tab.Title);
        }

        if (!IsPrivate) Store.SaveBookmarks(Bookmarks);
        RebuildBookmarksBar();
        SyncToolbar();
    }

    public void ToggleShield()
    {
        Config.ShieldEnabled = !Config.ShieldEnabled;
        ShieldToggle.IsChecked = Config.ShieldEnabled;
        if (!IsPrivate) Store.SaveConfig(Config);
        SetStatus($"Ad & Tracker Shield: {(Config.ShieldEnabled ? "ON" : "OFF")}");
    }

    public void ToggleDark()
    {
        Config.ForceDark = !Config.ForceDark;
        DarkToggle.IsChecked = Config.ForceDark;
        if (!IsPrivate) Store.SaveConfig(Config);
        foreach (var tab in _tabs) ApplySitePrefsToTab(tab);
        SetStatus($"Force Dark Mode: {(Config.ForceDark ? "ON" : "OFF")}");
    }

    public void PrintActiveTab()
    {
        if (ActiveTab?.WebView?.CoreWebView2 is { } core)
        {
            core.ShowPrintUI(CoreWebView2PrintDialogKind.Browser);
        }
    }

    public async Task ClearBrowsingDataAsync(TimeSpan? maxAge, bool history, bool cache, bool cookies)
    {
        if (history)
        {
            if (maxAge is null)
            {
                History.Clear();
                Store.ClearHistory();
            }
            else
            {
                var cutoff = DateTimeOffset.UtcNow.Subtract(maxAge.Value).ToUnixTimeSeconds();
                Store.ClearHistorySince(History, cutoff);
            }
        }

        if ((cache || cookies) && ActiveTab?.WebView?.CoreWebView2?.Profile is { } profile)
        {
            CoreWebView2BrowsingDataKinds kinds = 0;
            if (cache) kinds |= CoreWebView2BrowsingDataKinds.DiskCache | CoreWebView2BrowsingDataKinds.CacheStorage;
            if (cookies) kinds |= CoreWebView2BrowsingDataKinds.Cookies | CoreWebView2BrowsingDataKinds.LocalStorage | CoreWebView2BrowsingDataKinds.IndexedDb;

            var start = maxAge is null ? DateTime.UnixEpoch : DateTime.UtcNow.Subtract(maxAge.Value);
            await profile.ClearBrowsingDataAsync(kinds, start, DateTime.UtcNow);
        }

        SetStatus("Selected browsing data cleared");
    }

    public async Task ClearCurrentSiteDataAsync(string host)
    {
        if (ActiveTab?.WebView?.CoreWebView2 is not { } core || string.IsNullOrEmpty(host)) return;
        var cookies = await core.CookieManager.GetCookiesAsync($"https://{host}");
        foreach (var cookie in cookies)
        {
            core.CookieManager.DeleteCookie(cookie);
        }
        SetStatus($"Cleared cookies for {host}");
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        bool alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);

        if (e.Key == Key.F5) { ReloadActiveTab(ctrl || shift); e.Handled = true; return; }
        if (e.Key == Key.F12) { ActiveTab?.WebView?.CoreWebView2?.OpenDevToolsWindow(); e.Handled = true; return; }
        if (e.Key == Key.Escape) { FindBar.Visibility = Visibility.Collapsed; AutocompletePopup.IsOpen = false; return; }

        if (alt && e.SystemKey == Key.Left) { GoBackActiveTab(); e.Handled = true; return; }
        if (alt && e.SystemKey == Key.Right) { GoForwardActiveTab(); e.Handled = true; return; }

        if (!ctrl) return;

        if (shift)
        {
            switch (e.Key)
            {
                case Key.T: ReopenClosedTab(); e.Handled = true; break;
                case Key.N: App.OpenBrowserWindow(Config.HomeUrl, isPrivate: true); e.Handled = true; break;
                case Key.S: SleepAllBackgroundTabs(); e.Handled = true; break;
                case Key.P: BrowserDialogs.ShowCommandPalette(this); e.Handled = true; break;
                case Key.B: ToggleShield(); e.Handled = true; break;
                case Key.O: if (ActiveTab is not null) ShowInternalPage(ActiveTab, InternalUris.Bookmarks); e.Handled = true; break;
                case Key.K: if (ActiveTab is not null) ShowInternalPage(ActiveTab, InternalUris.Passwords); e.Handled = true; break;
                case Key.R: ReloadActiveTab(hard: true); e.Handled = true; break;
                case Key.Tab: CycleTab(-1); e.Handled = true; break;
            }
            return;
        }

        switch (e.Key)
        {
            case Key.T: OpenTab(Config.HomeUrl, switchTo: true); e.Handled = true; break;
            case Key.W: if (ActiveTab is not null) CloseTab(ActiveTab); e.Handled = true; break;
            case Key.L:
            case Key.K: UrlTextBox.Focus(); UrlTextBox.SelectAll(); e.Handled = true; break;
            case Key.R: ReloadActiveTab(); e.Handled = true; break;
            case Key.F: FindBar.Visibility = Visibility.Visible; FindTextBox.Focus(); FindTextBox.SelectAll(); e.Handled = true; break;
            case Key.D: ToggleBookmarkActiveTab(); e.Handled = true; break;
            case Key.H: if (ActiveTab is not null) ShowInternalPage(ActiveTab, InternalUris.History); e.Handled = true; break;
            case Key.P: PrintActiveTab(); e.Handled = true; break;
            case Key.B: ToggleBookmarksBar(); e.Handled = true; break;
            case Key.M: if (ActiveTab?.WebView?.CoreWebView2 is { } core) _ = ContentBlocker.TriggerReaderModeAsync(core); e.Handled = true; break;
            case Key.OemComma: BrowserDialogs.ShowPreferences(this); e.Handled = true; break;
            case Key.OemPlus:
            case Key.Add: SetActiveTabZoom((ActiveTab?.WebView?.ZoomFactor ?? 1.0) + 0.1); e.Handled = true; break;
            case Key.OemMinus:
            case Key.Subtract: SetActiveTabZoom((ActiveTab?.WebView?.ZoomFactor ?? 1.0) - 0.1); e.Handled = true; break;
            case Key.D0:
            case Key.NumPad0: SetActiveTabZoom(1.0); e.Handled = true; break;
            case Key.Tab: CycleTab(1); e.Handled = true; break;
        }
    }

    private void CycleTab(int delta)
    {
        if (_tabs.Count <= 1) return;
        int idx = BrowserTabs.SelectedIndex;
        int next = (idx + delta + _tabs.Count) % _tabs.Count;
        BrowserTabs.SelectedIndex = next;
    }

    public void ToggleBookmarksBar()
    {
        Config.ShowBookmarksBar = !Config.ShowBookmarksBar;
        BookmarksBarBorder.Visibility = Config.ShowBookmarksBar ? Visibility.Visible : Visibility.Collapsed;
        if (!IsPrivate) Store.SaveConfig(Config);
    }

    private void Window_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.XButton1) { GoBackActiveTab(); e.Handled = true; }
        else if (e.ChangedButton == MouseButton.XButton2) { GoForwardActiveTab(); e.Handled = true; }
    }

    private void BrowserTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var tab = ActiveTab;
        if (tab is null) return;
        tab.LastActiveUtc = DateTime.UtcNow;

        if (tab.Suspended && !string.IsNullOrEmpty(tab.SuspendedUrl))
        {
            var url = tab.SuspendedUrl;
            tab.Suspended = false;
            tab.SuspendedUrl = null;
            LoadUserInput(tab, url);
            return;
        }

        SyncToolbar();
    }

    private void UrlTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ActiveTab is not null)
        {
            AutocompletePopup.IsOpen = false;
            LoadUserInput(ActiveTab, UrlTextBox.Text);
            e.Handled = true;
        }
    }

    private void UrlTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUrlEvents || !UrlTextBox.IsFocused) return;
        var q = UrlTextBox.Text.Trim();
        if (q.Length < 2)
        {
            AutocompletePopup.IsOpen = false;
            return;
        }

        var suggestions = Bookmarks.Select(b => b.Url)
            .Concat(History.OrderByDescending(h => h.Timestamp).Select(h => h.Url))
            .Where(u => u.Contains(q, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .ToList();

        AutocompleteList.ItemsSource = suggestions;
        AutocompletePopup.IsOpen = suggestions.Count > 0;
    }

    private void AutocompleteList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (AutocompleteList.SelectedItem is string url && ActiveTab is not null)
        {
            AutocompletePopup.IsOpen = false;
            LoadUserInput(ActiveTab, url);
        }
    }

    private void FindTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) FindNext_Click(sender, e);
    }

    private void FindNext_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveTab?.WebView?.CoreWebView2 is { } core && !string.IsNullOrEmpty(FindTextBox.Text))
        {
            var q = JsonSerializer.Serialize(FindTextBox.Text);
            _ = core.ExecuteScriptAsync($"window.find({q}, false, false, true);");
        }
    }

    private void FindPrev_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveTab?.WebView?.CoreWebView2 is { } core && !string.IsNullOrEmpty(FindTextBox.Text))
        {
            var q = JsonSerializer.Serialize(FindTextBox.Text);
            _ = core.ExecuteScriptAsync($"window.find({q}, false, true, true);");
        }
    }

    private void FindClose_Click(object sender, RoutedEventArgs e) => FindBar.Visibility = Visibility.Collapsed;

    private void BackButton_Click(object sender, RoutedEventArgs e) => GoBackActiveTab();
    private void ForwardButton_Click(object sender, RoutedEventArgs e) => GoForwardActiveTab();
    private void ReloadButton_Click(object sender, RoutedEventArgs e) => ReloadActiveTab();
    private void HomeButton_Click(object sender, RoutedEventArgs e) { if (ActiveTab is not null) LoadUserInput(ActiveTab, Config.HomeUrl); }
    private void NewTabButton_Click(object sender, RoutedEventArgs e) => OpenTab(Config.HomeUrl, switchTo: true);
    private void ShieldToggle_Click(object sender, RoutedEventArgs e) => ToggleShield();
    private void DarkToggle_Click(object sender, RoutedEventArgs e) => ToggleDark();
    private void PasswordsButton_Click(object sender, RoutedEventArgs e) { if (ActiveTab is not null) ShowInternalPage(ActiveTab, InternalUris.Passwords); }
    private void SiteInfoButton_Click(object sender, RoutedEventArgs e) => BrowserDialogs.ShowSiteInfo(this);
    private void BookmarkStarButton_Click(object sender, RoutedEventArgs e) => ToggleBookmarkActiveTab();
    private void DownloadsButton_Click(object sender, RoutedEventArgs e) => BrowserDialogs.ShowDownloads(this);
    private void MenuButton_Click(object sender, RoutedEventArgs e) => BrowserDialogs.ShowCommandPalette(this);

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _memoryTimer.Stop();
        _hibernateTimer.Stop();

        if (!IsPrivate && Config.RestoreSession)
        {
            var session = _tabs.Select(t => new SessionTab
            {
                Title = t.Title,
                Url = t.Suspended && !string.IsNullOrEmpty(t.SuspendedUrl) ? t.SuspendedUrl : t.CurrentUrl,
                Pinned = t.Pinned,
            }).ToList();
            Store.SaveSession(session);
        }

        foreach (var tab in _tabs)
        {
            tab.WebView?.Dispose();
        }

        if (IsPrivate && !string.IsNullOrEmpty(_privateTempFolder))
        {
            try
            {
                if (Directory.Exists(_privateTempFolder))
                    Directory.Delete(_privateTempFolder, recursive: true);
            }
            catch { }
        }
    }

    public static string ExtractHost(string uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var u) ? u.Host : string.Empty;

    public static string ExtractOrigin(string uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var u) ? $"{u.Scheme}://{u.Authority}" : string.Empty;

    public static string FormatTimestamp(long epochSeconds)
    {
        if (epochSeconds <= 0) return string.Empty;
        return DateTimeOffset.FromUnixTimeSeconds(epochSeconds).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    }
}
