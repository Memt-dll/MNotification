using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Media;
using static MNotification.Services.Loc;

namespace MNotification.Services;

/// <summary>
/// Namaz vakitleri: Aladhan API (ücretsiz, anahtar gerektirmez), hava durumundaki konuma göre.
/// Günde bir kez (bugün + yarın) alınır; arka planda yoklama yapmaz, vakit hesabı yerel saatle yapılır.
/// </summary>
public sealed class PrayerService
{
    public sealed record Slot(int Index, string Name, DateTime Time)
    {
        public string TimeText => Time.ToString("HH:mm");
    }

    /// <summary>Ayarlardaki hesaplama yöntemleri (Aladhan "method" numarası, ad).</summary>
    public static readonly (int Id, string Name)[] Methods =
    {
        (13, "Diyanet (Türkiye)"), (3, "Muslim World League"), (2, "ISNA (Kuzey Amerika)"),
        (5, "Mısır"), (4, "Ümmü'l-Kurâ (Mekke)"), (12, "UOIF (Fransa)"),
    };

    private static readonly string[] Keys = { "Fajr", "Sunrise", "Dhuhr", "Asr", "Maghrib", "Isha" };
    private static readonly string[] NamesTr = { "İmsak", "Güneş", "Öğle", "İkindi", "Akşam", "Yatsı" };

    private readonly AppSettings _settings;
    private bool _busy;
    private string _key = "";

    public IReadOnlyList<Slot> Today { get; private set; } = Array.Empty<Slot>();
    private IReadOnlyList<Slot> _tomorrow = Array.Empty<Slot>();
    public string? Problem { get; private set; }
    public bool HasData => Today.Count == 6;

    public event Action? Changed;

    public PrayerService(AppSettings settings) => _settings = settings;

    public static string Name(int i) => L(NamesTr[i]);

    /// <summary>Sıradaki vakit (yatsıdan sonra yarının imsakı).</summary>
    public Slot? Next(DateTime now)
    {
        foreach (var s in Today) if (s.Time > now) return s;
        return _tomorrow.Count > 0 ? _tomorrow[0] : null;
    }

    /// <summary>Şu an içinde bulunulan vakit (Today içindeki sırası), yoksa -1.</summary>
    public int CurrentIndex(DateTime now)
    {
        int idx = -1;
        for (int i = 0; i < Today.Count; i++) if (Today[i].Time <= now) idx = i;
        return idx;
    }

    /// <summary>"1 sa 12 dk" / "8 dk" biçiminde kalan süre.</summary>
    public static string Remaining(TimeSpan t)
    {
        int mins = (int)Math.Ceiling(t.TotalMinutes);
        if (mins < 60) return L("{0} dk", Math.Max(1, mins));
        return L("{0} sa {1} dk", mins / 60, mins % 60);
    }

    private static readonly string[] DativeTr = { "İmsaka", "Güneşe", "Öğleye", "İkindiye", "Akşama", "Yatsıya" };

    /// <summary>"Akşama 42 dk" / "Maghrib in 42 min".</summary>
    public static string Until(Slot s, TimeSpan left) =>
        English ? $"{s.Name} in {Remaining(left)}" : $"{DativeTr[s.Index]} {Remaining(left)}";

