using System.IO;
using System.Text.Json;

namespace MNotification.Services;

/// <summary>Kısayollar sekmesindeki bir düğme: uygulama, dosya, klasör ya da web adresi.</summary>
public sealed class Shortcut
{
    public string Name { get; set; } = "";
    public string Target { get; set; } = "";
}

/// <summary>Kullanıcı ayarları. %AppData%\MNotification\settings.json dosyasında saklanır.</summary>
public sealed class AppSettings
{
    public const double MinScale = 0.8, MaxScale = 1.4;
    public const string DefaultFont = "Segoe UI Variable Text";
    public const string DisplayPrimary = "Primary";
    public const string DisplayAll = "All";

    /// <summary>Çentiğin gösterileceği ekran: "Primary", "All" ya da ekran aygıt adı (ör. \\.\DISPLAY2).</summary>
    public string Display { get; set; } = DisplayPrimary;
    /// <summary>GitHub'a yeni sürüm gelince arka planda indirip kur.</summary>
    public bool AutoUpdate { get; set; } = true;

    public const string ShapeNotch = "Notch";
    public const string ShapeIsland = "Island";
    /// <summary>"Notch": ekranın üstüne yapışık çentik · "Island": iPhone'daki gibi yüzen oval hap.</summary>
    public string Shape { get; set; } = ShapeNotch;
    public const string ThemeSystem = "System";
    public const string ThemeLight = "Light";
    public const string ThemeDark = "Dark";
    /// <summary>Ayarlar penceresinin teması: "System" (Windows'taki açık/koyu mod), "Light" ya da "Dark".</summary>
    public string Theme { get; set; } = ThemeSystem;

    public const string LangSystem = "System";
    /// <summary>Arayüz dili: "System" (Windows dili Türkçe ise Türkçe, değilse İngilizce), "tr" ya da "en".</summary>
    public string Language { get; set; } = LangSystem;

    /// <summary>Çentik sekmelerinin kimlikleri, varsayılan sırayla.</summary>
    public static readonly string[] AllTabs =
        { "media", "control", "lyrics", "bt", "notif", "weather", "daily", "timer", "tools", "calendar", "clipboard", "shelf", "launch", "system", "game" };

    public const string AccentDefault = "Default";
    /// <summary>Çentikteki vurgu rengi: "Default" (krem), "Windows" (sistem vurgu rengi) ya da <see cref="Accents"/> adı.</summary>
    public string Accent { get; set; } = AccentDefault;

    /// <summary>Kısayollar sekmesindeki kullanıcı tanımlı uygulama / dosya / web adresi düğmeleri.</summary>
    public List<Shortcut> Shortcuts { get; set; } = new();
    public const int MaxShortcuts = 12;

    /// <summary>Wi-Fi / ağ bağlantısı kopunca ya da gelince çentikte uyarı.</summary>
    public bool NetworkAlerts { get; set; } = true;
    /// <summary>Ekran görüntüsü alınınca (panoya ya da Ekran görüntüleri klasörüne) çentikte küçük resim.</summary>
    public bool ScreenshotAlerts { get; set; } = true;
    /// <summary>Sekmelerin sırası (eksik olanlar sona eklenir).</summary>
    public List<string> TabOrder { get; set; } = AllTabs.ToList();
    /// <summary>Gizlenen sekmeler.</summary>
    public List<string> HiddenTabs { get; set; } = new();

    /// <summary>Ses / parlaklık değişince çentikte gösterge.</summary>
    public bool ShowOsd { get; set; } = true;
    /// <summary>Şarj aleti takılınca / çıkınca ve pil azalınca çentikte uyarı.</summary>
    public bool ShowBattery { get; set; } = true;
    /// <summary>Caps Lock / Num Lock basılınca çentikte durumunu göster.</summary>
    public bool ShowLockKeys { get; set; } = true;
    /// <summary>USB bellek / harici disk takılınca ve çıkarılınca çentikte uyarı.</summary>
    public bool UsbAlerts { get; set; } = true;
    /// <summary>İndirilenler klasörüne yeni dosya gelince çentikte göster ve dosya rafına ekle.</summary>
    public bool DownloadAlerts { get; set; } = true;
    /// <summary>Mikrofon / kamera kullanılırken çentikte renkli nokta.</summary>
    public bool ShowPrivacyDots { get; set; } = true;
    /// <summary>Yaklaşan takvim etkinliğinden 5 dakika önce uyarı.</summary>
    public bool CalendarReminders { get; set; } = true;
    /// <summary>Kopyalanan metinleri (yalnızca bellekte) listele.</summary>
    public bool ClipboardHistory { get; set; } = true;
    /// <summary>Ctrl + Alt + M: mikrofonu her uygulamada sessize al / aç.</summary>
    public bool MicHotkey { get; set; } = true;
    /// <summary>Şarkı sözlerini LRCLIB'den al.</summary>
    public bool LyricsEnabled { get; set; } = true;
    /// <summary>Çentikte açılır bildirimi gösterilmeyen uygulamalar (bildirimleri yine listede birikir).</summary>
    public List<string> MutedApps { get; set; } = new();
    /// <summary>Açıkken yalnızca <see cref="AllowedApps"/> listesindeki uygulamaların bildirimleri alınır; diğerleri tamamen yok sayılır.</summary>
    public bool NotifAllowListEnabled { get; set; }
    /// <summary>Bildirim gelebilecek uygulamalar (<see cref="NotifAllowListEnabled"/> açıkken).</summary>
    public List<string> AllowedApps { get; set; } = new();
    /// <summary>Şimdiye kadar bildirim gönderen uygulamalar: izin listesinde seçenek olarak gösterilir.</summary>
    public List<string> KnownNotifApps { get; set; } = new();

