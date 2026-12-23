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

// Denetim sekmesi ve gizlilik noktaları
public partial class MainWindow
{
    // ---------------------------------------------------------------- denetim

    private static readonly Brush TileOn = Frozen(new SolidColorBrush(Color.FromRgb(0xF2, 0xF1, 0xEB)));
    private static readonly Brush TileOnText = Frozen(new SolidColorBrush(Color.FromRgb(0x22, 0x26, 0x22)));
    private static readonly Brush TileOff = Frozen(new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush TileWarn = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x5F)));

    private static string OnOff(bool on) => English ? (on ? "On" : "Off") : (on ? "Açık" : "Kapalı");

    private static void SetTile(Button tile, bool on, Brush? onBrush = null)
    {
        tile.Background = on ? onBrush ?? TileOn : TileOff;
        tile.Foreground = on && onBrush == null ? TileOnText : Brushes.White;
    }

    /// <summary>Mikrofon / uyutma / uçak modu düğmeleri ve çentikteki küçük simgeler.</summary>
    private void UpdateQuickUi()
    {
        if (_closed) return;
        var a = _host.Audio;
        bool micOff = a.HasMic && a.MicMuted;
        SetTile(MicTile, micOff, TileWarn);
        MicTileState.Text = !a.HasMic ? L("Bulunamadı") : OnOff(!micOff);
        MicTile.ToolTip = L("Tüm uygulamalarda sessize al / aç · Ctrl+Alt+M");

        var k = _host.KeepAwake;
        SetTile(AwakeTile, k.Active);
        AwakeTileState.Text = k.StateText;

        SetTile(AirplaneTile, _host.Airplane.On);
        AirplaneTileState.Text = OnOff(_host.Airplane.On);

        bool micWas = CompactMicOff.Visibility == Visibility.Visible, awakeWas = CompactAwake.Visibility == Visibility.Visible;
        CompactMicOff.Visibility = Vis(micOff);
        CompactAwake.Visibility = Vis(k.Active);
        if ((micWas != micOff || awakeWas != k.Active) && _mode == Mode.Compact && IsLoaded) SetMode(Mode.Compact);
    }

    private async Task RefreshAirplaneAsync()
    {
        await _host.Airplane.RefreshAsync();
        UpdateQuickUi();
    }

    private void OnAppsChanged(object? sender, EventArgs e)
    {
        if (!_closed) AppVolumeEmpty.Visibility = Vis(_host.Audio.Apps.Count == 0);
    }

    private void MicTile_Click(object sender, RoutedEventArgs e) => _host.ToggleMic();
    private void AwakeTile_Click(object sender, RoutedEventArgs e) => _host.KeepAwake.Cycle();

    private async void AirplaneTile_Click(object sender, RoutedEventArgs e)
    {
        AirplaneTile.IsEnabled = false;
        await _host.ToggleAirplaneAsync();
        AirplaneTile.IsEnabled = true;
        UpdateQuickUi();
    }

    private void Output_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AudioOutput o && !o.IsDefault) _host.Audio.SetDefaultOutput(o);
    }

    private void Join_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CalendarEvent ev && ev.JoinUrl.Length > 0) AppHost.OpenUrl(ev.JoinUrl);
    }

    // ---------------------------------------------------------------- gizlilik noktaları

    private void UpdatePrivacy()
    {
        if (_closed) return;
        bool on = _settings.ShowPrivacyDots;
        bool micWas = MicDot.Visibility == Visibility.Visible, camWas = CamDot.Visibility == Visibility.Visible;
        MicDot.Visibility = Vis(on && _host.Privacy.MicInUse);
        CamDot.Visibility = Vis(on && _host.Privacy.CamInUse);
        bool changed = micWas != (MicDot.Visibility == Visibility.Visible) || camWas != (CamDot.Visibility == Visibility.Visible);
        if (changed && _mode == Mode.Compact && IsLoaded) SetMode(Mode.Compact);
    }
}
