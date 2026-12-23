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

// Hava durumu sekmesi
public partial class MainWindow
{
    // ---------------------------------------------------------------- hava durumu

    private void UpdateWeather()
    {
        if (_closed) return;
        var w = _host.Weather;
        bool on = _settings.WeatherEnabled;
        bool has = on && w.HasData;


        CompactWeather.Visibility = Vis(has);
        if (has)
        {
            CompactWeatherIcon.Source = w.Icon;
            CompactWeatherTemp.Text = $"{w.Temp}°";
            TabWeatherIcon.Source = w.Icon;

            WeatherCard.Background = w.CardBrush;
            WeatherIcon.Source = w.Icon;
            WeatherTemp.Text = $"{w.Temp}°";
            WeatherCondition.Text = w.Condition;
            WeatherHiLo.Text = L("En yüksek {0}°  ·  En düşük {1}°", w.High, w.Low);
            string city = string.IsNullOrEmpty(_settings.WeatherCity) ? L("Konumum") : _settings.WeatherCity;
            int comma = city.IndexOf(',');
            WeatherCity.Text = comma > 0 ? city[..comma] : city;   // kartta yalnızca şehir adı
            WeatherDetail.Text = L("Hissedilen {0}°  ·  Nem %{1}  ·  Rüzgâr {2} km/s", w.Feels, w.Humidity, w.Wind);
            WeatherDays.ItemsSource = w.Days;
        }
        else
        {
            TabWeatherIcon.Source = WeatherIcons.Get(WeatherKind.PartlySun);
            WeatherEmptyIcon.Source = WeatherIcons.Get(WeatherKind.PartlySun);
        }
        WeatherContent.Visibility = Vis(has);
        WeatherEmpty.Visibility = Vis(on && !has);
        WeatherProblem.Text = L(w.Problem ?? "Hava durumu yükleniyor…");
        UpdateEqualizer();
    }

    private void OpenAppSettings_Click(object sender, RoutedEventArgs e) => _host.OpenSettings();
}