    /// <summary>Bu uygulamanın bildirimi alınmalı mı (izin listesine göre).</summary>
    public bool IsNotifAllowed(string app) =>
        !NotifAllowListEnabled || AllowedApps.Contains(app, StringComparer.OrdinalIgnoreCase);

    /// <summary>Bildirim gönderen uygulamayı bilinenler listesine ekler; yeni ise true.</summary>
    public bool RememberNotifApp(string app)
    {
        if (string.IsNullOrWhiteSpace(app) || KnownNotifApps.Contains(app, StringComparer.OrdinalIgnoreCase)) return false;
        KnownNotifApps.Add(app);
        return true;
    }
    /// <summary>Zamanlayıcı: Pomodoro odak / mola süresi (dakika).</summary>
    public int PomodoroFocus { get; set; } = 25;
    public int PomodoroBreak { get; set; } = 5;

    /// <summary>Görünür sekmeler, kullanıcının sırasıyla.</summary>
    public IEnumerable<string> VisibleTabs => TabOrder.Where(t => !HiddenTabs.Contains(t));

    /// <summary>En son çalışan sürüm: güncellemeden sonra "güncellendi" bildirimi göstermek için.</summary>
    public string LastVersion { get; set; } = "";

    /// <summary>Kompakt çentiğin ortasında saat (iPhone gibi).</summary>
    public bool ShowClock { get; set; } = true;
    /// <summary>Açık panelde sekme şeridinin üstünde gezinen piksel Tazmanya canavarı.</summary>
    public bool ShowPet { get; set; } = true;
    /// <summary>Oyun sekmesinde oynarken oyun alanının büyütme katı (2, 3 ya da 4); ekrana sığmazsa küçülür.</summary>
    public int GameZoom { get; set; } = PixelGame.MaxZoom;
    /// <summary>Oyundaki altınlar, satın alınan eşyalar ve gelinen bölüm.</summary>
    public GameSave Game { get; set; } = new();
    /// <summary>Çentiğin kenarında yılbaşı ışıkları ve sağ üstte süslü küçük bir çam ağacı.</summary>
    public bool ShowXmas { get; set; } = true;

    public const string PetDevil = "devil", PetMouse = "mouse", PetCape = "cape", PetWeb = "web",
        PetChase = "chase", PetRabbit = "rabbit";
    public static readonly string[] AllPets = { PetDevil, PetMouse, PetCape, PetWeb, PetChase, PetRabbit };
    /// <summary>Paneldeki karakter: Tazmanya canavarı, fare, pelerinli kahraman, ağ kahramanı,
    /// fareyi kovalayan kedi ya da tavşan.</summary>
    public string PetKind { get; set; } = PetDevil;
    public const double PetMinScale = 0.6, PetMaxScale = 1.4;
    /// <summary>Karakterin boyu (1 = varsayılan).</summary>
    public double PetScale { get; set; } = 1.0;

    public const string CenterClock = "Clock";
    public const string CenterLyrics = "Lyrics";
    public const string CenterOff = "Off";
    /// <summary>Müzik çalarken kompakt çentiğin ortası: "Clock" (saat), "Lyrics" (o an söylenen söz) ya da "Off" (boş).</summary>
    public string CenterWhilePlaying { get; set; } = CenterClock;

    public const string PlayerModern = "Modern";
    public const string PlayerRetro = "Retro";
    /// <summary>Paneldeki müzik çaların görünümü: "Modern" (kapaklı) ya da "Retro" (eski Winamp tarzı LCD ekranlı).</summary>
    public string PlayerStyle { get; set; } = PlayerModern;