    /// <summary>Gün ya da konum / yöntem değiştiyse yeniden alır (değişmediyse hemen döner).</summary>
    public async Task EnsureAsync()
    {
        if (!_settings.PrayerEnabled || _busy) return;
        if (_settings.WeatherLat is not { } lat || _settings.WeatherLon is not { } lon)
        {
            Today = Array.Empty<Slot>();
            Problem = L("Ayarlar › Hava durumu'ndan şehrinizi seçin");
            Changed?.Invoke();
            return;
        }
        var today = DateTime.Today;
        string key = FormattableString.Invariant($"{today:yyyyMMdd}|{lat}|{lon}|{_settings.PrayerMethod}");
        if (key == _key && HasData) return;

        _busy = true;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("MNotification-Prayer");
            var t1 = Fetch(http, today, lat, lon);
            var t2 = Fetch(http, today.AddDays(1), lat, lon);
            Today = await t1;
            _tomorrow = await t2;
            _key = key;
            Problem = null;
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            if (!HasData) Problem = L("Vakitler alınamadı (internet bağlantısını kontrol edin)");
        }
        finally { _busy = false; }
        Changed?.Invoke();
    }

    private async Task<IReadOnlyList<Slot>> Fetch(HttpClient http, DateTime day, double lat, double lon)
    {
        string url = string.Format(CultureInfo.InvariantCulture,
            "https://api.aladhan.com/v1/timings/{0:dd-MM-yyyy}?latitude={1:0.####}&longitude={2:0.####}&method={3}",
            day, lat, lon, _settings.PrayerMethod);
        using var doc = JsonDocument.Parse(await http.GetStringAsync(url));
        var t = doc.RootElement.GetProperty("data").GetProperty("timings");
        var list = new List<Slot>();
        for (int i = 0; i < Keys.Length; i++)
        {
            // "17:31" ya da "17:31 (+03)"
            string s = (t.GetProperty(Keys[i]).GetString() ?? "").Split(' ')[0];
            var hm = TimeSpan.ParseExact(s, @"hh\:mm", CultureInfo.InvariantCulture);
            list.Add(new Slot(i, Name(i), day + hm));
        }
        return list;
    }
}

/// <summary>Vakit ve kur sekmesindeki bir vakit kutusu (sıradaki vakit açık renkli).</summary>
public sealed record PrayerCell(string Name, string Time, System.Windows.Media.Brush Background,
    System.Windows.Media.Brush Foreground, System.Windows.Media.Brush Sub);

/// <summary>
/// Döviz kurları: Frankfurter (Avrupa Merkez Bankası verisi, ücretsiz, anahtar gerektirmez).
/// Altın ve gümüş: gold-api.com'un ons fiyatı (USD, ücretsiz, anahtarsız) grama ve ana para birimine çevrilir.
/// Yalnızca Vakit &amp; Kur sekmesi açılınca ya da hesap makinesinde döviz çevrilince, en çok 6 saatte bir alınır.
/// </summary>
public sealed class CurrencyService
{
    public static readonly string[] Common = { "TRY", "USD", "EUR", "GBP", "CHF", "JPY", "CAD", "AUD", "CNY", "RUB" };
    public static readonly string[] HomeChoices = { "TRY", "USD", "EUR", "GBP", "CHF" };

    public sealed record Rate(string Code, string Symbol, string Value)
    {
        /// <summary>Simge dairesinin rengi (altın / gümüş için renkli).</summary>
        public Brush Badge { get; init; } = DefaultBadge;
        public Brush BadgeText { get; init; } = Brushes.White;
    }

