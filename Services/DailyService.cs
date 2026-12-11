using System.Globalization;
using System.Net.Http;
using System.Text.Json;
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
/// Yalnızca Vakit &amp; Kur sekmesi açılınca ya da hesap makinesinde döviz çevrilince, en çok 6 saatte bir alınır.
/// </summary>
public sealed class CurrencyService
{
    public static readonly string[] Common = { "TRY", "USD", "EUR", "GBP", "CHF", "JPY", "CAD", "AUD", "CNY", "RUB" };
    public static readonly string[] HomeChoices = { "TRY", "USD", "EUR", "GBP", "CHF" };

    public sealed record Rate(string Code, string Symbol, string Value);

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
        if (_busy || (HasRates && DateTime.UtcNow - _fetched < TimeSpan.FromHours(6))) return;
        _busy = true;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("MNotification-Currency");
            using var doc = JsonDocument.Parse(await http.GetStringAsync("https://api.frankfurter.dev/v1/latest"));
            var rates = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["EUR"] = 1 };
            foreach (var p in doc.RootElement.GetProperty("rates").EnumerateObject()) rates[p.Name] = p.Value.GetDouble();
            _perEur = rates;
            _fetched = DateTime.UtcNow;
            if (DateTime.TryParse(doc.RootElement.GetProperty("date").GetString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var d)) Date = d;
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

    public double? Convert(double amount, string from, string to)
    {
        if (_perEur == null || !_perEur.TryGetValue(from, out var f) || !_perEur.TryGetValue(to, out var t)) return null;
        return amount / f * t;
    }

    public static string Symbol(string code) => code switch
    {
        "TRY" => "₺", "USD" => "$", "EUR" => "€", "GBP" => "£", "JPY" => "¥", "CHF" => "Fr", _ => code
    };

    /// <summary>Ana para birimi dışındaki 4 yaygın kurun "1 birim = x ana para" değerleri.</summary>
    public IReadOnlyList<Rate> Rates(string home, CultureInfo culture)
    {
        if (_perEur == null) return Array.Empty<Rate>();
        var list = new List<Rate>();
        foreach (var code in new[] { "USD", "EUR", "GBP", "CHF", "TRY" })
        {
            if (code == home || list.Count == 4) continue;
            if (Convert(1, code, home) is not { } v) continue;
            string val = v >= 100 ? v.ToString("#,0.00", culture) : v < 0.1 ? v.ToString("0.0000", culture) : v.ToString("0.000", culture);
            list.Add(new Rate(code, Symbol(code), $"{val} {Symbol(home)}"));
        }
        return list;
    }
}
