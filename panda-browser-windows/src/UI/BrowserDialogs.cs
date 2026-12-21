using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PandaBrowser.Core;
using PandaBrowser.Models;

namespace PandaBrowser.UI;

public static class BrowserDialogs
{
    public static void ShowCommandPalette(MainWindow win)
    {
        var dlg = CreateDialog(win, "Command Palette", 560, 420);
        var root = new DockPanel { Margin = new Thickness(12) };

        var search = new TextBox
        {
            Background = (Brush)win.FindResource("CanvasBrush"),
            Foreground = (Brush)win.FindResource("TextPrimaryBrush"),
            CaretBrush = (Brush)win.FindResource("TextPrimaryBrush"),
            BorderBrush = (Brush)win.FindResource("BorderBrushSubtle"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 8),
        };
        DockPanel.SetDock(search, Dock.Top);
        root.Children.Add(search);

        var commands = new List<(string Label, Action Run)>
        {
            ("Site Info & Permissions (Padlock)", () => ShowSiteInfo(win)),
            ("Print / Save as PDF (Ctrl+P)", win.PrintActiveTab),
            ("Open Downloads", () => ShowDownloads(win)),
            ("Clear Browsing Data...", () => ShowClearData(win)),
            ("Open Saved Passwords (panda://passwords)", () => { if (win.ActiveTab is not null) win.ShowInternalPage(win.ActiveTab, InternalUris.Passwords); }),
            ("Open History (panda://history)", () => { if (win.ActiveTab is not null) win.ShowInternalPage(win.ActiveTab, InternalUris.History); }),
            ("Open Bookmarks (panda://bookmarks)", () => { if (win.ActiveTab is not null) win.ShowInternalPage(win.ActiveTab, InternalUris.Bookmarks); }),
            ("Open Home (panda://home)", () => { if (win.ActiveTab is not null) win.ShowInternalPage(win.ActiveTab, InternalUris.Home); }),
            ("Sleep All Background Tabs (Free RAM)", win.SleepAllBackgroundTabs),
            ("New Private Window (Zero Disk Storage)", () => App.OpenBrowserWindow(win.Config.HomeUrl, isPrivate: true)),
            ("Toggle Reader Mode", () => { if (win.ActiveTab?.WebView?.CoreWebView2 is { } core) _ = ContentBlocker.TriggerReaderModeAsync(core); }),
            ("Toggle Force Dark Mode", win.ToggleDark),
            ("Toggle Ad & Tracker Shield", win.ToggleShield),
            ("Toggle Bookmarks Bar", win.ToggleBookmarksBar),
            ("Open Preferences", () => ShowPreferences(win)),
        };

        foreach (var bm in win.Bookmarks)
        {
            var url = bm.Url;
            commands.Add(($"Bookmark: {bm.Title}", () => { if (win.ActiveTab is not null) win.LoadUserInput(win.ActiveTab, url); }));
        }

        var list = new ListBox
        {
            Background = (Brush)win.FindResource("SurfaceBrush"),
            Foreground = (Brush)win.FindResource("TextPrimaryBrush"),
            BorderThickness = new Thickness(0),
        };

        void Refresh()
        {
            var q = search.Text.Trim();
            list.Items.Clear();
            foreach (var c in commands.Where(x => string.IsNullOrEmpty(q) || x.Label.Contains(q, StringComparison.OrdinalIgnoreCase)))
            {
                list.Items.Add(new ListBoxItem { Content = c.Label, Tag = c.Run, Padding = new Thickness(8, 6, 8, 6) });
            }
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }

        void ExecuteSelected()
        {
            if (list.SelectedItem is ListBoxItem { Tag: Action run })
            {
                dlg.Close();
                run();
            }
        }

        search.TextChanged += (_, _) => Refresh();
        search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) ExecuteSelected();
            else if (e.Key == Key.Escape) dlg.Close();
        };
        list.MouseDoubleClick += (_, _) => ExecuteSelected();

        root.Children.Add(list);
        dlg.Content = root;
        Refresh();
        search.Focus();
        dlg.ShowDialog();
    }

    public static void ShowPreferences(MainWindow win)
    {
        var dlg = CreateDialog(win, "Preferences", 480, 500);
        var panel = new StackPanel { Margin = new Thickness(18) };

        var engineBox = AddEnumCombo(panel, "Search Engine", win.Config.SearchEngine);
        var cacheBox = AddEnumCombo(panel, "Cache & Memory Profile", win.Config.CacheProfile);
        var gpuBox = AddEnumCombo(panel, "GPU Policy", win.Config.GpuPolicy);
        var uaBox = AddEnumCombo(panel, "User-Agent Preset", win.Config.UaPreset);

        var hibernateBox = new TextBox
        {
            Text = win.Config.HibernateMinutes.ToString(),
            Margin = new Thickness(0, 4, 0, 12),
            Padding = new Thickness(8, 5, 8, 5),
        };
        panel.Children.Add(new TextBlock { Text = "Hibernate idle tabs after (minutes, 0 = off):", Foreground = (Brush)win.FindResource("TextMutedBrush") });
        panel.Children.Add(hibernateBox);

        var restoreCheck = AddCheck(panel, "Restore previous session on startup", win.Config.RestoreSession);
        var historyCheck = AddCheck(panel, "Remember browsing history", win.Config.RememberHistory);
        var passCheck = AddCheck(panel, "Remember passwords (encrypted local vault)", win.Config.RememberPasswords);
        var bmBarCheck = AddCheck(panel, "Show bookmarks bar", win.Config.ShowBookmarksBar);

        var saveBtn = new Button { Content = "Save Preferences", Style = (Style)win.FindResource("PrimaryButtonStyle"), Margin = new Thickness(0, 14, 0, 0) };
        saveBtn.Click += (_, _) =>
        {
            win.Config.SearchEngine = (SearchEngine)engineBox.SelectedIndex;
            win.Config.CacheProfile = (CacheProfile)cacheBox.SelectedIndex;
            win.Config.GpuPolicy = (GpuPolicy)gpuBox.SelectedIndex;
            win.Config.UaPreset = (UserAgentPreset)uaBox.SelectedIndex;
            win.Config.HibernateMinutes = int.TryParse(hibernateBox.Text, out var hm) ? Math.Max(0, hm) : 5;
            win.Config.RestoreSession = restoreCheck.IsChecked == true;
            win.Config.RememberHistory = historyCheck.IsChecked == true;
            win.Config.RememberPasswords = passCheck.IsChecked == true;
            win.Config.ShowBookmarksBar = bmBarCheck.IsChecked == true;

            if (!win.IsPrivate) win.Store.SaveConfig(win.Config);
            win.BookmarksBarBorder.Visibility = win.Config.ShowBookmarksBar ? Visibility.Visible : Visibility.Collapsed;
            win.SetStatus("Preferences saved");
            dlg.Close();
        };
        panel.Children.Add(saveBtn);

        dlg.Content = new ScrollViewer { Content = panel };
        dlg.ShowDialog();
    }

    public static void ShowSiteInfo(MainWindow win)
    {
        var tab = win.ActiveTab;
        if (tab is null) return;
        var host = MainWindow.ExtractHost(tab.CurrentUrl);
        if (string.IsNullOrEmpty(host))
        {
            win.SetStatus("Internal panda:// page — no external site permissions");
            return;
        }

        var dlg = CreateDialog(win, $"Site Info — {host}", 380, 310);
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock
        {
            Text = tab.CurrentUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "Connection: HTTPS (Encrypted)" : "Connection: HTTP (Not Encrypted)",
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 12),
        });

        var pref = win.FindSitePref(host) ?? new SitePref { Host = host };
        var shieldBox = AddModeCombo(panel, "Ad & Tracker Shield", pref.ShieldMode);
        var darkBox = AddModeCombo(panel, "Force Dark Mode", pref.DarkMode);

        var clearBtn = new Button { Content = "Clear Cookies for This Site", Style = (Style)win.FindResource("ToolbarButtonStyle"), Margin = new Thickness(0, 10, 0, 8) };
        clearBtn.Click += async (_, _) => await win.ClearCurrentSiteDataAsync(host);
        panel.Children.Add(clearBtn);

        var saveBtn = new Button { Content = "Apply", Style = (Style)win.FindResource("PrimaryButtonStyle") };
        saveBtn.Click += (_, _) =>
        {
            var p = win.UpsertSitePref(host);
            p.ShieldMode = shieldBox.SelectedIndex - 1;
            p.DarkMode = darkBox.SelectedIndex - 1;
            if (!win.IsPrivate) win.Store.SaveSitePrefs(win.SitePrefs);
            win.ApplySitePrefsToTab(tab);
            dlg.Close();
        };
        panel.Children.Add(saveBtn);

        dlg.Content = panel;
        dlg.ShowDialog();
    }

    public static void ShowClearData(MainWindow win)
    {
        var dlg = CreateDialog(win, "Clear Browsing Data", 380, 290);
        var panel = new StackPanel { Margin = new Thickness(18) };

        panel.Children.Add(new TextBlock { Text = "Time range:", Foreground = (Brush)win.FindResource("TextMutedBrush") });
        var rangeBox = new ComboBox { Margin = new Thickness(0, 4, 0, 12) };
        rangeBox.Items.Add("Last Hour");
        rangeBox.Items.Add("Last 24 Hours");
        rangeBox.Items.Add("All Time");
        rangeBox.SelectedIndex = 2;
        panel.Children.Add(rangeBox);

        var histCheck = AddCheck(panel, "Browsing history", true);
        var cacheCheck = AddCheck(panel, "Cached files & images", true);
        var cookieCheck = AddCheck(panel, "Cookies & site storage", false);

        var btn = new Button { Content = "Clear Data", Style = (Style)win.FindResource("PrimaryButtonStyle"), Margin = new Thickness(0, 12, 0, 0) };
        btn.Click += async (_, _) =>
        {
            TimeSpan? maxAge = rangeBox.SelectedIndex switch
            {
                0 => TimeSpan.FromHours(1),
                1 => TimeSpan.FromHours(24),
                _ => null,
            };
            await win.ClearBrowsingDataAsync(maxAge, histCheck.IsChecked == true, cacheCheck.IsChecked == true, cookieCheck.IsChecked == true);
            dlg.Close();
        };
        panel.Children.Add(btn);

        dlg.Content = panel;
        dlg.ShowDialog();
    }

    public static void ShowDownloads(MainWindow win)
    {
        var dlg = CreateDialog(win, "Downloads", 480, 340);
        var panel = new StackPanel { Margin = new Thickness(16) };

        if (win.Downloads.Count == 0)
        {
            panel.Children.Add(new TextBlock { Text = "No downloads in this session.", Foreground = (Brush)win.FindResource("TextMutedBrush") });
        }
        else
        {
            foreach (var d in win.Downloads)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                var openBtn = new Button { Content = "Show", Style = (Style)win.FindResource("ToolbarButtonStyle") };
                openBtn.Click += (_, _) =>
                {
                    if (File.Exists(d.DestPath))
                        Process.Start("explorer.exe", $"/select,\"{d.DestPath}\"");
                };
                DockPanel.SetDock(openBtn, Dock.Right);
                row.Children.Add(openBtn);

                var status = d.Failed ? $"Failed: {d.ErrorMessage}" : d.Finished ? "Completed" : $"{d.ProgressPercent}%";
                row.Children.Add(new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = d.Filename, FontWeight = FontWeights.SemiBold },
                        new TextBlock { Text = status, FontSize = 11, Foreground = (Brush)win.FindResource("TextMutedBrush") },
                    },
                });
                panel.Children.Add(row);
            }
        }

        dlg.Content = new ScrollViewer { Content = panel };
        dlg.ShowDialog();
    }

    private static Window CreateDialog(MainWindow owner, string title, double width, double height) => new()
    {
        Title = title,
        Owner = owner,
        Width = width,
        Height = height,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Background = (Brush)owner.FindResource("SurfaceBrush"),
        Foreground = (Brush)owner.FindResource("TextPrimaryBrush"),
        ResizeMode = ResizeMode.NoResize,
    };

    private static ComboBox AddEnumCombo<TEnum>(StackPanel panel, string label, TEnum current) where TEnum : struct, Enum
    {
        panel.Children.Add(new TextBlock { Text = label, Foreground = Brushes.LightGray, Margin = new Thickness(0, 6, 0, 0) });
        var box = new ComboBox { Margin = new Thickness(0, 4, 0, 6) };
        foreach (var val in Enum.GetNames<TEnum>()) box.Items.Add(val);
        box.SelectedIndex = Convert.ToInt32(current);
        panel.Children.Add(box);
        return box;
    }

    private static ComboBox AddModeCombo(StackPanel panel, string label, int currentMode)
    {
        panel.Children.Add(new TextBlock { Text = label, Foreground = Brushes.LightGray, Margin = new Thickness(0, 6, 0, 0) });
        var box = new ComboBox { Margin = new Thickness(0, 4, 0, 6) };
        box.Items.Add("Global Default");
        box.Items.Add("Force OFF");
        box.Items.Add("Force ON");
        box.SelectedIndex = Math.Clamp(currentMode + 1, 0, 2);
        panel.Children.Add(box);
        return box;
    }

    private static CheckBox AddCheck(StackPanel panel, string label, bool isChecked)
    {
        var cb = new CheckBox { Content = label, IsChecked = isChecked, Foreground = Brushes.WhiteSmoke, Margin = new Thickness(0, 5, 0, 5) };
        panel.Children.Add(cb);
        return cb;
    }
}
