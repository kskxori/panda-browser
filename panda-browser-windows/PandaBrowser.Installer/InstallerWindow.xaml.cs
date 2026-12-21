using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace PandaBrowser.Installer;

public partial class InstallerWindow : Window
{
    private string _installedExePath = string.Empty;
    private bool _isInstalling;
    private bool _launchRequested;

    public InstallerWindow()
    {
        InitializeComponent();
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        InstallPathBox.Text = Path.Combine(localAppData, "Programs", "PandaBrowser");
    }

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose Panda Browser install folder",
            InitialDirectory = Directory.Exists(InstallPathBox.Text)
                ? InstallPathBox.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        };

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            InstallPathBox.Text = dialog.FolderName;
        }
    }

    private async void InstallButton_Click(object sender, RoutedEventArgs e)
    {
        var targetDir = InstallPathBox.Text.Trim().TrimEnd('\\', '/');
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            MessageBox.Show(this, "Please select a valid install folder.", "Panda Browser Setup", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _launchRequested = LaunchAfterCheck.IsChecked == true;
        _isInstalling = true;

        var options = new InstallOptions
        {
            InstallDirectory = targetDir,
            CreateDesktopShortcut = DesktopShortcutCheck.IsChecked == true,
            CreateStartMenuShortcut = StartMenuShortcutCheck.IsChecked == true,
            CheckWebView2Runtime = CheckWebView2Check.IsChecked == true,
            RegisterUninstaller = RegisterUninstallerCheck.IsChecked == true,
            OfferDefaultBrowser = SetDefaultCheck.IsChecked == true,
            LaunchAfterInstall = _launchRequested,
        };

        ConfigurePanel.Visibility = Visibility.Collapsed;
        InstallingPanel.Visibility = Visibility.Visible;

        var progress = new Progress<InstallProgress>(p =>
        {
            InstallProgressBar.Value = p.Percent;
            InstallPercentText.Text = $"{p.Percent}%";
            InstallStepText.Text = p.StepLabel;
            InstallDetailText.Text = p.Detail;
        });

        try
        {
            _installedExePath = await InstallEngine.InstallAsync(options, progress);
            _isInstalling = false;
            InstallingPanel.Visibility = Visibility.Collapsed;
            DonePanel.Visibility = Visibility.Visible;
            DoneSummaryText.Text = $"Installed to {options.InstallDirectory}";
            DefaultAppsButton.Visibility = options.OfferDefaultBrowser ? Visibility.Visible : Visibility.Collapsed;

            if (_launchRequested && File.Exists(_installedExePath))
            {
                LaunchBrowser();
            }
        }
        catch (Exception ex)
        {
            _isInstalling = false;
            InstallingPanel.Visibility = Visibility.Collapsed;
            ConfigurePanel.Visibility = Visibility.Visible;
            MessageBox.Show(this, $"Installation failed:\n{ex.Message}", "Setup Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_isInstalling) return;
        var res = MessageBox.Show(
            this,
            "Installation is still in progress. Closing now may leave incomplete files. Cancel setup?",
            "Panda Browser Setup",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (res != MessageBoxResult.Yes)
        {
            e.Cancel = true;
        }
    }

    private void LaunchButton_Click(object sender, RoutedEventArgs e)
    {
        LaunchBrowser();
        Close();
    }

    private void DefaultAppsButton_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void LaunchBrowser()
    {
        if (File.Exists(_installedExePath))
        {
            Process.Start(new ProcessStartInfo(_installedExePath)
            {
                WorkingDirectory = Path.GetDirectoryName(_installedExePath) ?? string.Empty,
                UseShellExecute = true,
            });
        }
    }
}