    private static readonly Brush DefaultBadge = Frozen(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
    private static readonly Brush GoldBadge = Frozen(Color.FromRgb(0xE0, 0xB4, 0x3A));
    private static readonly Brush SilverBadge = Frozen(Color.FromRgb(0xB8, 0xBF, 0xCA));
    private static readonly Brush MetalText = Frozen(Color.FromRgb(0x22, 0x22, 0x22));
    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private const double GramsPerOunce = 31.1034768;
    private double? _goldUsdOz, _silverUsdOz; // 1 ons kaç USD

    private Dictionary<string, double>? _perEur; // 1 EUR kaç birim
    private DateTime _fetched;
    private bool _busy;

    public bool HasRates => _perEur != null;
    /// <summary>Kurların ECB'deki tarihi.</summary>
    public DateTime? Date { get; private set; }
    public string? Problem { get; private set; }

    public event Action? Changed;

    public bool IsKnown(string code) => _perEur?.ContainsKey(code) == true;

    public async Task EnsureAsync()
    {
        var age = DateTime.UtcNow - _fetched;
        // Altın / gümüş alınamadıysa 15 dakika sonra yeniden denenir
        if (_busy || (HasRates && age < TimeSpan.FromHours(6) && (_goldUsdOz != null || age < TimeSpan.FromMinutes(15)))) return;
        _busy = true;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("MNotification-Currency");
            var gold = MetalAsync(http, "XAU");
            var silver = MetalAsync(http, "XAG");
            using var doc = JsonDocument.Parse(await http.GetStringAsync("https://api.frankfurter.dev/v1/latest"));
            var rates = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["EUR"] = 1 };
            foreach (var p in doc.RootElement.GetProperty("rates").EnumerateObject()) rates[p.Name] = p.Value.GetDouble();
            SetRates(rates, _goldUsdOz, _silverUsdOz);
            _fetched = DateTime.UtcNow;
            if (DateTime.TryParse(doc.RootElement.GetProperty("date").GetString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var d)) Date = d;
            _goldUsdOz = await gold ?? _goldUsdOz;
            _silverUsdOz = await silver ?? _silverUsdOz;
            Problem = null;
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            if (!HasRates) Problem = L("Kurlar alınamadı");
        }
        finally { _busy = false; }
        Changed?.Invoke();
    }

    /// <summary>1 EUR'nun karşılıkları ve ons fiyatları (USD); testler de ağ olmadan bunu kullanır.</summary>
    internal void SetRates(Dictionary<string, double> perEur, double? goldUsdOz = null, double? silverUsdOz = null)
    {
        _perEur = perEur;
        _goldUsdOz = goldUsdOz;
        _silverUsdOz = silverUsdOz;
    }

    /// <summary>Madenin ons fiyatı (USD); alınamazsa null (kurlar yine gösterilir).</summary>
    private static async Task<double?> MetalAsync(HttpClient http, string symbol)
    {
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync("https://api.gold-api.com/price/" + symbol));
            double price = doc.RootElement.GetProperty("price").GetDouble();
            return price > 0 ? price : null;
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            return null;
        }
    }

    public double? Convert(double amount, string from, string to)
    {
        if (_perEur == null || !_perEur.TryGetValue(from, out var f) || !_perEur.TryGetValue(to, out var t)) return null;
        return amount / f * t;
    }

    private static string Format(double v, CultureInfo culture) =>
        v >= 100 ? v.ToString("#,0.00", culture) : v < 0.1 ? v.ToString("0.0000", culture) : v.ToString("0.000", culture);

    public static string Symbol(string code) => code switch
    {
        "TRY" => "₺", "USD" => "$", "EUR" => "€", "GBP" => "£", "JPY" => "¥", "CHF" => "Fr", _ => code
    };

    /// <summary>Ana para birimi dışındaki 3 yaygın kurun "1 birim = x ana para" değerleri, ardından gram altın ve gümüş.</summary>
    public IReadOnlyList<Rate> Rates(string home, CultureInfo culture)
    {
        if (_perEur == null) return Array.Empty<Rate>();
        var list = new List<Rate>();
        foreach (var code in new[] { "USD", "EUR", "GBP", "CHF", "TRY" })
        {
            if (code == home || list.Count == 3) continue;
            if (Convert(1, code, home) is not { } v) continue;
            list.Add(new Rate(code, Symbol(code), $"{Format(v, culture)} {Symbol(home)}"));
        }
        if (_goldUsdOz is { } g && Convert(g / GramsPerOunce, "USD", home) is { } gv)
            list.Add(new Rate(L("Gram altın"), "Au", $"{gv.ToString("#,0.00", culture)} {Symbol(home)}") { Badge = GoldBadge, BadgeText = MetalText });
        if (_silverUsdOz is { } s && Convert(s / GramsPerOunce, "USD", home) is { } sv)
            list.Add(new Rate(L("Gram gümüş"), "Ag", $"{sv.ToString("#,0.00", culture)} {Symbol(home)}") { Badge = SilverBadge, BadgeText = MetalText });
        return list;
    }
}
