using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using MNotification.Services;
using static MNotification.Services.Loc;

namespace MNotification;

/// <summary>Çentikte kısa süre görünen bildirim.</summary>
public sealed record PeekItem(string Title, string Text, string Glyph, ImageSource? Image)
{
    /// <summary>Ses / parlaklık göstergesi: 0..1 düzey çubuğu (yalnızca gösterge için).</summary>
    public double? Level { get; init; }
    /// <summary>Bildirime tıklanınca yapılacak iş (ör. uygulamayı ya da sürüm notlarını aç).</summary>
    public Action? Click { get; init; }
    /// <summary>Bildirimin sağındaki düğmenin yazısı ve işi (ör. "Kopyala"); null: düğme yok.</summary>
    public string? ActionText { get; init; }
    public Action? Action { get; init; }
}

/// <summary>
/// Uygulamanın merkezi: servisler (medya, Bluetooth, bildirim, güncelleme), tepsi ikonu ve kısayol
/// burada TEK kez oluşturulur; her ekrandaki çentik penceresi bunları paylaşır.
/// Böylece ikinci bir ekran yalnızca hafif bir pencere ekler, ikinci bir uygulama kopyası değil.
/// </summary>
public sealed class AppHost
{
    private readonly Dispatcher _ui;
    private readonly Dictionary<string, MainWindow> _windows = new(StringComparer.OrdinalIgnoreCase);
    private readonly CtrlWinHook _hotkey = new();
    private readonly DispatcherTimer _updateTimer;
    private TrayIcon? _tray;
    private SettingsWindow? _settingsWindow;
    private string _appliedDisplay = "";

    public AppSettings Settings { get; } = AppSettings.Load();
    public MediaService Media { get; }
    public BluetoothService Bluetooth { get; }
    public NotificationService Notifications { get; } = new();
    public UpdateService Updates { get; } = new();
    public WeatherService Weather { get; }
    public VolumeService Volume { get; }
    public BrightnessService Brightness { get; }
    public PowerService Power { get; } = new();
    public PrivacyService Privacy { get; } = new();
    public TimerService Timer { get; }
    public CalendarService Calendar { get; }
    public ClipboardService Clipboard { get; }
    public ShelfService Shelf { get; } = new();
    public StatsService Stats { get; } = new();
    public LyricsService Lyrics { get; } = new();
    public AudioService Audio { get; }
    public KeepAwakeService KeepAwake { get; } = new();
    public AirplaneService Airplane { get; } = new();
    public UsbService Usb { get; } = new();
    public DownloadService Downloads { get; }
    public NetworkService Network { get; }
    public ScreenshotService Screenshots { get; }
    public NoteService Note { get; } = new();
    public ColorPicker Picker { get; } = new();
    public PrayerService Prayer { get; }
    public CurrencyService Currency { get; } = new();
    private readonly GlobalHotkey _colorHotkey = new(GlobalHotkey.MOD_WIN | GlobalHotkey.MOD_SHIFT, 0x43 /* C */);
    /// <summary>Vakit bildirimi / geri sayımı için dakikada bir (yalnızca o ayarlar açıkken).</summary>
    private readonly DispatcherTimer _prayerTimer;
    private string _lastPrayerAlert = "";
    /// <summary>Son ekran görüntüsü uyarısı: Ekran Alıntısı Aracı hem panoya koyar hem kaydeder, iki kez gösterilmesin.</summary>
    private DateTime _lastShotPeek;
    private readonly GlobalHotkey _micHotkey = new(GlobalHotkey.MOD_CONTROL | GlobalHotkey.MOD_ALT, 0x4D /* M */);
    private readonly DispatcherTimer _weatherTimer;
    private string _weatherKey = "";
    public ObservableCollection<NotifItem> NotifItems { get; } = new();
    public int Unread { get; private set; }
    public bool NotificationAccess { get; private set; } = true;

    public event Action? NotificationsChanged;

