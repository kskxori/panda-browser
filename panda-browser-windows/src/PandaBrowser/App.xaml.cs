using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using PandaBrowser.Engine;
using PandaBrowser.UI;

namespace PandaBrowser;

public partial class App : Application
{
    public const string AppVersion = "2.02.00-windows";

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int dwProcessId);

    private const int AttachParentProcess = -1;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var args = e.Args;
        if (args.Length >= 1)
        {
            var cmd = args[0];
            if (cmd is "--version" or "-v")
            {
                WriteCli($"panda-browser {AppVersion}");
                Shutdown(0);
                return;
            }

            if (cmd is "--help" or "-h" or "--info")
            {
                WriteCli(
                    $"Panda Browser {AppVersion} (.NET 8 + WPF + WebView2)\n" +
                    "Usage:\n" +
                    "  PandaBrowser.exe [url]                Open GUI window\n" +
                    "  PandaBrowser.exe --private [url]      Open Private/Incognito window\n" +
                    "  PandaBrowser.exe --headless <input>   Scan HTML string, file, or URL\n" +
                    "  PandaBrowser.exe --cdp [port]         Run CDP discovery HTTP server\n" +
                    "  PandaBrowser.exe --version            Print version\n" +
                    "  PandaBrowser.exe --help               Print this help"
                );
                Shutdown(0);
                return;
            }

            if (cmd == "--headless")
            {
                if (args.Length < 2)
                {
                    WriteCli("Usage: PandaBrowser.exe --headless <url-file-or-html>");
                    Shutdown(1);
                    return;
                }

                await RunHeadlessAsync(args[1]);
                Shutdown(0);
                return;
            }

            if (cmd == "--cdp")
            {
                int port = 9222;
                if (args.Length >= 2 && int.TryParse(args[1], out var parsed) && parsed > 0 && parsed <= 65535)
                {
                    port = parsed;
                }

                AttachConsole(AttachParentProcess);
                using var cts = new CancellationTokenSource();
                Console.CancelKeyPress += (_, ev) =>
                {
                    ev.Cancel = true;
                    cts.Cancel();
                };
                Console.WriteLine($"CDP discovery endpoint listening on http://127.0.0.1:{port}/json/version");
                var cdp = new CdpServer(port, AppVersion);
                await cdp.RunAsync(cts.Token);
                Shutdown(0);
                return;
            }

            if (cmd == "--private")
            {
                var url = args.Length >= 2 ? args[1] : null;
                OpenBrowserWindow(url, isPrivate: true);
                return;
            }

            if (LooksLikeTarget(cmd))
            {
                OpenBrowserWindow(cmd, isPrivate: false);
                return;
            }
        }

        OpenBrowserWindow(initialUrl: null, isPrivate: false);
    }

    public static MainWindow OpenBrowserWindow(string? initialUrl, bool isPrivate)
    {
        var window = new MainWindow(initialUrl, isPrivate);
        window.Show();
        return window;
    }

    private static bool LooksLikeTarget(string arg)
    {
        if (string.IsNullOrEmpty(arg) || arg[0] is '<' or '-') return false;
        if (arg.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            arg.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            arg.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
            arg.StartsWith("panda://", StringComparison.OrdinalIgnoreCase) ||
            arg.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
            File.Exists(arg))
        {
            return true;
        }

        return !arg.Contains(' ') &&
               (arg.Contains('.') || arg.StartsWith("localhost", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task RunHeadlessAsync(string target)
    {
        string html;
        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"PandaBrowser/{AppVersion}");
            html = await http.GetStringAsync(target);
        }
        else if (File.Exists(target))
        {
            html = await File.ReadAllTextAsync(target);
        }
        else
        {
            html = target;
        }

        var result = HtmlScanner.ParseDocument(html);
        WriteCli(
            $"Title:   {result.Title}\n" +
            $"Links:   {result.LinkCount}\n" +
            $"Scripts: {result.ScriptCount}\n" +
            $"Time:    {result.ParseMicroseconds} us\n" +
            $"Text:    {result.Text}"
        );
    }

    private static void WriteCli(string text)
    {
        if (AttachConsole(AttachParentProcess))
        {
            Console.WriteLine(text);
        }
        else
        {
            MessageBox.Show(text, "Panda Browser", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
