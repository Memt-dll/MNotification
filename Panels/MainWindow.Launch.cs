using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MNotification.Services;
using static MNotification.Services.Loc;

namespace MNotification;

// Kısayollar sekmesi
public partial class MainWindow
{
    // ---------------------------------------------------------------- kısayollar

    private string _launchKey = "\0";

    /// <summary>Kısayol düğmelerini ayardan yeniden kurar (yalnızca liste değiştiyse; simgeler dosyadan okunur).</summary>
    private void UpdateLaunch()
    {
        string key = string.Join("\n", _settings.Shortcuts.Select(s => s.Name + "\t" + s.Target));
        if (key == _launchKey) return;
        _launchKey = key;
        LaunchList.ItemsSource = _settings.Shortcuts.Select(LaunchItem.From).ToList();
        LaunchEmpty.Visibility = Vis(_settings.Shortcuts.Count == 0);
    }

    private void LaunchItem_Click(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not LaunchItem item) return;
        SetMode(Mode.Compact);
        AppHost.Launch(item.Source);
    }

    private void OpenShortcutSettings_Click(object sender, RoutedEventArgs e) => _host.OpenSettings("tabs");
}