    public bool WeatherEnabled { get; set; } = true;
    /// <summary>Gösterilen konum adı (ör. "Ankara, Türkiye" ya da "Konumum").</summary>
    public string WeatherCity { get; set; } = "";
    public double? WeatherLat { get; set; }
    public double? WeatherLon { get; set; }

    /// <summary>Vakit &amp; Kur sekmesinde namaz vakitleri (hava durumundaki konuma göre).</summary>
    public bool PrayerEnabled { get; set; } = true;
    /// <summary>Aladhan hesaplama yöntemi (13 = Diyanet).</summary>
    public int PrayerMethod { get; set; } = 13;
    /// <summary>Sıradaki vakte 30 dakikadan az kalınca çentikte geri sayım.</summary>
    public bool PrayerCountdown { get; set; }
    /// <summary>Vakit girince çentikte bildirim.</summary>
    public bool PrayerAlerts { get; set; }
    /// <summary>Kurların gösterileceği ana para birimi ("" = dile göre: Türkçe ise TRY, değilse USD).</summary>
    public string HomeCurrency { get; set; } = "";
    /// <summary>Win + Shift + C: ekrandan renk seç.</summary>
    public bool ColorPickHotkey { get; set; } = true;

    /// <summary>Kullanılacak ana para birimi.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string HomeCurrencyCode => HomeCurrency.Length == 3 ? HomeCurrency : (Loc.English ? "USD" : "TRY");

    public string FontFamily { get; set; } = DefaultFont;
    public double Scale { get; set; } = 1.0;
    /// <summary>Çentik yukarı gizli mi (Ctrl+Win ile değişir).</summary>
    public bool Hidden { get; set; }
    public bool HotkeyEnabled { get; set; } = true;
    /// <summary>Bildirimleri sessize al: çentikte açılır bildirim gösterilmez (bildirimler listede birikir).</summary>
    public bool MuteNotifications { get; set; }
    public bool HideInFullscreen { get; set; } = true;

    /// <summary>Windows ile başlat: kayıt defterinde tutulur, dosyada değil.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool StartWithWindows
    {
        get => Startup.IsEnabled;
        set => Startup.Set(value);
    }

    /// <summary>Herhangi bir ayar değişince (UI thread'inde).</summary>
    public event Action? Changed;

    private static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MNotification");
    // Demo modunda ve testlerde kullanıcının gerçek ayarlarına dokunulmaz
    private static readonly string DefaultPath = Demo.On
        ? Path.Combine(Path.GetTempPath(), "MNotification-Demo", "settings.json")
        : Path.Combine(Dir, "settings.json");
    private string _path = DefaultPath;

    public static AppSettings Load() => Load(DefaultPath);

