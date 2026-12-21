using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PandaBrowser.Installer;

public sealed class InstallOptions
{
    public required string InstallDirectory { get; init; }
    public bool CreateDesktopShortcut { get; init; } = true;
    public bool CreateStartMenuShortcut { get; init; } = true;
    public bool CheckWebView2Runtime { get; init; } = true;
    public bool RegisterUninstaller { get; init; } = true;
    public bool OfferDefaultBrowser { get; init; }
    public bool LaunchAfterInstall { get; init; } = true;
}

public readonly record struct InstallProgress(int Percent, string StepLabel, string Detail);

public static class InstallEngine
{
    private const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PandaBrowser";
    private const string WebView2ClientGuid = "{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
    private const string WebView2BootstrapperUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

    public static async Task<string> InstallAsync(InstallOptions options, IProgress<InstallProgress> progress)
    {
        var installDir = options.InstallDirectory.TrimEnd('\\', '/');
        progress.Report(new InstallProgress(6, "Checking system requirements…", "Verifying Windows 10/11 & WebView2 Runtime"));
        await Task.Delay(150);

        if (options.CheckWebView2Runtime && !IsWebView2Installed())
        {
            await TryInstallWebView2BootstrapperAsync(progress);
        }

        // Locate bundled "app" folder next to PandaBrowserSetup.exe
        var sourceDir = Path.Combine(AppContext.BaseDirectory, "app");
        if (!Directory.Exists(sourceDir))
        {
            throw new DirectoryNotFoundException(
                "Could not find the bundled 'app' folder next to PandaBrowserSetup.exe. Please extract the entire ZIP archive before running setup.");
        }

        Directory.CreateDirectory(installDir);
        var files = Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories);
        long totalBytes = 0;

        for (int i = 0; i < files.Length; i++)
        {
            var src = files[i];
            var rel = Path.GetRelativePath(sourceDir, src);
            var dst = Path.Combine(installDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);

            totalBytes += new FileInfo(src).Length;
            await Task.Run(() => File.Copy(src, dst, overwrite: true));
            int pct = 15 + (int)((i + 1) * 65.0 / Math.Max(1, files.Length));
            progress.Report(new InstallProgress(pct, "Copying application files…", rel));
        }

        var exePath = Path.Combine(installDir, "PandaBrowser.exe");
        var uninstallerPath = Path.Combine(installDir, "Uninstall.exe");

        // Copy setup executable itself so uninstall works even after the ZIP folder is deleted
        if (!string.IsNullOrEmpty(Environment.ProcessPath) &&
            !string.Equals(Environment.ProcessPath, uninstallerPath, StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(Environment.ProcessPath, uninstallerPath, overwrite: true);
            totalBytes += new FileInfo(uninstallerPath).Length;
        }

        if (options.CreateDesktopShortcut)
        {
            progress.Report(new InstallProgress(84, "Creating Desktop shortcut…", "Panda Browser.lnk"));
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            CreateShortcut(Path.Combine(desktop, "Panda Browser.lnk"), exePath, installDir);
        }

        if (options.CreateStartMenuShortcut)
        {
            progress.Report(new InstallProgress(89, "Creating Start Menu shortcut…", "Programs\\Panda Browser.lnk"));
            var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            CreateShortcut(Path.Combine(programs, "Panda Browser.lnk"), exePath, installDir);
        }

        if (options.RegisterUninstaller)
        {
            progress.Report(new InstallProgress(94, "Registering in Windows Apps…", "Adding clean uninstall entry"));
            RegisterUninstallEntry(installDir, exePath, uninstallerPath, totalBytes);
        }

        if (options.OfferDefaultBrowser)
        {
            progress.Report(new InstallProgress(98, "Registering browser capabilities…", "Ready for Default Apps"));
            RegisterBrowserCapabilities(exePath);
        }

        await Task.Delay(160);
        progress.Report(new InstallProgress(100, "Installation complete", exePath));
        return exePath;
    }

