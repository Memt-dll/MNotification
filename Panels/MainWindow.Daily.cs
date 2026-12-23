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

// Vakit ve kur sekmesi
public partial class MainWindow
{
    // ---------------------------------------------------------------- vakit ve kur

    private static readonly Brush CellBg = Frozen(new SolidColorBrush(Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush CellSub = Frozen(new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush CellNextSub = Frozen(new SolidColorBrush(Color.FromArgb(0xB3, 0x22, 0x26, 0x22)));

    private void OpenDaily()
    {
        _ = _host.Prayer.EnsureAsync();
        _ = _host.Currency.EnsureAsync();
        UpdateDailyUi();
    }

    private void OpenDailySettings_Click(object sender, RoutedEventArgs e) => _host.OpenSettings("weather");

    private string _prayerListKey = "";

    private void UpdateDailyUi()
    {
        if (_closed) return;
        UpdatePrayerCompact();
        var p = _host.Prayer;
        bool on = _settings.PrayerEnabled;
        bool has = on && p.HasData;
        PrayerList.Visibility = Vis(has);
        PrayerEmpty.Visibility = Vis(!has);
        PrayerProblem.Text = !on ? L("Namaz vakitleri kapalı") : p.Problem ?? L("Vakitler yükleniyor…");
        PrayerSettingsBtn.Visibility = Vis(!on || _settings.WeatherLat is null);
        string city = _settings.WeatherCity.Split(',')[0].Trim();
        PrayerCity.Text = city.Length > 0 ? city : L("Namaz vakitleri");

        var now = DateTime.Now;
        var next = has ? p.Next(now) : null;
        PrayerNext.Text = next != null ? PrayerService.Until(next, next.Time - now) : "";
        if (has)
        {
            string key = next?.Time.ToString("yyyyMMddHHmm") + "|" + p.Today[0].Time.ToString("yyyyMMdd");
            if (key != _prayerListKey)
            {
                _prayerListKey = key;
                PrayerList.ItemsSource = p.Today.Select(s => s == next
                    ? new PrayerCell(s.Name, s.TimeText, TileOn, TileOnText, CellNextSub)
                    : new PrayerCell(s.Name, s.TimeText, CellBg, Brushes.White, CellSub)).ToList();
            }
        }

        var fx = _host.Currency;
        var rates = fx.Rates(_settings.HomeCurrencyCode, UiCulture);
        CurrencyList.ItemsSource = rates;
        CurrencyList.Visibility = Vis(rates.Count > 0);
        CurrencyProblem.Visibility = Vis(rates.Count == 0);
        CurrencyProblem.Text = fx.Problem ?? L("Kurlar yükleniyor…");
        CurrencyDate.Text = fx.Date is { } d ? "ECB · " + d.ToString("d MMM", UiCulture) : "";
        CurrencyDate.ToolTip = L("Kurlar: Avrupa Merkez Bankası · Altın / gümüş: uluslararası ons fiyatından");
    }

    private double CompactPrayerWidth()
    {
        if (CompactPrayer.Visibility != Visibility.Visible) return 0;
        CompactPrayer.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return CompactPrayer.DesiredSize.Width;
    }

    /// <summary>Sıradaki vakte 30 dakikadan az kaldıysa çentikte geri sayım (ayar açıksa).</summary>
    private void UpdatePrayerCompact()
    {
        if (_closed || CompactPrayer == null) return;
        var now = DateTime.Now;
        var next = _settings.PrayerEnabled && _settings.PrayerCountdown ? _host.Prayer.Next(now) : null;
        bool show = next != null && next.Time > now && next.Time - now <= TimeSpan.FromMinutes(30);
        bool was = CompactPrayer.Visibility == Visibility.Visible;
        if (show) CompactPrayerText.Text = PrayerService.Until(next!, next!.Time - now);
        CompactPrayer.Visibility = Vis(show);
        if ((was != show || show) && _mode == Mode.Compact && IsLoaded) SetMode(Mode.Compact);
    }
}