    internal static AppSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path));
                if (s != null)
                {
                    s._path = path;
                    s.Scale = Math.Clamp(s.Scale, MinScale, MaxScale);
                    if (string.IsNullOrWhiteSpace(s.FontFamily)) s.FontFamily = DefaultFont;
                    if (string.IsNullOrWhiteSpace(s.Display)) s.Display = DisplayPrimary;
                    if (s.Shape != ShapeIsland) s.Shape = ShapeNotch;
                    s.Normalize();
                    return s;
                }
            }
        }
        catch { /* bozuk dosya: varsayılanlar */ }
        return new AppSettings { _path = path };
    }

    /// <summary>Dosyadan gelen değerleri geçerli aralığa çeker, eksik sekmeleri ekler.</summary>
    private void Normalize()
    {
        if (Theme != ThemeLight && Theme != ThemeDark) Theme = ThemeSystem;
        if (Language != "tr" && Language != "en") Language = LangSystem;
        if (CenterWhilePlaying != CenterLyrics && CenterWhilePlaying != CenterOff) CenterWhilePlaying = CenterClock;
        if (PlayerStyle != PlayerRetro) PlayerStyle = PlayerModern;
        TabOrder = (TabOrder ?? new()).Where(AllTabs.Contains).Distinct().ToList();
        // Yeni sürümle gelen sekmeler varsayılan yerlerine eklenir
        foreach (var (t, i) in AllTabs.Select((t, i) => (t, i)))
            if (!TabOrder.Contains(t)) TabOrder.Insert(Math.Min(i, TabOrder.Count), t);
        HiddenTabs = (HiddenTabs ?? new()).Where(AllTabs.Contains).Distinct().ToList();
        MutedApps = (MutedApps ?? new()).Where(a => !string.IsNullOrWhiteSpace(a)).Distinct().ToList();
        AllowedApps = (AllowedApps ?? new()).Where(a => !string.IsNullOrWhiteSpace(a))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        KnownNotifApps = (KnownNotifApps ?? new()).Concat(AllowedApps).Where(a => !string.IsNullOrWhiteSpace(a))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!AllPets.Contains(PetKind)) PetKind = PetDevil;
        if (!PrayerService.Methods.Any(m => m.Id == PrayerMethod)) PrayerMethod = 13;
        if (!CurrencyService.HomeChoices.Contains(HomeCurrency)) HomeCurrency = "";
        PetScale = Math.Clamp(PetScale, PetMinScale, PetMaxScale);
        GameZoom = Math.Clamp(GameZoom, PixelGame.MinZoom, PixelGame.MaxZoom);
        (Game ??= new()).Normalize();
        PomodoroFocus = Math.Clamp(PomodoroFocus, 1, 120);
        PomodoroBreak = Math.Clamp(PomodoroBreak, 1, 60);
        if (Accent != "Windows" && !Services.Accents.Names.Contains(Accent)) Accent = AccentDefault;
        Shortcuts = (Shortcuts ?? new()).Where(s => s != null && !string.IsNullOrWhiteSpace(s.Target))
            .Take(MaxShortcuts).ToList();
    }

    /// <summary>Ayarları bir dosyaya yedekler.</summary>
    public void ExportTo(string path) =>
        File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));

    /// <summary>Yedek dosyasındaki ayarları yükler (sürüm bilgisi hariç) ve kaydeder. Dosya geçersizse false.</summary>
    public bool ImportFrom(string path)
    {
        AppSettings? s;
        try { s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)); }
        catch { return false; }
        if (s == null) return false;
        s.Normalize();
        foreach (var p in typeof(AppSettings).GetProperties())
        {
            if (!p.CanWrite || p.Name == nameof(LastVersion) || p.Name == nameof(StartWithWindows)) continue;
            p.SetValue(this, p.GetValue(s));
        }
        Scale = Math.Clamp(Scale, MinScale, MaxScale);
        Save();
        return true;
    }

    /// <summary>Kaydet ve değişikliği bildir.</summary>
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
        Changed?.Invoke();
    }

    public void ResetToDefaults()
    {
        var d = new AppSettings();
        FontFamily = d.FontFamily;
        Scale = d.Scale;
        Hidden = d.Hidden;
        HotkeyEnabled = d.HotkeyEnabled;
        HideInFullscreen = d.HideInFullscreen;
        Display = d.Display;
        AutoUpdate = d.AutoUpdate;
        Shape = d.Shape;
        ShowClock = d.ShowClock;
        ShowPet = d.ShowPet;
        ShowXmas = d.ShowXmas;
        PetKind = d.PetKind;
        PetScale = d.PetScale;
        GameZoom = d.GameZoom;
        CenterWhilePlaying = d.CenterWhilePlaying;
        PlayerStyle = d.PlayerStyle;
        WeatherEnabled = d.WeatherEnabled;
        Theme = d.Theme;
        TabOrder = d.TabOrder;
        HiddenTabs = d.HiddenTabs;
        ShowOsd = d.ShowOsd;
        ShowBattery = d.ShowBattery;
        ShowLockKeys = d.ShowLockKeys;
        UsbAlerts = d.UsbAlerts;
        DownloadAlerts = d.DownloadAlerts;
        ShowPrivacyDots = d.ShowPrivacyDots;
        CalendarReminders = d.CalendarReminders;
        ClipboardHistory = d.ClipboardHistory;
        MicHotkey = d.MicHotkey;
        LyricsEnabled = d.LyricsEnabled;
        MutedApps = d.MutedApps;
        NotifAllowListEnabled = d.NotifAllowListEnabled;
        AllowedApps = d.AllowedApps;
        // Bilinen uygulamalar sıfırlanmaz: listede seçenek olarak kalmaları için
        PomodoroFocus = d.PomodoroFocus;
        PomodoroBreak = d.PomodoroBreak;
        Accent = d.Accent;
        NetworkAlerts = d.NetworkAlerts;
        ScreenshotAlerts = d.ScreenshotAlerts;
        PrayerEnabled = d.PrayerEnabled;
        PrayerMethod = d.PrayerMethod;
        PrayerCountdown = d.PrayerCountdown;
        PrayerAlerts = d.PrayerAlerts;
        HomeCurrency = d.HomeCurrency;
        ColorPickHotkey = d.ColorPickHotkey;
        // Oyundaki altın ve eşyalar sıfırlanmaz: kullanıcının emeği
        // Kısayollar sıfırlanmaz: kullanıcının emeği, tek tek silinebilir
        // Dil sıfırlanmaz: yeniden başlatma gerektirir
        // Seçilen şehir sıfırlanmaz: kullanıcıyı yeniden aratmamak için korunur
        Save();
    }
}