    public static void Uninstall(string installDir)
    {
        try
        {
            var cleanDir = installDir.TrimEnd('\\', '/');
            var desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Panda Browser.lnk");
            var startLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Panda Browser.lnk");
            if (File.Exists(desktopLnk)) File.Delete(desktopLnk);
            if (File.Exists(startLnk)) File.Delete(startLnk);

            Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\PandaBrowser", throwOnMissingSubKey: false);
            using var apps = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", writable: true);
            apps?.DeleteValue("PandaBrowser", throwOnMissingValue: false);

            // Schedule self-deletion after the uninstaller process exits
            if (Directory.Exists(cleanDir))
            {
                var psi = new ProcessStartInfo("cmd.exe")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                };
                psi.ArgumentList.Add("/c");
                psi.ArgumentList.Add($"ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"{cleanDir}\"");
                Process.Start(psi);
            }
        }
        catch { }
    }

    private static async Task TryInstallWebView2BootstrapperAsync(IProgress<InstallProgress> progress)
    {
        var tempSetup = Path.Combine(Path.GetTempPath(), "MicrosoftEdgeWebView2Setup.exe");
        try
        {
            progress.Report(new InstallProgress(10, "Downloading WebView2 Runtime…", "Microsoft Evergreen Bootstrapper"));
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
            var data = await http.GetByteArrayAsync(WebView2BootstrapperUrl);
            await File.WriteAllBytesAsync(tempSetup, data);

            progress.Report(new InstallProgress(13, "Installing WebView2 Runtime…", "Completing Windows 10/11 dependency"));
            using var proc = Process.Start(new ProcessStartInfo(tempSetup, "/silent /install")
            {
                UseShellExecute = true,
            });
            if (proc is not null)
            {
                await proc.WaitForExitAsync();
            }
        }
        catch
        {
            // Fallback to opening Microsoft's official installer page if offline or blocked
            Process.Start(new ProcessStartInfo(WebView2BootstrapperUrl) { UseShellExecute = true });
        }
        finally
        {
            try { if (File.Exists(tempSetup)) File.Delete(tempSetup); } catch { }
        }
    }

    private static bool IsWebView2Installed()
    {
        string[] paths =
        [
            $@"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{WebView2ClientGuid}",
            $@"SOFTWARE\Microsoft\EdgeUpdate\Clients\{WebView2ClientGuid}",
        ];

        foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            foreach (var sub in paths)
            {
                using var key = root.OpenSubKey(sub);
                var version = key?.GetValue("pv") as string;
                if (!string.IsNullOrWhiteSpace(version) && version != "0.0.0.0")
                    return true;
            }
        }
        return false;
    }

    private static void RegisterUninstallEntry(string installDir, string exePath, string uninstallerPath, long totalBytes)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKeyPath);
        key.SetValue("DisplayName", "Panda Browser");
        key.SetValue("DisplayVersion", "2.02.00");
        key.SetValue("Publisher", "Panda Browser");
        key.SetValue("DisplayIcon", exePath);
        key.SetValue("InstallLocation", installDir);
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        key.SetValue("EstimatedSize", (int)Math.Max(1, totalBytes / 1024), RegistryValueKind.DWord);
        key.SetValue("UninstallString", $"\"{uninstallerPath}\" --uninstall --target \"{installDir}\"");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    private static void RegisterBrowserCapabilities(string exePath)
    {
        using var cap = Registry.CurrentUser.CreateSubKey(@"Software\PandaBrowser\Capabilities");
        cap.SetValue("ApplicationName", "Panda Browser");
        cap.SetValue("ApplicationDescription", "Lightweight low-RAM Windows web browser.");

        using var urlAssoc = cap.CreateSubKey("URLAssociations");
        urlAssoc.SetValue("http", "PandaBrowserURL");
        urlAssoc.SetValue("https", "PandaBrowserURL");

        using var progId = Registry.CurrentUser.CreateSubKey(@"Software\Classes\PandaBrowserURL\shell\open\command");
        progId.SetValue("", $"\"{exePath}\" \"%1\"");

        using var regApps = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications");
        regApps.SetValue("PandaBrowser", @"Software\PandaBrowser\Capabilities");
    }

    private static void CreateShortcut(string linkPath, string targetPath, string workingDir)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return;

        dynamic? shell = Activator.CreateInstance(shellType);
        if (shell is null) return;

        dynamic? shortcut = null;
        try
        {
            shortcut = shell.CreateShortcut(linkPath);
            shortcut.TargetPath = targetPath;
            shortcut.WorkingDirectory = workingDir;
            shortcut.Description = "Panda Browser";
            shortcut.IconLocation = targetPath;
            shortcut.Save();
        }
        finally
        {
            if (shortcut is not null) Marshal.ReleaseComObject(shortcut);
            Marshal.ReleaseComObject(shell);
        }
    }
}
