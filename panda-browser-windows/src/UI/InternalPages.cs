using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PandaBrowser.Models;

namespace PandaBrowser.UI;

public static class InternalPages
{
    public static FrameworkElement BuildHomeView(MainWindow win, BrowserTabState tab)
    {
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var stack = new StackPanel
        {
            MaxWidth = 820,
            Margin = new Thickness(28, 48, 28, 36),
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        stack.Children.Add(new TextBlock
        {
            Text = "Panda Browser",
            FontSize = 32,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 18),
        });

        // Search row
        var searchGrid = new Grid { Width = 620, Margin = new Thickness(0, 0, 0, 22) };
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var searchBox = new TextBox
        {
            Background = (Brush)win.FindResource("SurfaceBrush"),
            Foreground = (Brush)win.FindResource("TextPrimaryBrush"),
            CaretBrush = (Brush)win.FindResource("TextPrimaryBrush"),
            BorderBrush = (Brush)win.FindResource("BorderBrushSubtle"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 9, 12, 9),
            FontSize = 14,
        };
        searchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) win.LoadUserInput(tab, searchBox.Text);
        };

        var searchBtn = new Button
        {
            Content = "Search",
            Style = (Style)win.FindResource("PrimaryButtonStyle"),
            Margin = new Thickness(8, 0, 0, 0),
        };
        searchBtn.Click += (_, _) => win.LoadUserInput(tab, searchBox.Text);

        Grid.SetColumn(searchBox, 0);
        Grid.SetColumn(searchBtn, 1);
        searchGrid.Children.Add(searchBox);
        searchGrid.Children.Add(searchBtn);
        stack.Children.Add(searchGrid);

        // Quick tiles (up to 8 bookmarks)
        var grid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 20) };
        foreach (var bm in win.Bookmarks.Take(8))
        {
            var tile = new Button
            {
                Margin = new Thickness(5),
                Padding = new Thickness(12),
                Height = 68,
                Background = (Brush)win.FindResource("SurfaceBrush"),
                Foreground = (Brush)win.FindResource("TextPrimaryBrush"),
                BorderBrush = (Brush)win.FindResource("BorderBrushSubtle"),
                BorderThickness = new Thickness(1),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Cursor = Cursors.Hand,
                ToolTip = bm.Url,
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = bm.Title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = bm.Url, FontSize = 11, Foreground = (Brush)win.FindResource("TextMutedBrush"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) },
                    },
                },
            };
            tile.Click += (_, _) => win.LoadUserInput(tab, bm.Url);
            grid.Children.Add(tile);
        }
        stack.Children.Add(grid);

        // Quick internal links
        var quickRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 18) };
        AddQuickButton(quickRow, win, "History", () => win.ShowInternalPage(tab, InternalUris.History));
        AddQuickButton(quickRow, win, "Bookmarks", () => win.ShowInternalPage(tab, InternalUris.Bookmarks));
        AddQuickButton(quickRow, win, "Passwords", () => win.ShowInternalPage(tab, InternalUris.Passwords));
        AddQuickButton(quickRow, win, "Preferences", () => BrowserDialogs.ShowPreferences(win));
        AddQuickButton(quickRow, win, "Command Palette", () => BrowserDialogs.ShowCommandPalette(win));
        stack.Children.Add(quickRow);

        stack.Children.Add(new TextBlock
        {
            Text = $"RAM: {win.CachedMem.TotalMegabytes:F1} MB  ·  Saved Logins: {win.Passwords.Count}  ·  Shield: {(win.Config.ShieldEnabled ? "ON" : "OFF")}  ·  Ctrl+Shift+P Palette",
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            Foreground = (Brush)win.FindResource("TextMutedBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
        });

        scroll.Content = stack;
        return scroll;
    }

    public static FrameworkElement BuildHistoryView(MainWindow win, BrowserTabState tab)
    {
        var root = CreatePageScaffold(win, "Browsing History", out var headerActions, out var bodyPanel);

        var clearBtn = new Button { Content = "Clear Data...", Style = (Style)win.FindResource("ToolbarButtonStyle") };
        clearBtn.Click += (_, _) => BrowserDialogs.ShowClearData(win);
        headerActions.Children.Add(clearBtn);

        var search = CreateSearchBox(win);
        var listPanel = new StackPanel();
        bodyPanel.Children.Add(search);
        bodyPanel.Children.Add(listPanel);

        void Render()
        {
            listPanel.Children.Clear();
            var q = search.Text.Trim();
            var filtered = win.History
                .OrderByDescending(h => h.Timestamp)
                .Where(h => string.IsNullOrEmpty(q) ||
                            h.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                            h.Url.Contains(q, StringComparison.OrdinalIgnoreCase))
                .Take(200);

            foreach (var item in filtered)
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var removeBtn = new Button { Content = "Remove", Style = (Style)win.FindResource("ToolbarButtonStyle"), FontSize = 11 };
                removeBtn.Click += (_, _) =>
                {
                    win.History.Remove(item);
                    if (!win.IsPrivate) win.Store.SaveHistory(win.History);
                    Render();
                };
                DockPanel.SetDock(removeBtn, Dock.Right);
                row.Children.Add(removeBtn);

                var timeTxt = new TextBlock
                {
                    Text = MainWindow.FormatTimestamp(item.Timestamp),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11,
                    Foreground = (Brush)win.FindResource("TextMutedBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(10, 0, 12, 0),
                };
                DockPanel.SetDock(timeTxt, Dock.Right);
                row.Children.Add(timeTxt);

                var openBtn = new Button
                {
                    Style = (Style)win.FindResource("ToolbarButtonStyle"),
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Content = $"{item.Title}  —  {item.Url}",
                };
                openBtn.Click += (_, _) => win.LoadUserInput(tab, item.Url);
                row.Children.Add(openBtn);
                listPanel.Children.Add(row);
            }
        }

        search.TextChanged += (_, _) => Render();
        Render();
        return root;
    }

    public static FrameworkElement BuildBookmarksView(MainWindow win, BrowserTabState tab)
    {
        var root = CreatePageScaffold(win, "Bookmarks", out _, out var bodyPanel);
        var listPanel = new StackPanel();
        bodyPanel.Children.Add(listPanel);

        void Render()
        {
            listPanel.Children.Clear();
            foreach (var bm in win.Bookmarks.ToList())
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var deleteBtn = new Button { Content = "Delete", Style = (Style)win.FindResource("ToolbarButtonStyle"), FontSize = 11 };
                deleteBtn.Click += (_, _) =>
                {
                    win.Bookmarks.Remove(bm);
                    if (!win.IsPrivate) win.Store.SaveBookmarks(win.Bookmarks);
                    win.RebuildBookmarksBar();
                    Render();
                };
                DockPanel.SetDock(deleteBtn, Dock.Right);
                row.Children.Add(deleteBtn);

                var openBtn = new Button
                {
                    Style = (Style)win.FindResource("ToolbarButtonStyle"),
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Content = $"{bm.Title}  —  {bm.Url}",
                };
                openBtn.Click += (_, _) => win.LoadUserInput(tab, bm.Url);
                row.Children.Add(openBtn);
                listPanel.Children.Add(row);
            }
        }

        Render();
        return root;
    }

    public static FrameworkElement BuildPasswordsView(MainWindow win, BrowserTabState tab)
    {
        var root = CreatePageScaffold(win, "Saved Passwords", out _, out var bodyPanel);
        var search = CreateSearchBox(win);
        var listPanel = new StackPanel();
        bodyPanel.Children.Add(search);
        bodyPanel.Children.Add(listPanel);

        void Render()
        {
            listPanel.Children.Clear();
            var q = search.Text.Trim();
            var entries = win.Passwords.Where(p =>
                string.IsNullOrEmpty(q) ||
                p.Origin.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.Username.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

            foreach (var entry in entries)
            {
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                var actions = new StackPanel { Orientation = Orientation.Horizontal };
                bool revealed = false;

                var passTxt = new TextBlock
                {
                    Text = "••••••••",
                    FontFamily = new FontFamily("Consolas"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(12, 0, 12, 0),
                    Foreground = (Brush)win.FindResource("TextMutedBrush"),
                };

                var showBtn = new Button { Content = "Show", Style = (Style)win.FindResource("ToolbarButtonStyle"), FontSize = 11 };
                showBtn.Click += (_, _) =>
                {
                    revealed = !revealed;
                    passTxt.Text = revealed ? entry.Password : "••••••••";
                    showBtn.Content = revealed ? "Hide" : "Show";
                };

                var copyBtn = new Button { Content = "Copy", Style = (Style)win.FindResource("ToolbarButtonStyle"), FontSize = 11 };
                copyBtn.Click += (_, _) =>
                {
                    Clipboard.SetText(entry.Password);
                    win.SetStatus($"Copied password for {entry.Origin}");
                };

                var delBtn = new Button { Content = "Delete", Style = (Style)win.FindResource("ToolbarButtonStyle"), FontSize = 11 };
                delBtn.Click += (_, _) =>
                {
                    win.Passwords.Remove(entry);
                    if (!win.IsPrivate) win.Store.SavePasswords(win.Passwords);
                    Render();
                };

                actions.Children.Add(passTxt);
                actions.Children.Add(showBtn);
                actions.Children.Add(copyBtn);
                actions.Children.Add(delBtn);
                DockPanel.SetDock(actions, Dock.Right);
                row.Children.Add(actions);

                var openBtn = new Button
                {
                    Style = (Style)win.FindResource("ToolbarButtonStyle"),
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Content = $"{entry.Origin}  ·  {entry.Username}",
                };
                openBtn.Click += (_, _) => win.LoadUserInput(tab, entry.Origin);
                row.Children.Add(openBtn);
                listPanel.Children.Add(row);
            }
        }

        search.TextChanged += (_, _) => Render();
        Render();
        return root;
    }

    private static ScrollViewer CreatePageScaffold(
        MainWindow win,
        string heading,
        out StackPanel headerActions,
        out StackPanel bodyPanel)
    {
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var outer = new StackPanel { MaxWidth = 880, Margin = new Thickness(28, 28, 28, 36) };

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        headerActions = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(headerActions, Dock.Right);
        header.Children.Add(headerActions);
        header.Children.Add(new TextBlock
        {
            Text = heading,
            FontSize = 24,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });

        bodyPanel = new StackPanel();
        outer.Children.Add(header);
        outer.Children.Add(bodyPanel);
        scroll.Content = outer;
        return scroll;
    }

    private static TextBox CreateSearchBox(MainWindow win) => new()
    {
        Background = (Brush)win.FindResource("SurfaceBrush"),
        Foreground = (Brush)win.FindResource("TextPrimaryBrush"),
        CaretBrush = (Brush)win.FindResource("TextPrimaryBrush"),
        BorderBrush = (Brush)win.FindResource("BorderBrushSubtle"),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(10, 7, 10, 7),
        Margin = new Thickness(0, 0, 0, 14),
    };

    private static void AddQuickButton(StackPanel row, MainWindow win, string label, Action onClick)
    {
        var btn = new Button
        {
            Content = label,
            Style = (Style)win.FindResource("ToolbarButtonStyle"),
            Margin = new Thickness(4, 0, 4, 0),
        };
        btn.Click += (_, _) => onClick();
        row.Children.Add(btn);
    }
}
