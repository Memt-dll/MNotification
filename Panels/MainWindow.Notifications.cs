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

// Bildirimler sekmesi ve sessize alma
public partial class MainWindow
{
    // ---------------------------------------------------------------- sessize al

    private void Mute_Click(object sender, RoutedEventArgs e) => _host.ToggleMute();

    private static readonly Brush MutedBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xB8, 0x6B)));

    private void UpdateMuteUi()
    {
        bool muted = _settings.MuteNotifications;
        MuteGlyph.Text = muted ? "" : "";
        MuteBtn.Foreground = muted ? MutedBrush : (Brush)FindResource("ButtonIdleForeground");
        MuteBtn.ToolTip = muted ? L("Bildirimler sessizde · açmak için tıkla") : L("Bildirimleri sessize al");
        CompactMuted.Visibility = Vis(muted);
    }

    // ---------------------------------------------------------------- bildirimler

    private void UpdateNotifUi()
    {
        if (_closed) return;
        NotifNoAccess.Visibility = Vis(!_host.NotificationAccess);
        NotifEmpty.Visibility = Vis(_host.NotificationAccess && _host.NotifItems.Count == 0);
        ClearBtn.Visibility = Vis(_host.NotifItems.Count > 0);
        NotifBadge.Visibility = Vis(_host.Unread > 0);
        NotifBadgeText.Text = _host.Unread > 9 ? "9+" : _host.Unread.ToString();
        UpdateEqualizer();
    }

    private void OpenNotifSettings_Click(object sender, RoutedEventArgs e) => OpenUri("ms-settings:privacy-notifications");
    private void ClearNotifs_Click(object sender, RoutedEventArgs e) => _host.ClearNotifications();
    private void NotifItem_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<Button>(d) != null) return; // sustur butonu
        if ((sender as FrameworkElement)?.DataContext is NotifItem n) NotificationService.OpenApp(n);
    }

    private void NotifCopyCode_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not NotifItem n) return;
        // Gösterge açık panelde çıkmaz: önce paneli kapat
        SetMode(Mode.Compact);
        _host.CopyCode(n);
    }

    private void NotifDismiss_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is NotifItem n) _host.DismissNotification(n);
    }

    private void NotifMuteApp_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not NotifItem n || n.App.Length == 0) return;
        if (!_settings.MutedApps.Contains(n.App, StringComparer.OrdinalIgnoreCase))
        {
            _settings.MutedApps.Add(n.App);
            _settings.Save();
        }
    }
}
