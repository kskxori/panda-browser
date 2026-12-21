using System.Windows;

namespace PandaBrowser.Installer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool uninstallMode = e.Args.Any(a => string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase));
        if (uninstallMode)
        {
            string? targetDir = null;
            int idx = Array.FindIndex(e.Args, a => string.Equals(a, "--target", StringComparison.OrdinalIgnoreCase));
            if (idx >= 0 && idx + 1 < e.Args.Length)
            {
                targetDir = e.Args[idx + 1];
            }
            targetDir ??= AppContext.BaseDirectory;

            var confirm = MessageBox.Show(
                $"Remove Panda Browser from:\n{targetDir}\n\nYour bookmarks and saved passwords in %APPDATA%\\PandaBrowser will remain untouched.",
                "Uninstall Panda Browser",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm == MessageBoxResult.Yes)
            {
                InstallEngine.Uninstall(targetDir);
                MessageBox.Show("Panda Browser has been uninstalled.", "Uninstall Complete", MessageBoxButton.OK, MessageBoxImage.Information);
            }

            Shutdown(0);
            return;
        }

        var window = new InstallerWindow();
        window.Show();
    }
}