    public AppHost(Dispatcher ui)
    {
        _ui = ui;
        Loc.Init(Settings.Language);
        Media = new MediaService(ui);
        Bluetooth = new BluetoothService(ui);
        Weather = new WeatherService(Settings);
        Volume = new VolumeService(ui);
        Brightness = new BrightnessService(ui);
        Timer = new TimerService(Settings);
        Calendar = new CalendarService(Settings);
        Clipboard = new ClipboardService(Settings);
        Audio = new AudioService(ui);
        Downloads = new DownloadService(ui);
        Network = new NetworkService(ui);
        Screenshots = new ScreenshotService(ui);
        Prayer = new PrayerService(Settings);
        _prayerTimer = new DispatcherTimer(DispatcherPriority.Background);
        _prayerTimer.Tick += (_, _) => OnPrayerMinute();
        _weatherTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(30) };
        _weatherTimer.Tick += async (_, _) => await Weather.RefreshAsync();

        // Güncelleme denetimi: açılıştan 30 sn sonra, sonra saatte bir
        _updateTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(1);
            // Arka plandaki otomatik denetim yalnızca kurulu kopyayı günceller (geliştirme kopyası etkilenmez)
            if (Settings.AutoUpdate) await Updates.CheckAsync(install: Updates.IsInstalled);
        };
    }

    public async Task StartAsync()
    {
        Settings.Changed += OnSettingsChanged;
        SystemEvents.DisplaySettingsChanged += (_, _) => _ui.InvokeAsync(() => RebuildWindows(force: true));

        _hotkey.Triggered += () => _ui.InvokeAsync(ToggleHidden);
        // Kanca UI thread'inde çalışır; çentiği kancanın içinde güncellememek için sıraya alınır
        _hotkey.LockKeyToggled += (vk, on) => _ui.InvokeAsync(() => ShowLockKey(vk, on));
        ApplyHotkey();

        _tray = new TrayIcon("MNotification");
        _tray.LeftClick += OpenSettings;
        _tray.RightClick += ShowMenu;
        _tray.DeviceChanged += Usb.Handle;
        UpdateTooltip();

        RebuildWindows(force: true);

        Media.TrackChanged += () =>
            Peek(new PeekItem(Media.Title, Media.Artist.Length > 0 ? Media.Artist : L("Şimdi çalıyor · {0}", Media.AppName),
                "", Media.Art));
        Bluetooth.ConnectionChanged += d =>
            Peek(new PeekItem(d.Name, d.IsConnected ? L("Bağlandı") : L("Bağlantı kesildi"), d.Glyph, null));
        Notifications.AppSeen += app => _ui.InvokeAsync(() =>
        {
            if (Settings.RememberNotifApp(app)) Settings.Save();
        });
        Notifications.Received += n => _ui.InvokeAsync(() =>
        {
            if (Settings.RememberNotifApp(n.App)) Settings.Save();
            // İzin listesi açıksa seçilmeyen uygulamaların bildirimleri tamamen yok sayılır
            if (!Settings.IsNotifAllowed(n.App)) return;
            NotifItems.Insert(0, n);
            while (NotifItems.Count > 20) NotifItems.RemoveAt(NotifItems.Count - 1);
            Unread++;
            NotificationsChanged?.Invoke();
            // Sessize alınan uygulamaların bildirimi listede birikir ama çentikte açılmaz
            if (Settings.MutedApps.Contains(n.App, StringComparer.OrdinalIgnoreCase)) return;
            Peek(new PeekItem(n.Title, n.Body.Length > 0 ? n.Body : n.App, "\uEA8F", n.Icon)
            {
                Click = n.AppId.Length > 0 ? () => NotificationService.OpenApp(n) : null,
                ActionText = n.HasCode ? L("Kopyala") : null,
                Action = n.HasCode ? () => CopyCode(n) : null
            });
        });
        Updates.Installing += v => Peek(new PeekItem(L("MNotification güncelleniyor"),
            L("Sürüm {0} kuruluyor, birazdan yeniden açılacak", UpdateService.Fmt(v)), "\uE896", null), urgent: true);

        // Ses / parlaklık göstergesi
        Volume.Changed += (level, muted) =>
        {
            if (!Settings.ShowOsd) return;
            int pct = (int)Math.Round(level * 100);
            string glyph = muted || pct == 0 ? "" : pct < 34 ? "" : pct < 67 ? "" : "";
            ShowOsd(new PeekItem(L("Ses"), muted ? L("Sessiz") : $"%{pct}", glyph, null) { Level = muted ? 0 : level });
        };
        Brightness.Changed += level =>
        {
            if (Settings.ShowOsd)
                ShowOsd(new PeekItem(L("Parlaklık"), $"%{level}", "", null) { Level = level / 100.0 });
        };

        // Pil
        Power.PlugChanged += (ac, pct) =>
        {
            if (Settings.ShowBattery)
                Peek(new PeekItem(ac ? L("Şarj oluyor") : L("Şarj aleti çıkarıldı"), L("Pil %{0}", pct),
                    PowerService.Glyph(pct, ac), null), urgent: true);
        };
        Power.Low += pct =>
        {
            if (Settings.ShowBattery)
                Peek(new PeekItem(L("Pil azaldı"), L("%{0} kaldı · şarj aletini takın", pct), PowerService.Glyph(pct, false), null),
                    urgent: true);
        };

        // Zamanlayıcı ve takvim
        Timer.Finished += (title, text) => Peek(new PeekItem(title, text, "", null), urgent: true);
        Calendar.Upcoming += e => Peek(new PeekItem(e.Title,
            L("{0} başlıyor", e.Start.ToString("HH:mm"))
            + (e.JoinUrl.Length > 0 ? " · " + L("katılmak için tıklayın") : e.Location.Length > 0 ? $" · {e.Location}" : ""),
            "", null)
        {
            Click = e.JoinUrl.Length > 0 ? () => OpenUrl(e.JoinUrl) : null
        }, urgent: true);

        // USB bellek / harici disk
        Usb.Arrived += (root, label, free) =>
        {
            string drive = root.TrimEnd('\\');
            string text = free >= 0 ? L("{0} · {1} boş", drive, UsbService.Size(free)) : drive;
            Peek(new PeekItem(label.Length > 0 ? label : L("USB sürücü takıldı"), text + " · " + L("açmak için tıklayın"),
                "", null) { Click = () => OpenUrl(root) });
        };
        Usb.Removed += root =>
            Peek(new PeekItem(L("USB sürücü çıkarıldı"), root.TrimEnd('\\'), "", null));

        // İndirmeler: çentikte gösterilir ve dosya rafına eklenir (raftan sürükleyip bırakılabilir)
        Downloads.Completed += path =>
        {
            Shelf.Add(new[] { path });
            var icon = Shelf.Items.FirstOrDefault(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase))?.Icon;
            Peek(new PeekItem(L("İndirme tamamlandı"), System.IO.Path.GetFileName(path) + " · " + L("rafa eklendi"),
                "", icon) { Click = () => ShowInFolder(path) });
        };

        // Ağ: bağlantı koptu / geldi / başka ağa geçildi
        Network.Changed += (before, now) =>
        {
            string name = now.Name.Length > 0 ? now.Name : now.Wifi ? "Wi-Fi" : L("Kablolu ağ");
            var item = !now.Online
                ? new PeekItem(L("İnternet bağlantısı yok"),
                    before.Name.Length > 0 ? L("{0} bağlantısı kesildi", before.Name) : L("Ağ bağlantısı kesildi"),
                    NetworkService.Glyph(now), null) { Click = () => OpenUrl("ms-settings:network-status") }
                : !before.Online
                    ? new PeekItem(L("Bağlandı"), name, NetworkService.Glyph(now), null)
                    : new PeekItem(L("Ağ değişti"), name, NetworkService.Glyph(now), null);
            Peek(item);
        };

        // Ekran görüntüsü: panoya kopyalandı (Win+Shift+S) ya da klasöre kaydedildi (Win+PrtScn)
        Clipboard.ImageCopied += (thumb, png, w, h) =>
        {
            if (DateTime.UtcNow - _lastShotPeek < TimeSpan.FromSeconds(3)) return;
            _lastShotPeek = DateTime.UtcNow;
            Peek(new PeekItem(L("Görüntü panoya kopyalandı"), $"{w}×{h} · " + L("kaydetmek için tıklayın"), "", thumb)
            {
                Click = () =>
                {
                    if (ClipboardService.SavePng(png) is { } path)
                    {
                        Shelf.Add(new[] { path });
                        ShowInFolder(path);
                    }
                },
                ActionText = L("Metni kopyala"),
                Action = () => _ = CopyTextFromImageAsync(() => Task.FromResult(png))
            });
        };
        Screenshots.Saved += (path, thumb) =>
        {
            Shelf.Add(new[] { path });
            if (DateTime.UtcNow - _lastShotPeek < TimeSpan.FromSeconds(3)) return;
            _lastShotPeek = DateTime.UtcNow;
            Peek(new PeekItem(L("Ekran görüntüsü kaydedildi"), System.IO.Path.GetFileName(path) + " · " + L("rafa eklendi"),
                "\uE8B9", thumb)
            {
                Click = () => OpenUrl(path),
                ActionText = L("Metni kopyala"),
                Action = () => _ = CopyTextFromImageAsync(() => System.IO.File.ReadAllBytesAsync(path))
            });
        };

        // Mikrofon kısayolu (Ctrl + Alt + M)
        _micHotkey.Pressed += ToggleMic;

        // Renk seçici (Win + Shift + C ya da Araçlar sekmesi)
        _colorHotkey.Pressed += StartColorPick;
        Picker.Hover += c => ShowOsd(new PeekItem(ColorPicker.Hex(c),
            L("Tıklayınca kopyalanır · sağ tık: vazgeç"), "", ColorPicker.Swatch(c)));
        Picker.Finished += OnColorPicked;

        CheckJustUpdated();

        Bluetooth.Start();
        Volume.Start();
        Brightness.Start();
        Power.Start();
        Privacy.SetEnabled(Settings.ShowPrivacyDots);
        Audio.Start();
        _micHotkey.SetEnabled(Settings.MicHotkey);
        _colorHotkey.SetEnabled(Settings.ColorPickHotkey);
        ApplyWatchers();
        ApplyPrayer();
        await Media.StartAsync();
        _ = Calendar.StartAsync();

        NotificationAccess = await Notifications.StartAsync();
        if (Demo.On)
        {
            foreach (var n in Demo.Notifications()) NotifItems.Add(n);
            Unread = 2;
            // Ekran görüntüsünde kullanıcının gerçek konumu görünmesin (kaydedilmez)
            Settings.WeatherCity = "İstanbul, Türkiye";
            Settings.WeatherLat = 41.01;
            Settings.WeatherLon = 28.979;
        }
        NotificationsChanged?.Invoke();

        if (!Updates.IsStoreVersion) _updateTimer.Start();
        _weatherKey = WeatherKey();
        if (Settings.WeatherEnabled)
        {
            _weatherTimer.Start();
            await Weather.RefreshAsync();
        }
    }

    /// <param name="urgent">Sıradaki bildirimleri beklemeden hemen göster (ör. güncelleme).</param>
    public void Peek(PeekItem item, bool urgent = false)
    {
        // Sessizdeyken çentikte bildirim açılmaz (güncelleme gibi acil olanlar hariç)
        if (!urgent && Settings.MuteNotifications) return;
        foreach (var w in _windows.Values) w.Peek(item, urgent);
    }

    /// <summary>Bildirimdeki doğrulama kodunu panoya kopyalar.</summary>
    public void CopyCode(NotifItem n)
    {
        if (!n.HasCode) return;
        ShowOsd(ClipboardText.Set(n.Code, secret: true)
            ? new PeekItem(L("{0} kopyalandı", n.Code), n.App, "\uE8C8", n.Icon)
            : new PeekItem(L("Kopyalanamadı"), L("Pano başka bir uygulamada açık, yeniden deneyin"), "\uE783", null));
    }

    private bool _readingText;

    /// <summary>Görüntüdeki yazıyı okuyup panoya kopyalar ve sonucu çentikte gösterir.</summary>
    private async Task CopyTextFromImageAsync(Func<Task<byte[]>> load)
    {
        if (_readingText) return;
        _readingText = true;
        try
        {
            ShowOsd(new PeekItem(L("Metin okunuyor…"), L("Görüntü bilgisayarınızdan çıkmaz"), "\uE8C8", null));
            var (status, text) = await OcrService.ReadAsync(await load());
            ShowOsd(status switch
            {
                OcrService.Status.Ok when ClipboardText.Set(text) =>
                    new PeekItem(L("Metin kopyalandı"), text.ReplaceLineEndings(" "), "\uE8C8", null),
                OcrService.Status.Ok =>
                    new PeekItem(L("Kopyalanamadı"), L("Pano başka bir uygulamada açık, yeniden deneyin"), "\uE783", null),
                OcrService.Status.NoText => new PeekItem(L("Metin bulunamadı"), L("Bu görüntüde okunabilen yazı yok"), "\uE783", null),
                OcrService.Status.NoLanguage =>
                    new PeekItem(L("Metin tanıma yüklü değil"), L("Windows dil ayarlarından dil paketini ekleyin"), "\uE783", null),
                _ => new PeekItem(L("Metin okunamadı"), L("Görüntü açılamadı"), "\uE783", null),
            });
        }
        catch (Exception ex)
        {
            // Dosya bu arada silinmiş / taşınmış olabilir
            App.LogError(ex);
            ShowOsd(new PeekItem(L("Metin okunamadı"), L("Görüntü açılamadı"), "\uE783", null));
        }
        finally { _readingText = false; }
    }

    /// <summary>Mikrofonu sessize alır / açar ve çentikte gösterir (kısayol ya da Denetim sekmesinden).</summary>
    public void ToggleMic()
    {
        if (!Audio.ToggleMic())
        {
            ShowOsd(new PeekItem(L("Mikrofon bulunamadı"), L("Bağlı bir mikrofon yok"), "", null));
            return;
        }
        ShowOsd(Audio.MicMuted
            ? new PeekItem(L("Mikrofon kapalı"), L("Tüm uygulamalarda sessiz · Ctrl+Alt+M ile aç"), "", null)
            : new PeekItem(L("Mikrofon açık"), L("Sizi yeniden duyabiliyorlar"), "", null));
    }

    /// <summary>Uçak modunu değiştirir ve sonucu çentikte gösterir.</summary>
    public async Task ToggleAirplaneAsync()
    {
        bool ok = await Airplane.ToggleAsync();
        if (!ok)
        {
            ShowOsd(new PeekItem(L("Uçak modu değiştirilemedi"), L("Ayarlar açılıyor"), "", null));
            OpenUrl("ms-settings:network-airplanemode");
            return;
        }
        ShowOsd(new PeekItem(Airplane.On ? L("Uçak modu açık") : L("Uçak modu kapalı"),
            Airplane.On ? L("Wi-Fi, Bluetooth ve mobil bağlantı kapalı") : L("Kablosuz bağlantılar açık"), "", null));
    }

    /// <summary>Ses / parlaklık göstergesi: bildirim sessizdeyken de görünür, öncekinin yerine hemen geçer.</summary>
    public void ShowOsd(PeekItem item)
    {
        foreach (var w in _windows.Values) w.ShowOsd(item);
    }

    /// <summary>Bir sürümün GitHub'daki yenilikler sayfasını açar.</summary>
    public static void OpenReleaseNotes(string version) =>
        OpenUrl($"https://github.com/{UpdateService.Repo}/releases/tag/v{version}");

    public static void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { App.LogError(ex); }
    }

    /// <summary>Dosyanın bulunduğu klasörü, dosya seçili olarak açar.</summary>
    public static void ShowInFolder(string path)
    {
        try
        {
            if (!System.IO.File.Exists(path)) { OpenUrl(System.IO.Path.GetDirectoryName(path) ?? path); return; }
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"");
        }
        catch (Exception ex) { App.LogError(ex); }
    }

    /// <summary>Uygulamayı yeniden başlatır (ör. dil değişince).</summary>
    public static void Restart()
    {
        if (Environment.ProcessPath is not { } exe) return;
        try
        {
            // Yeni kopya, bu kopya kapanıp tek-kopya kilidi serbest kalana kadar bekler
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, App.RestartArg) { UseShellExecute = false });
        }
        catch (Exception ex) { App.LogError(ex); return; }
        Application.Current.Shutdown();
    }

    /// <summary>
    /// Güncellemeden sonraki ilk açılışta "MNotification güncellendi" bildirimi gösterir
    /// ve indirilen kurulum dosyasını geçici klasörden siler (~46 MB yer açar).
    /// </summary>
    private void CheckJustUpdated()
    {
        string current = UpdateService.Fmt(Updates.Current);
        bool updated = Settings.LastVersion.Length > 0 && Settings.LastVersion != current;

        try
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MNotification-Update");
            if (System.IO.Directory.Exists(dir))
            {
                foreach (var file in System.IO.Directory.GetFiles(dir, "*.exe"))
                {
                    // Önceki sürümler son sürümü kaydetmiyordu: yeni indirilmiş kurulum dosyası da güncelleme işaretidir
                    var info = new System.IO.FileInfo(file);
                    if (info.Name.Contains(current) && info.LastWriteTime > DateTime.Now.AddMinutes(-15)) updated = true;
                    try { info.Delete(); } catch { }
                }
            }
        }
        catch { }

        if (Settings.LastVersion != current)
        {
            Settings.LastVersion = current;
            Settings.Save();
        }

        if (!updated) return;
        // Pencereler yerleşsin, sonra göster
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            Peek(new PeekItem(L("MNotification güncellendi"), L("Sürüm {0} yüklendi · yenilikler için tıklayın", current), "", null)
            {
                Click = () => OpenReleaseNotes(current)
            }, urgent: true);
        };
        t.Start();
    }

    // ------------------------------------------------------------------ ekranlar

    /// <summary>Ayardaki ekran seçimine göre çentik pencerelerini açar / kapatır.</summary>
    private void RebuildWindows(bool force = false)
    {
        if (!force && _appliedDisplay == Settings.Display) return;
        _appliedDisplay = Settings.Display;

        var targets = Monitors.Resolve(Settings.Display);
        var wanted = new HashSet<string>(targets.Select(m => m.Device), StringComparer.OrdinalIgnoreCase);

        foreach (var key in _windows.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            _windows[key].Close();
            _windows.Remove(key);
        }

        foreach (var m in targets)
        {
            if (_windows.TryGetValue(m.Device, out var existing))
            {
                existing.SetMonitor(m);
                continue;
            }
            var w = new MainWindow(this, m);
            _windows[m.Device] = w;
            w.Show();
        }
        Native.TrimWorkingSet();
    }

    private void OnSettingsChanged()
    {
        ApplyHotkey();
        UpdateTooltip();
        RebuildWindows();
        Privacy.SetEnabled(Settings.ShowPrivacyDots);
        _micHotkey.SetEnabled(Settings.MicHotkey);
        _colorHotkey.SetEnabled(Settings.ColorPickHotkey);
        ApplyWatchers();
        ApplyPrayer();
        if (Settings.AutoUpdate && !Updates.IsStoreVersion && !_updateTimer.IsEnabled) _updateTimer.Start();

        // Hava durumu: açıldıysa ya da konum değiştiyse hemen yenile
        string key = WeatherKey();
        if (key != _weatherKey)
        {
            _weatherKey = key;
            if (Settings.WeatherEnabled)
            {
                _weatherTimer.Start();
                _ = Weather.RefreshAsync();
            }
            else
            {
                _weatherTimer.Stop();
            }
        }
    }

    /// <summary>Ayara bağlı izleyicileri (pano, USB, indirmeler, ağ, ekran görüntüsü) ve vurgu rengini uygular.</summary>
    private void ApplyWatchers()
    {
        Accents.Apply(Settings.Accent);
        Clipboard.SetEnabled(Settings.ClipboardHistory, Settings.ScreenshotAlerts && !Demo.On);
        Usb.Enabled = Settings.UsbAlerts;
        Downloads.SetEnabled(Settings.DownloadAlerts && !Demo.On);
        Network.SetEnabled(Settings.NetworkAlerts && !Demo.On);
        Screenshots.SetEnabled(Settings.ScreenshotAlerts && !Demo.On);
    }

    // ------------------------------------------------------------------ renk seçici

    /// <summary>Açık paneli kapatır ve ekrandan renk seçmeyi başlatır.</summary>
    public void StartColorPick()
    {
        if (Picker.Active) { Picker.Cancel(); return; }
        foreach (var w in _windows.Values) w.CollapsePanel();
        Picker.Start();
    }

    private void OnColorPicked(Color? c)
    {
        if (c is not { } color)
        {
            ShowOsd(new PeekItem(L("Renk seçici"), L("Vazgeçildi"), "\uEF3C", null));
            return;
        }
        string hex = ColorPicker.Hex(color);
        for (int i = 0; i < 5; i++)
        {
            try { System.Windows.Clipboard.SetText(hex); break; }
            catch { Thread.Sleep(30); } // pano başka uygulamada açık olabilir
        }
        ShowOsd(new PeekItem(L("{0} kopyalandı", hex), $"RGB {color.R}, {color.G}, {color.B}", "", ColorPicker.Swatch(color)));
        ColorPicked?.Invoke();
    }

    /// <summary>Yeni bir renk seçildi (Araçlar sekmesindeki son renk için).</summary>
    public event Action? ColorPicked;

    // ------------------------------------------------------------------ namaz vakitleri

    /// <summary>Vakit bildirimi ya da geri sayımı açıksa dakika başında çalışan zamanlayıcıyı kurar.</summary>
    private void ApplyPrayer()
    {
        bool need = Settings.PrayerEnabled && (Settings.PrayerAlerts || Settings.PrayerCountdown);
        if (need)
        {
            _ = Prayer.EnsureAsync();
            if (!_prayerTimer.IsEnabled) SchedulePrayerTick();
        }
        else _prayerTimer.Stop();
    }

    private void SchedulePrayerTick()
    {
        var now = DateTime.Now;
        _prayerTimer.Interval = TimeSpan.FromSeconds(60 - now.Second) - TimeSpan.FromMilliseconds(now.Millisecond)
                                + TimeSpan.FromMilliseconds(200);
        _prayerTimer.Start();
    }

    private void OnPrayerMinute()
    {
        _prayerTimer.Stop();
        if (!Settings.PrayerEnabled || !(Settings.PrayerAlerts || Settings.PrayerCountdown)) return;
        _ = Prayer.EnsureAsync(); // gün değiştiyse yeniler
        var now = DateTime.Now;
        if (Settings.PrayerAlerts)
        {
            foreach (var s in Prayer.Today)
            {
                string key = s.Time.ToString("yyyyMMddHHmm");
                // Vakit girdiği dakika (ya da bilgisayar o dakikada uyuyorsa 2 dk içinde) bir kez
                if (now >= s.Time && now - s.Time < TimeSpan.FromMinutes(2) && key != _lastPrayerAlert)
                {
                    _lastPrayerAlert = key;
                    string city = Settings.WeatherCity.Split(',')[0];
                    Peek(new PeekItem(L("{0} vakti", s.Name), s.TimeText + (city.Length > 0 ? " · " + city : ""), "\uE823", null));
                }
            }
        }
        PrayerTick?.Invoke();
        SchedulePrayerTick();
    }

    /// <summary>Dakika başı: çentikteki vakit geri sayımı güncellensin.</summary>
    public event Action? PrayerTick;

    private string WeatherKey() => $"{Settings.WeatherEnabled}|{Settings.WeatherLat}|{Settings.WeatherLon}";

    private void ApplyHotkey()
    {
        _hotkey.CtrlWinEnabled = Settings.HotkeyEnabled;
        _hotkey.LockKeysEnabled = Settings.ShowLockKeys;
        _hotkey.Apply();
    }

    private void ShowLockKey(int vk, bool on)
    {
        bool caps = vk == CtrlWinHook.VK_CAPITAL;
        string text = caps
            ? (on ? L("Açık · BÜYÜK HARF") : L("Kapalı · küçük harf"))
            : (on ? L("Açık · sayı tuşları") : L("Kapalı · ok tuşları"));
        ShowOsd(new PeekItem(caps ? "Caps Lock" : "Num Lock", text, "", null));
    }

    private void UpdateTooltip() => _tray?.SetTooltip("MNotification"
        + (Settings.MuteNotifications ? " · sessiz" : "")
        + (Settings.Hidden ? " · gizli (Ctrl+Win)" : ""));

    // ------------------------------------------------------------------ bildirimler

    public void MarkRead()
    {
        if (Unread == 0) return;
        Unread = 0;
        NotificationsChanged?.Invoke();
    }

    /// <summary>Bildirimi listeden ve Windows bildirim merkezinden kaldırır.</summary>
    public void DismissNotification(NotifItem n)
    {
        NotifItems.Remove(n);
        Notifications.Dismiss(n);
        NotificationsChanged?.Invoke();
    }

    /// <summary>Kısayollar sekmesindeki bir düğmeyi çalıştırır (uygulama, dosya, klasör ya da web adresi).</summary>
    public static void Launch(Shortcut s)
    {
        string target = Environment.ExpandEnvironmentVariables(s.Target.Trim());
        if (target.Length == 0) return;
        if (LaunchItem.LooksLikeWebAddress(target)) target = "https://" + target; // "github.com" gibi yazılan adresler
        OpenUrl(target);
    }

    public void ClearNotifications()
    {
        NotifItems.Clear();
        Unread = 0;
        NotificationsChanged?.Invoke();
    }

    // ------------------------------------------------------------------ komutlar

    public void ToggleMute()
    {
        Settings.MuteNotifications = !Settings.MuteNotifications;
        Settings.Save();
    }

    public void ToggleHidden()
    {
        Settings.Hidden = !Settings.Hidden;
        Settings.Save();
    }

    public void OpenSettings() => OpenSettings(null);

    /// <param name="page">Açılacak sayfa ("tabs" gibi); null: son / ilk sayfa.</param>
    public void OpenSettings(string? page)
    {
        if (_settingsWindow != null)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
            if (page != null) _settingsWindow.ShowPage(page);
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(this);
        if (page != null) _settingsWindow.ShowPage(page);
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            Native.TrimWorkingSet();
        };
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    /// <summary>Hem tepsi ikonunda hem çentikte sağ tıkla açılan menü.</summary>
    public void ShowMenu()
    {
        _tray?.ShowMenu(new[]
        {
            new TrayIcon.MenuItem(L("Ayarlar"), OpenSettings),
            TrayIcon.MenuItem.Separator,
            new TrayIcon.MenuItem(L("Bildirimleri sessize al"), ToggleMute, Settings.MuteNotifications),
            new TrayIcon.MenuItem(L("Çentiği gizle") + "\tCtrl+Win", ToggleHidden, Settings.Hidden),
            new TrayIcon.MenuItem(L("Bilgisayar açılınca başlat"), () =>
            {
                Settings.StartWithWindows = !Settings.StartWithWindows;
                Settings.Save();
            }, Settings.StartWithWindows),
            new TrayIcon.MenuItem(Updates.IsStoreVersion ? L("Microsoft Store'da aç") : L("Güncellemeleri denetle"), () =>
            {
                if (Updates.IsStoreVersion) OpenStorePage();
                else _ = Updates.CheckAsync(install: true);
            }),
            TrayIcon.MenuItem.Separator,
            new TrayIcon.MenuItem(L("Çıkış"), () => Application.Current.Shutdown())
        });
    }

    /// <summary>Store sürümünde uygulamanın Store sayfasını (güncellemeler, puanlama) açar.</summary>
    public static void OpenStorePage()
    {
        try
        {
            string pfn = global::Windows.ApplicationModel.Package.Current.Id.FamilyName;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                $"ms-windows-store://pdp/?PFN={pfn}") { UseShellExecute = true });
        }
        catch (Exception ex) { App.LogError(ex); }
    }

    public void Shutdown()
    {
        _hotkey.Dispose();
        _tray?.Dispose();
        Volume.Dispose();
        Brightness.Dispose();
        Clipboard.Dispose();
        Audio.Dispose();
        Downloads.Dispose();
        Network.Dispose();
        Screenshots.Dispose();
        _micHotkey.Dispose();
        _colorHotkey.Dispose();
        Picker.Dispose();
        Note.Flush();
        if (KeepAwake.Active) KeepAwake.Stop();
    }
}
