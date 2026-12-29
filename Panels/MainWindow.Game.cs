using System.Windows.Media;
using System.Windows.Threading;
using MNotification.Services;

namespace MNotification;

// Oyun sekmesi: oynarken panel (ve onu taşıyan pencere) büyür, sekme ya da panel kapanınca eski boyutuna döner
public partial class MainWindow
{
    private int _panelZoom = PixelGame.MinZoom;
    /// <summary>Pencere yüksekliğinin yer ayırdığı kat: küçülürken animasyon kesilmesin diye panelden sonra küçülür.</summary>
    private int _windowZoom = PixelGame.MinZoom;
    private readonly DispatcherTimer _windowShrinkTimer;

    /// <summary>
    /// Pencerenin genişliği baştan en büyük oyuna göre ayrılır (boş kısım saydamdır, tıklamayı geçirir): genişlik
    /// oynarken değişseydi pencere ortalı durduğu için içerik bir kare yana sıçrardı.
    /// </summary>
    private int WidestGameZoom => _settings.HiddenTabs.Contains("game") ? PixelGame.MinZoom : FitGameZoom(PixelGame.MaxZoom);

    // Küçük boyutta oyun 520'lik normal panele sığar; büyükte panel, oyun alanı + kenarlar kadar olur
    private static double GamePanelWidth(int zoom) => Math.Max(ExpandedWidth, PixelGame.SizeAt(zoom).Width + 40);
    private static double GameExtraHeight(int zoom) => PixelGame.SizeAt(zoom).Height - PixelGame.SizeAt(PixelGame.MinZoom).Height;

    /// <summary>Seçilen kat; bu ekrana sığmıyorsa sığan en büyüğü.</summary>
    private int FitGameZoom(int wanted)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        double s = Math.Clamp(_settings.Scale, AppSettings.MinScale, AppSettings.MaxScale);
        // Oyun alanı dışında kalan pencere payı
        double sideRoom = BaseWidth - ExpandedWidth + 40;
        double topRoom = BaseHeight - PixelGame.SizeAt(PixelGame.MinZoom).Height;
        return PixelGame.FitZoom(wanted,
            _monitor.Width / dpi.DpiScaleX / s - sideRoom,
            _monitor.Height / dpi.DpiScaleY / s - topRoom);
    }

    private void SyncGameSize()
    {
        if (_closed) return;
        int chosen = FitGameZoom(_settings.GameZoom);
        int zoom = _game.Enlarged ? chosen : PixelGame.MinZoom;
        _game.SetZoom(zoom, chosen);
        if (zoom == _panelZoom) return;
        _panelZoom = zoom;
        _windowShrinkTimer.Stop();
        if (zoom > _windowZoom)
        {
            _windowZoom = zoom;
            ApplyLayout();
        }
        else if (zoom < _windowZoom) _windowShrinkTimer.Start();
        if (_mode == Mode.Expanded && IsLoaded) SetMode(Mode.Expanded);
    }

    /// <summary>2× → 3× → 4× → 2×; ekrana sığmayan katlar atlanır.</summary>
    private void CycleGameZoom()
    {
        int current = FitGameZoom(_settings.GameZoom);
        int next = FitGameZoom(current + 1);
        _settings.GameZoom = next > current ? next : PixelGame.MinZoom;
        _settings.Save(); // OnSettingsChanged paneli yeniden boyutlandırır
    }
}
