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

/// <summary>
/// Bir ekrandaki çentik. Servisler <see cref="AppHost"/>'ta tek kez çalışır; bu pencere yalnızca gösterir.
/// </summary>
public partial class MainWindow : Window
{
    private enum Mode { Compact, Peek, Expanded }

    private readonly AppHost _host;
    private readonly AppSettings _settings;
    private readonly MediaService _media;
    private MonitorInfo _monitor;

    private readonly Queue<PeekItem> _peekQueue = new();
    private readonly DispatcherTimer _hoverTimer, _leaveTimer, _peekTimer, _trimTimer, _fullscreenTimer, _progressTimer;
    private readonly DispatcherTimer _rehideTimer, _revealCheckTimer, _clockTimer;
    private readonly Storyboard? _eq;
    private bool _eqRunning;
    // Retro çalar: spektrum animasyonu, kayan şarkı adı, kalan süre gösterimi
    private Storyboard? _retroSpectrum;
    private bool _retroSpectrumRunning;
    private string _retroMarqueeText = "";
    private bool _retroMarqueeRunning;
    private bool _retroRemaining;
    private Mode _mode = Mode.Compact;
    private bool _hiddenForFullscreen;
    private IntPtr _hwnd;
    private bool _closed;

    /// <summary>Gizli moddayken fare üst kenara gelip çentiği indirdi mi.</summary>
    private bool _revealed;
    private bool _slidUp;
    private bool _wasHidden;

    // İleri / geri sarma
    private bool _seeking;
    // Açık panelde imlecin gerçek yerini yoklayan yedek kapanma denetimi
    private DispatcherTimer _outsideTimer = null!;
    private bool _cursorWasInside;
    private int _outsideMisses;
    private TimeSpan _seekDuration;
    private TimeSpan _pendingSeek;
    private DateTime _pendingSeekUntil;

    // Ölçeklenmemiş pencere boyutu
    // Yükseklik: en büyük karakter + başının üstündeki pay sığsın (pencerenin boş kısmı tıklamayı geçirir)
    private const double BaseWidth = 560, BaseHeight = 290;
    private const double ExpandedWidth = 520;

    // Kısa bildirime tıklanınca yapılacak iş
    private Action? _peekClick;
    private bool _peekIsOsd;
    // Canlı sekmeler: yalnızca panel açık ve sekme seçiliyken çalışır
    private readonly DispatcherTimer _lyricsTimer;
    private readonly DispatcherTimer _controlTimer;
    private bool _statsOn;
    private bool _btOpen;
    // Raftan dışarı sürükleme
    private Point _dragStart;
    private bool _draggingOut;
    private readonly PanelPet _pet;
    private readonly XmasDecor _xmas;
    private readonly PixelGame _game;

    public MainWindow(AppHost host, MonitorInfo monitor)
    {
        _host = host;
        _settings = host.Settings;
        _media = host.Media;
        _monitor = monitor;
        _wasHidden = _settings.Hidden;

        InitializeComponent();

        _pet = new PanelPet(PetLayer, TabPill, Island);
        _xmas = new XmasDecor(XmasLayer, XmasWrapLayer, SantaLayer, Island);
        _game = new PixelGame(GamePanel);
        _game.EscapePressed += () => SetMode(Mode.Compact);
        // Oyun tuşları pencere düzeyinde yakalanır: etkinleşme sırasında odak oyun alanından kayabiliyor
        PreviewKeyDown += (_, e) =>
        {
            if (GameKeys) _game.HandleKey(e, true);
        };
        PreviewKeyUp += (_, e) => { if (GameKeys) _game.HandleKey(e, false); };
        // Karakter panelin dışında bırakılırsa MouseLeave gelmeyebilir: kapanma denetimini elle başlat
        _pet.Released += () => { if (_mode == Mode.Expanded) _leaveTimer?.Start(); };
        ApplyPet();

        BtList.ItemsSource = host.Bluetooth.Devices;
        NotifList.ItemsSource = host.NotifItems;
        CalendarList.ItemsSource = host.Calendar.Events;
        ClipList.ItemsSource = host.Clipboard.Items;
        ShelfList.ItemsSource = host.Shelf.Items;
        // Liste şablonlarındaki ipuçları (şablonlar sonradan oluştuğu için kaynaktan, çevrilmiş olarak)
        Resources["MuteAppTip"] = L("Bu uygulamanın bildirimlerini çentikte gösterme");
        Resources["OpenAppTip"] = L("Uygulamayı aç");
        Resources["DismissTip"] = L("Kapat (Windows bildirim merkezinden de kaldırır)");

        _lyricsTimer = MakeTimer(300, UpdateLyricsLine, repeat: true);
        _controlTimer = MakeTimer(2000, () => _ = _host.Audio.RefreshAppsAsync(), repeat: true);
        OutputList.ItemsSource = host.Audio.Outputs;
        AppVolumeList.ItemsSource = host.Audio.Apps;
        PeekView.MouseLeftButtonUp += (_, _) =>
        {
            var click = _peekClick;
            if (click == null) return;
            _peekClick = null;
            SetMode(Mode.Compact);
            click();
        };
        HookShelfDrop();

        // IsMouseOver eski kalabilir: imleç dışarıdayken açılırsa MouseLeave hiç gelmez ve panel açık kalır
        _hoverTimer = MakeTimer(140, () => { if (CursorOverIsland()) SetMode(Mode.Expanded); });
        _leaveTimer = MakeTimer(350, () =>
        {
            // Not / hesap kutusuna yazarken fare dışarı çıksa da panel açık kalır (Esc ya da dışarı tıklama kapatır)
            // Karakter sürüklenirken bekle; bırakılınca yeniden bakılır
            if (_pet.Held) { _leaveTimer!.Start(); return; }
            // IsMouseOver, sürükleme (fare yakalama) pencerenin dışında bitince eski kalabilir: imlecin gerçek yerine bak
            if (CursorOverIsland() || IsTyping) return;
            // İlerleme çubuğu sürükleniyor: bırakılınca yeniden bak (vazgeçme)
            if (_seeking) { _leaveTimer!.Start(); return; }
            if (_peekQueue.Count > 0) ShowPeekNow(_peekQueue.Dequeue());
            else SetMode(Mode.Compact);
        });
        // Karakterle oynarken fare yakalanıp bırakılınca WPF'nin IsMouseOver'ı eski kalabiliyor ve MouseLeave
        // hiç gelmiyor; panel açık kalıyordu. İmleç panele bir kez girdiyse ve artık dışındaysa kapat.
        // (Kısayolla açılan panelde imleç hiç girmediğinden bu denetim onu kapatmaz.)
        _outsideTimer = MakeTimer(400, () =>
        {
            if (_mode != Mode.Expanded) { _outsideTimer.Stop(); return; }
            bool busy = _pet.Held || _seeking || IsTyping || _draggingOut || Mouse.LeftButton == MouseButtonState.Pressed;
            if (CursorOverIsland()) { _cursorWasInside = true; _outsideMisses = 0; return; }
            if (busy || !_cursorWasInside) { _outsideMisses = 0; return; }
            if (++_outsideMisses < 2) return;
            _outsideMisses = 0;
            _leaveTimer.Stop();
            if (_peekQueue.Count > 0) ShowPeekNow(_peekQueue.Dequeue());
            else SetMode(Mode.Compact);
        }, repeat: true);
        _peekTimer = MakeTimer(3500, () =>
        {
            if (_mode != Mode.Peek) return;
            if (_peekQueue.Count > 0) ShowPeekNow(_peekQueue.Dequeue());
            else SetMode(Mode.Compact);
        });
        _rehideTimer = MakeTimer(700, () =>
        {
            if (Island.IsMouseOver || HotZone.IsMouseOver || _mode != Mode.Compact) return;
            _revealed = false;
            ApplySlide();
        });
        _revealCheckTimer = MakeTimer(320, () =>
        {
            if (CursorOverIsland()) _hoverTimer.Start();
            else _rehideTimer.Start();
        });
        _trimTimer = MakeTimer(3000, () => { if (_mode == Mode.Compact) Native.TrimWorkingSet(); });
        _fullscreenTimer = MakeTimer(2000, CheckFullscreen, repeat: true);
        _progressTimer = MakeTimer(1000, UpdateProgress, repeat: true);
        _eq = (Storyboard)Resources["EqStoryboard"];

        // Saat: her dakika başında bir kez güncellenir (saniyelik zamanlayıcı yok = CPU tasarrufu)
        _clockTimer = new DispatcherTimer(DispatcherPriority.Background);
        _clockTimer.Tick += (_, _) => UpdateClock();

        Island.MouseEnter += (_, _) => { _leaveTimer.Stop(); _hoverTimer.Start(); };
        Island.MouseLeave += (_, _) =>
        {
            _hoverTimer.Stop();
            if (_mode == Mode.Expanded) _leaveTimer.Start();
            else if (_settings.Hidden && _revealed) _rehideTimer.Start();
        };
        Island.MouseRightButtonUp += (_, e) => { e.Handled = true; _host.ShowMenu(); };
        HotZone.MouseEnter += (_, _) => Reveal();

        HookSeekBar();
        BuildRetroPlayer();

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.MakeToolWindow(_hwnd);
            ApplyLayout(); // gösterilmeden önce doğru ekrana yerleş
        };
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(PositionWindow, DispatcherPriority.Background);
        Loaded += (_, _) => Init();
        Closed += (_, _) => Detach();
    }

    private void Init()
    {
        _settings.Changed += OnSettingsChanged;
        _media.Changed += UpdateMedia;
        _media.TimelineChanged += UpdateProgress;
        _host.NotifItems.CollectionChanged += OnNotifAdded;
        _host.NotificationsChanged += UpdateNotifUi;
        _host.Bluetooth.Devices.CollectionChanged += OnBtChanged;
        _host.Weather.Changed += UpdateWeather;
        _host.Timer.Changed += UpdateTimerUi;
        _host.Calendar.Changed += UpdateCalendarUi;
        _host.Privacy.Changed += UpdatePrivacy;
        _host.Stats.Changed += UpdateStatsUi;
        _host.Lyrics.Changed += UpdateLyricsUi;
        _host.Clipboard.Items.CollectionChanged += OnClipChanged;
        _host.Shelf.Items.CollectionChanged += OnShelfChanged;
        _host.Audio.MicChanged += UpdateQuickUi;
        _host.KeepAwake.Changed += UpdateQuickUi;
        _host.Audio.Apps.CollectionChanged += OnAppsChanged;
        _host.Note.Changed += OnNoteChanged;
        _host.ColorPicked += UpdateToolTiles;
        _host.Prayer.Changed += UpdateDailyUi;
        _host.Currency.Changed += OnCurrencyChanged;
        _host.PrayerTick += UpdatePrayerCompact;
        HookTyping(NoteBox);
        HookTyping(CalcBox);
        CalcBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; CopyCalcResult(); }
        };
        Deactivated += (_, _) =>
        {
            // Kullanıcı başka bir yere tıkladı: odağı geri vermeye çalışma, yalnızca çentiği eski hâline getir
            _prevForeground = IntPtr.Zero;
            _game.Pause();
            Native.SetActivatable(_hwnd, false);
            if (_mode == Mode.Expanded && !CursorOverIsland()) SetMode(Mode.Compact);
        };

        Translate(this);
        ApplyTabs();
        UpdateLaunch();
        UpdateTimerUi();
        UpdateCalendarUi();
        UpdatePrivacy();
        OnClipChanged(null, EventArgs.Empty);
        OnShelfChanged(null, EventArgs.Empty);
        UpdateQuickUi();
        OnAppsChanged(null, EventArgs.Empty);
        ApplyFont();
        ApplyShape();
        ApplyPlayerStyle();
        UpdateWeather();
        UpdateClock();
        UpdateMuteUi();
        SetMode(Mode.Compact);
        UpdateMedia();
        UpdateNotifUi();
        OnBtChanged(null, EventArgs.Empty);
        _fullscreenTimer.Start();
        _trimTimer.Start();
    }

    private void Detach()
    {
        _closed = true;
        _game.Active = false;
        _settings.Changed -= OnSettingsChanged;
        _media.Changed -= UpdateMedia;
        _media.TimelineChanged -= UpdateProgress;
        _host.NotifItems.CollectionChanged -= OnNotifAdded;
        _host.NotificationsChanged -= UpdateNotifUi;
        _host.Bluetooth.Devices.CollectionChanged -= OnBtChanged;
        _host.Weather.Changed -= UpdateWeather;
        _host.Timer.Changed -= UpdateTimerUi;
        _host.Calendar.Changed -= UpdateCalendarUi;
        _host.Privacy.Changed -= UpdatePrivacy;
        _host.Stats.Changed -= UpdateStatsUi;
        _host.Lyrics.Changed -= UpdateLyricsUi;
        _host.Clipboard.Items.CollectionChanged -= OnClipChanged;
        _host.Shelf.Items.CollectionChanged -= OnShelfChanged;
        _host.Audio.MicChanged -= UpdateQuickUi;
        _host.KeepAwake.Changed -= UpdateQuickUi;
        _host.Audio.Apps.CollectionChanged -= OnAppsChanged;
        _host.Note.Changed -= OnNoteChanged;
        _host.ColorPicked -= UpdateToolTiles;
        _host.Prayer.Changed -= UpdateDailyUi;
        _host.Currency.Changed -= OnCurrencyChanged;
        _host.PrayerTick -= UpdatePrayerCompact;
        foreach (var t in new[] { _hoverTimer, _leaveTimer, _peekTimer, _trimTimer, _fullscreenTimer, _progressTimer, _outsideTimer, _rehideTimer, _revealCheckTimer, _clockTimer, _lyricsTimer, _controlTimer })
            t.Stop();
        if (_statsOn) { _statsOn = false; _host.Stats.Release(); }
        _eq?.Stop(this);
        BtList.ItemsSource = null;
        NotifList.ItemsSource = null;
        CalendarList.ItemsSource = null;
        ClipList.ItemsSource = null;
        ShelfList.ItemsSource = null;
        LaunchList.ItemsSource = null;
        OutputList.ItemsSource = null;
        AppVolumeList.ItemsSource = null;
    }

    private void OnBtChanged(object? sender, EventArgs e) => BtEmpty.Visibility = Vis(_host.Bluetooth.Devices.Count == 0);

    // ---------------------------------------------------------------- ekran / ayarlar

    public void SetMonitor(MonitorInfo m)
    {
        _monitor = m;
        PositionWindow();
    }

    /// <summary>Yeni bildirim listenin başına eklenince canavar heyecanla zıplar.</summary>
    private void OnNotifAdded(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add && e.NewStartingIndex == 0)
            _pet.Excite();
    }

    // ---------------------------------------------------------------- panel karakteri

    /// <summary>Açık panelde sekme şeridinin altında kalan içerik (212) + alt boşluk (11).</summary>
    private const double ExpandedContentAndBottom = 223;

    /// <summary>Sekme şeridinin üstündeki boşluk: karakter açıksa onun boyu kadar, kapalıysa 10.</summary>
    private double PetTopSpace() => Math.Max(
        _settings.ShowPet ? Math.Ceiling(PanelPet.SpaceAbove(_settings.PetScale) + 1) : 10,
        _settings.ShowXmas ? 34 : 10); // yılbaşı ağacı sağ üstte sekmelerin üstüne binmesin

    private void ApplyPet()
    {
        _pet.Configure(_settings.PetKind, _settings.PetScale);
        _pet.Enabled = _settings.ShowPet;
        _pet.Festive = _settings.ShowXmas; // yılbaşında karakterin başında Noel Baba şapkası
        _game.Snowy = _settings.ShowXmas;  // yılbaşında oyun karlı
        bool xmasChanged = _xmas.Enabled != _settings.ShowXmas;
        _xmas.Island = IsIsland;
        _xmas.Enabled = _settings.ShowXmas;
        _xmas.ShowTree = _mode != Mode.Peek;
        if (xmasChanged && _mode == Mode.Compact && IsLoaded) SetMode(Mode.Compact); // ağaç için genişlik
        double top = PetTopSpace();
        bool resized = Math.Abs(ExpandedView.Margin.Top - top) > 0.1;
        ExpandedView.Margin = new Thickness(16, top, 16, 11);
        CompactView.Margin = new Thickness(10, 0, 12 + (_settings.ShowXmas ? XmasDecor.CompactTreeSpace : 0), 0);
        SetTile(PetTile, _settings.ShowPet);
        PetTileState.Text = OnOff(_settings.ShowPet);
        SetTile(XmasTile, _settings.ShowXmas);
        XmasTileState.Text = OnOff(_settings.ShowXmas);
        if (resized && _mode == Mode.Expanded && IsLoaded) SetMode(Mode.Expanded);
    }

    private void PetTile_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowPet = !_settings.ShowPet;
        _settings.Save(); // ayarlar penceresi ve diğer ekranlar da güncellensin
    }

    private void XmasTile_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowXmas = !_settings.ShowXmas;
        _settings.Save();
    }

    private void OnSettingsChanged()
    {
        if (_closed) return;
        ApplyPet();
        ApplyLayout();
        ApplyFont();
        ApplyShape();
        ApplyPlayerStyle();
        UpdateWeather();
        ApplyTabs();
        UpdateLaunch();
        UpdatePrivacy();
        bool clockWas = CompactClock.Visibility == Visibility.Visible;
        bool mutedWas = CompactMuted.Visibility == Visibility.Visible;
        bool centerChanged = _centerWas != _settings.CenterWhilePlaying;
        _centerWas = _settings.CenterWhilePlaying;
        UpdateClock();
        UpdateMuteUi();
        if ((clockWas != CompactClockShown || mutedWas != _settings.MuteNotifications || centerChanged) && _mode == Mode.Compact)
            SetMode(Mode.Compact); // genişlik
        else SyncLyricsTimer();

        if (!_settings.HideInFullscreen && _hiddenForFullscreen)
        {
            _hiddenForFullscreen = false;
            Show();
        }

        if (_settings.Hidden != _wasHidden)
        {
            _wasHidden = _settings.Hidden;
            _revealed = false;
            if (_settings.Hidden && _mode == Mode.Expanded) SetMode(Mode.Compact);
        }
        ApplySlide();
    }

    private bool IsIsland => _settings.Shape == AppSettings.ShapeIsland;
    private string _appliedShape = "";

    private static readonly Brush NotchBorder = Frozen(new LinearGradientBrush(new GradientStopCollection
    {
        new(Color.FromArgb(0x00, 0, 0, 0), 0), new(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF), 0.6),
        new(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF), 1)
    }, 90));
    // Ada: iPhone'daki gibi neredeyse görünmez ince kenar (koyu duvar kağıdında da seçilsin diye)
    private static readonly Brush IslandBorder = Frozen(new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)));

    private static Brush Frozen(Brush b) { b.Freeze(); return b; }

    /// <summary>Çentik (üste yapışık) ya da Dynamic Island (yüzen hap) görünümünü uygular.</summary>
    private void ApplyShape()
    {
        if (_appliedShape == _settings.Shape) return;
        _appliedShape = _settings.Shape;
        Island.Margin = IsIsland ? new Thickness(0, 8, 0, 0) : new Thickness(0);
        Island.BorderThickness = IsIsland ? new Thickness(1) : new Thickness(1, 0, 1, 1);
        Island.BorderBrush = IsIsland ? IslandBorder : NotchBorder;
        // İki görünümde de saf siyah zemin. (Önceden çentikte ClearValue ile XAML'deki zemin de siliniyordu:
        // adadan çentiğe geçince çentik şeffaf kalıyor, fare içinden geçtiği için üzerine gelince açılmıyordu.)
        Island.Background = Brushes.Black;
        if (IsLoaded) SetMode(_mode);
    }

    /// <summary>Ortada saat: müzik yokken "saati göster" ayarına, müzik varken "müzik çalarken ortada" ayarına göre.</summary>
    private bool CompactClockShown =>
        _settings.ShowClock && (!_media.HasMedia || _settings.CenterWhilePlaying == AppSettings.CenterClock);

    /// <summary>Müzik varken ortada şarkı sözü gösterilecek mi.</summary>
    private bool CompactLyricsMode => _media.HasMedia && _settings.CenterWhilePlaying == AppSettings.CenterLyrics;

    private double CompactBaseWidth() =>
        !_media.HasMedia ? (_settings.ShowClock ? 196 : 170)
        : _settings.CenterWhilePlaying switch
        {
            AppSettings.CenterLyrics => 340,
            AppSettings.CenterOff => 200,
            _ => 236
        };

    private double CompactExtraWidth() =>
        (_settings.MuteNotifications ? 20 : 0)
        + CompactPrayerWidth()
        + (_host.Timer.Active ? 58 : 0)
        + (MicDot.Visibility == Visibility.Visible ? 11 : 0)
        + (CompactMicOff.Visibility == Visibility.Visible ? 18 : 0)
        + (CompactAwake.Visibility == Visibility.Visible ? 18 : 0)
        + (CamDot.Visibility == Visibility.Visible ? 13 : 0);

    private void UpdateClock()
    {
        var now = DateTime.Now;
        CompactClock.Text = now.ToString("HH:mm");
        CompactClock.Visibility = Vis(CompactClockShown);
        if (_mode == Mode.Expanded) ClockText.Text = now.ToString("HH:mm");
        UpdatePrayerCompact();
        if (_mode == Mode.Expanded && TabDaily.IsChecked == true) UpdateDailyUi();
        // Bir sonraki dakikanın başında tekrar
        _clockTimer.Interval = TimeSpan.FromSeconds(60 - now.Second) - TimeSpan.FromMilliseconds(now.Millisecond) + TimeSpan.FromMilliseconds(50);
        _clockTimer.Start();
    }

    private void ApplyLayout()
    {
        double s = Math.Clamp(_settings.Scale, AppSettings.MinScale, AppSettings.MaxScale);
        Root.LayoutTransform = Math.Abs(s - 1) < 0.001 ? Transform.Identity : new ScaleTransform(s, s);
        Width = BaseWidth * s;
        Height = (BaseHeight + (IsRetro ? RetroPlaylistExtra : 0)) * s; // retro modda çalma listesine yer
        PositionWindow();
    }

    private void ApplyFont()
    {
        try { FontFamily = new FontFamily(_settings.FontFamily + ", Segoe UI"); } catch { }
    }

    /// <summary>Pencereyi kendi ekranının üst ortasına yerleştirir (farklı DPI'lı ekranlarda da).</summary>
    private void PositionWindow()
    {
        if (_hwnd == IntPtr.Zero || _closed) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        int pxWidth = (int)Math.Round(Width * dpi.DpiScaleX);
        int x = _monitor.Left + (_monitor.Width - pxWidth) / 2;
        Native.MoveTo(_hwnd, x, _monitor.Top);
    }

    private void CheckFullscreen()
    {
        bool fs = _settings.HideInFullscreen && Native.IsFullscreenOn(_monitor);
        if (!fs && !_hiddenForFullscreen) Native.BringToTop(_hwnd);
        if (fs == _hiddenForFullscreen) return;
        _hiddenForFullscreen = fs;
        if (fs) Hide();
        else { Show(); Native.BringToTop(_hwnd); }
        UpdateEqualizer();
    }

    // ---------------------------------------------------------------- durum / animasyon

    private void SetMode(Mode m)
    {
        _mode = m;
        (double w, double h, double r, FrameworkElement view) = m switch
        {
            // Üstteki boşluk, sekme şeridinin üstünde gezinen karakterin yeri (boyuna göre)
            Mode.Expanded => (ExpandedWidth, PetTopSpace() + ExpandedContentAndBottom + RetroExtraHeight(), 30d, (FrameworkElement)ExpandedView),
            Mode.Peek => (384d, PeekLevel.Visibility == Visibility.Visible ? 74d : 66d, 24d, (FrameworkElement)PeekView),
            _ => (CompactBaseWidth() + CompactExtraWidth() + (_settings.ShowXmas ? XmasDecor.CompactTreeSpace : 0),
                  32d, 16d, (FrameworkElement)CompactView)
        };
        if (m == Mode.Compact)
        {
            CompactClock.Visibility = Vis(CompactClockShown);
            // Söz ortada kalsın ve soldaki kapak / sağdaki simgelerin altına girmesin
            CompactLyric.MaxWidth = Math.Max(60, w - 2 * Math.Max(38, CompactExtraWidth() + 34));
        }
        // Dynamic Island: tamamen yuvarlak hap (kompakt ve kısa bildirimde yarıçap = yüksekliğin yarısı),
        // açık panelde iPhone'daki gibi çok yuvarlak köşeler
        if (IsIsland) r = m == Mode.Expanded ? 42 : h / 2;

        if (m == Mode.Expanded)
        {
            ClockText.Text = DateTime.Now.ToString("HH:mm");
            if (TabNotif.IsChecked == true) _host.MarkRead();
            UpdateProgress();
            _progressTimer.Start();
            if (!_outsideTimer.IsEnabled) { _cursorWasInside = CursorOverIsland(); _outsideMisses = 0; _outsideTimer.Start(); }
        }
        else
        {
            _progressTimer.Stop();
            _outsideTimer.Stop();
        }

        if (m != Mode.Peek) _peekClick = null;
        if (m != Mode.Expanded) EndTyping();
        if (m != Mode.Compact) Native.BringToTop(_hwnd);
        SyncLiveTabs();
        Island.CornerRadius = IsIsland ? new CornerRadius(r) : new CornerRadius(0, 0, r, r);
        _xmas.Island = IsIsland;
        _xmas.ShowTree = m != Mode.Peek;
        AnimateSize(w, h);
        ShowView(view);
        UpdateAmbient();
        ApplySlide();

        if (m == Mode.Compact)
        {
            _trimTimer.Stop(); _trimTimer.Start();
            if (_settings.Hidden && _revealed) { _rehideTimer.Stop(); _rehideTimer.Start(); }
        }
    }

    private void AnimateSize(double w, double h)
    {
        var dur = new Duration(TimeSpan.FromMilliseconds(340));
        var ease = new BackEase { Amplitude = 0.22, EasingMode = EasingMode.EaseOut };
        Island.BeginAnimation(WidthProperty, new DoubleAnimation(w, dur) { EasingFunction = ease });
        Island.BeginAnimation(HeightProperty, new DoubleAnimation(h, dur) { EasingFunction = ease });
    }

    private void ShowView(FrameworkElement view)
    {
        foreach (var v in new FrameworkElement[] { CompactView, PeekView, ExpandedView })
        {
            if (v == view) continue;
            v.BeginAnimation(OpacityProperty, null);
            v.Opacity = 0;
            v.Visibility = Visibility.Collapsed;
        }
        if (view.Visibility == Visibility.Visible && view.Opacity >= 1) return;

        view.Visibility = Visibility.Visible;
        view.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
        {
            BeginTime = TimeSpan.FromMilliseconds(110)
        });
    }

    // ---------------------------------------------------------------- gizleme (Ctrl + Win)

    /// <summary>Gizli moddaysa ve fare yoksa çentiği yukarı kaydırır; aksi halde aşağı indirir.</summary>
    private void ApplySlide()
    {
        bool up = _settings.Hidden && !_revealed && _mode == Mode.Compact;
        HotZone.Visibility = Vis(up);
        if (up != _slidUp)
        {
            _slidUp = up;
            var anim = new DoubleAnimation(up ? -60 : 0, TimeSpan.FromMilliseconds(up ? 260 : 300))
            {
                EasingFunction = up
                    ? new CubicEase { EasingMode = EasingMode.EaseIn }
                    : new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut }
            };
            Slide.BeginAnimation(TranslateTransform.YProperty, anim);
        }
        UpdateEqualizer();
    }

    /// <summary>Fare ekranın üst kenarına geldi: çentiği indir.</summary>
    private void Reveal()
    {
        if (!_settings.Hidden || _revealed) return;
        _revealed = true;
        Native.BringToTop(_hwnd);
        ApplySlide();
        _revealCheckTimer.Stop();
        _revealCheckTimer.Start();
    }

    // ---------------------------------------------------------------- kısa bildirim (peek)

    public void Peek(PeekItem item, bool urgent = false)
    {
        if (_closed || _hiddenForFullscreen) return;
        if (urgent)
        {
            // Sırayı beklemeden hemen göster (panel açık olsa bile)
            _hoverTimer.Stop();
            _leaveTimer.Stop();
            ShowPeekNow(item);
            return;
        }
        if (_mode == Mode.Expanded) return;
        if (_mode == Mode.Peek)
        {
            if (_peekQueue.Count < 5) _peekQueue.Enqueue(item);
            return;
        }
        ShowPeekNow(item);
    }

    /// <summary>Ses / parlaklık göstergesi: sırayı beklemez, açık gösterge varsa yerinde günceller.</summary>
    public void ShowOsd(PeekItem item)
    {
        if (_closed || _hiddenForFullscreen || _mode == Mode.Expanded) return;
        // Bir bildirim gösteriliyorsa onu kaybetme: gösterge bitince sıradan devam etsin
        if (_mode == Mode.Peek && !_peekIsOsd && _peekQueue.Count < 5)
            _peekQueue.Enqueue(new PeekItem(PeekTitle.Text, PeekText.Text, PeekGlyph.Text, PeekArtBrush.ImageSource as ImageSource));
        ShowPeekNow(item, osd: true);
    }

    private void ShowPeekNow(PeekItem p, bool osd = false)
    {
        bool sameOsd = osd && _peekIsOsd && _mode == Mode.Peek;
        _peekIsOsd = osd;
        PeekTitle.Text = p.Title;
        PeekText.Text = p.Text;
        PeekArtBrush.ImageSource = p.Image;
        PeekGlyph.Text = p.Image == null ? p.Glyph : "";
        _peekClick = p.Click;
        PeekView.Cursor = p.Click != null ? Cursors.Hand : null;

        bool level = p.Level != null;
        bool levelChanged = (PeekLevel.Visibility == Visibility.Visible) != level;
        PeekLevel.Visibility = Vis(level);
        if (level)
        {
            double w = Math.Max(0, PeekLevel.ActualWidth > 0 ? PeekLevel.ActualWidth : 300);
            PeekLevelFill.Width = w * Math.Clamp(p.Level!.Value, 0, 1);
        }

        // Gösterge yerinde güncellenir (yanıp sönmesin)
        if (!sameOsd || levelChanged)
        {
            if (_mode == Mode.Peek) PeekView.Opacity = 0;
            SetMode(Mode.Peek);
            _peekClick = p.Click;
        }
        _peekTimer.Interval = TimeSpan.FromMilliseconds(osd ? 1600 : 3500);
        _peekTimer.Stop();
        _peekTimer.Start();
    }

    // ---------------------------------------------------------------- medya

    private void UpdateMedia()
    {
        if (_closed) return;
        bool has = _media.HasMedia;
        MediaTitle.Text = has ? _media.Title : L("Şu anda çalan bir şey yok");
        MediaArtist.Text = has ? _media.Artist : "";
        MediaApp.Text = has ? _media.AppName : "";
        MediaArtBrush.ImageSource = _media.Art;
        MediaArtGlyph.Visibility = Vis(_media.Art == null);
        PlayBtn.Content = _media.IsPlaying ? "" : "";
        PrevBtn.IsEnabled = PlayBtn.IsEnabled = NextBtn.IsEnabled = has;
        ProgressTrack.Cursor = _media.CanSeek ? Cursors.Hand : null;

        CompactArtBox.Visibility = Vis(has);
        CompactArtBrush.ImageSource = _media.Art;
        CompactArtGlyph.Visibility = Vis(_media.Art == null);
        MediaAppGlyph.Visibility = Vis(has);
        UpdateRetroMedia();

        if (_mode == Mode.Compact) SetMode(Mode.Compact); // genişliği ayarla
        else { UpdateAmbient(); UpdateEqualizer(); UpdateProgress(); }
    }

    /// <summary>Kapak resminden bulanık arka plan, yalnızca panel açıkken.</summary>
    private void UpdateAmbient()
    {
        bool show = _mode == Mode.Expanded && _media.AmbientArt != null;
        AmbientBrush.ImageSource = _media.AmbientArt;
        // Kapak arka planı yokken (müzik çalmıyor) panelin üstünde hafif parıltı
        GlowLayer.Visibility = Vis(_mode == Mode.Expanded && !show);
        if (show == (AmbientLayer.Visibility == Visibility.Visible)) return;

        if (show)
        {
            AmbientLayer.Visibility = Visibility.Visible;
            AmbientLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(400)));
        }
        else
        {
            AmbientLayer.BeginAnimation(OpacityProperty, null);
            AmbientLayer.Opacity = 0;
            AmbientLayer.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>Ekolayzer yalnızca çentik görünür ve müzik çalıyorken animasyon yapar (CPU tasarrufu).</summary>
    private void UpdateEqualizer()
    {
        bool run = _mode == Mode.Compact && _media.HasMedia && _media.IsPlaying && !_hiddenForFullscreen && !_slidUp;
        bool eq = _media.HasMedia && _media.IsPlaying;
        _pet.Dancing = eq;
        EqPanel.Visibility = Vis(eq);
        CompactRight.Visibility = Vis(!eq);
        CompactDot.Visibility = Vis(_host.Unread > 0);
        SyncLyricsTimer();
        SyncRetroAnimations();
        if (run == _eqRunning || _eq == null) return;
        _eqRunning = run;
        if (run) _eq.Begin(this, true);
        else _eq.Stop(this);
    }

    private void UpdateProgress()
    {
        if (_closed || _seeking || _mode != Mode.Expanded) return;
        var p = _media.HasMedia ? _media.GetProgress() : null;
        ProgressRow.Visibility = Vis(p != null);
        if (p == null) { ShowRetroPosition(null, null); return; }
        var (pos, dur) = p.Value;

        // Sarmadan hemen sonra kaynak uygulama yeni konumu bildirene kadar çubuk geri zıplamasın
        if (DateTime.Now < _pendingSeekUntil)
            pos = _pendingSeek + (_media.IsPlaying ? DateTime.Now - (_pendingSeekUntil - TimeSpan.FromSeconds(1.5)) : TimeSpan.Zero);

        _media.NoteDuration(dur);
        if (IsRetro) UpdateRetroListInfo();
        ShowPosition(pos, dur);
    }

    private void ShowPosition(TimeSpan pos, TimeSpan dur)
    {
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
        if (pos > dur) pos = dur;
        PosText.Text = Fmt(pos);
        DurText.Text = Fmt(dur);
        double w = ProgressTrack.ActualWidth;
        double fill = w > 0 && dur.TotalSeconds > 0 ? w * pos.TotalSeconds / dur.TotalSeconds : 0;
        ProgressFill.Width = Math.Max(4, fill);
        SeekKnob.Margin = new Thickness(Math.Clamp(fill - 6, 0, Math.Max(0, w - 12)), 0, 0, 0);
        ShowRetroPosition(pos, dur);
    }

    private static string Fmt(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    // ---------------------------------------------------------------- ileri / geri sarma

    private void HookSeekBar()
    {
        ProgressTrack.SizeChanged += (_, _) => UpdateProgress();

        ProgressTrack.MouseEnter += (_, _) => SetSeekHover(true);
        ProgressTrack.MouseLeave += (_, _) => { if (!_seeking) SetSeekHover(false); };

        ProgressTrack.MouseLeftButtonDown += (_, e) =>
        {
            var p = _media.CanSeek ? _media.GetProgress() : null;
            if (p == null) return;
            _seekDuration = p.Value.Duration;
            _seeking = true;
            ProgressTrack.CaptureMouse();
            PreviewSeek(e.GetPosition(ProgressTrack).X);
            e.Handled = true;
        };
        ProgressTrack.MouseMove += (_, e) =>
        {
            if (_seeking) PreviewSeek(e.GetPosition(ProgressTrack).X);
        };
        ProgressTrack.MouseLeftButtonUp += async (_, e) =>
        {
            if (!_seeking) return;
            var target = PreviewSeek(e.GetPosition(ProgressTrack).X);
            _seeking = false;
            ProgressTrack.ReleaseMouseCapture();
            if (!ProgressTrack.IsMouseOver) SetSeekHover(false);
            await SeekTo(target);
        };
        ProgressTrack.LostMouseCapture += (_, _) =>
        {
            if (!_seeking) return;
            _seeking = false;
            SetSeekHover(false);
        };

        // Fare tekerleği: ileri / geri 10 saniye
        ProgressRow.MouseWheel += async (_, e) =>
        {
            var p = _media.CanSeek ? _media.GetProgress() : null;
            if (p == null) return;
            var target = p.Value.Position + TimeSpan.FromSeconds(e.Delta > 0 ? 10 : -10);
            e.Handled = true;
            ShowPosition(target, p.Value.Duration);
            await SeekTo(target);
        };
    }

    private void SetSeekHover(bool on)
    {
        bool show = on && _media.CanSeek;
        TrackBg.Height = ProgressFill.Height = show ? 6 : 4;
        SeekKnob.Visibility = Vis(show);
    }

    private TimeSpan PreviewSeek(double x) => PreviewSeek(x, ProgressTrack);

    private TimeSpan PreviewSeek(double x, FrameworkElement track)
    {
        double w = Math.Max(1, track.ActualWidth);
        double frac = Math.Clamp(x / w, 0, 1);
        var pos = TimeSpan.FromSeconds(_seekDuration.TotalSeconds * frac);
        ShowPosition(pos, _seekDuration);
        return pos;
    }

    private async Task SeekTo(TimeSpan target)
    {
        _pendingSeek = target < TimeSpan.Zero ? TimeSpan.Zero : target;
        _pendingSeekUntil = DateTime.Now + TimeSpan.FromSeconds(1.5);
        await _media.SeekAsync(_pendingSeek);
    }

    // ---------------------------------------------------------------- retro çalar

    private const int RetroBarCount = 19;

    /// <summary>Spektrum çubuklarını ve animasyonunu kurar, retro konum çubuğunu bağlar.</summary>
    private void BuildRetroPlayer()
    {
        // Alttan yeşil → sarı → kırmızı, eski çalarlardaki gibi
        var fill = new LinearGradientBrush { StartPoint = new Point(0, 1), EndPoint = new Point(0, 0) };
        fill.GradientStops.Add(new GradientStop(Color.FromRgb(0x1E, 0xC8, 0x1E), 0));
        fill.GradientStops.Add(new GradientStop(Color.FromRgb(0x9C, 0xE8, 0x1E), 0.5));
        fill.GradientStops.Add(new GradientStop(Color.FromRgb(0xF0, 0xD0, 0x20), 0.75));
        fill.GradientStops.Add(new GradientStop(Color.FromRgb(0xF0, 0x40, 0x20), 1));
        fill.Freeze();

        var sb = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(sb, 24);
        var rnd = new Random(7);
        for (int i = 0; i < RetroBarCount; i++)
        {
            var bar = new System.Windows.Shapes.Rectangle
            {
                Width = 5, Height = 22, Margin = new Thickness(0, 0, 1.5, 0), Fill = fill,
                VerticalAlignment = VerticalAlignment.Bottom, RenderTransformOrigin = new Point(0.5, 1),
                RenderTransform = new ScaleTransform(1, 0.08),
            };
            RetroSpectrum.Children.Add(bar);

            // Bas tarafı (soldaki çubuklar) daha yüksek zıplar
            double top = 0.55 + 0.45 * (1 - (double)i / RetroBarCount) * rnd.NextDouble() + 0.15 * rnd.NextDouble();
            var anim = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
            double t = 0;
            for (int k = 0; k < 6; k++)
            {
                t += 0.12 + rnd.NextDouble() * 0.22;
                double v = k % 2 == 0 ? Math.Min(1, top * (0.6 + rnd.NextDouble() * 0.4)) : 0.08 + rnd.NextDouble() * 0.3;
                anim.KeyFrames.Add(new LinearDoubleKeyFrame(v, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t))));
            }
            t += 0.15;
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(0.08, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t))));
            Storyboard.SetTarget(anim, bar);
            Storyboard.SetTargetProperty(anim, new PropertyPath("RenderTransform.ScaleY"));
            sb.Children.Add(anim);
        }
        _retroSpectrum = sb;

        RetroList.ItemsSource = _media.Recent;
        _media.Recent.CollectionChanged += (_, _) => UpdateRetroListInfo();
        UpdateRetroListInfo();

        RetroMarqueeBox.SizeChanged += (_, _) => RestartRetroMarquee();
        RetroTime.MouseLeftButtonUp += (_, _) => { _retroRemaining = !_retroRemaining; UpdateProgress(); };

        RetroSeek.MouseLeftButtonDown += (_, e) =>
        {
            var p = _media.CanSeek ? _media.GetProgress() : null;
            if (p == null) return;
            _seekDuration = p.Value.Duration;
            _seeking = true;
            RetroSeek.CaptureMouse();
            PreviewSeek(e.GetPosition(RetroSeek).X, RetroSeek);
            e.Handled = true;
        };
        RetroSeek.MouseMove += (_, e) =>
        {
            if (_seeking) PreviewSeek(e.GetPosition(RetroSeek).X, RetroSeek);
        };
        RetroSeek.MouseLeftButtonUp += async (_, e) =>
        {
            if (!_seeking) return;
            var target = PreviewSeek(e.GetPosition(RetroSeek).X, RetroSeek);
            _seeking = false;
            RetroSeek.ReleaseMouseCapture();
            await SeekTo(target);
        };
        RetroSeek.LostMouseCapture += (_, _) => _seeking = false;
        RetroSeek.SizeChanged += (_, _) => UpdateProgress();
        RetroSeek.MouseWheel += async (_, e) =>
        {
            var p = _media.CanSeek ? _media.GetProgress() : null;
            if (p == null) return;
            var target = p.Value.Position + TimeSpan.FromSeconds(e.Delta > 0 ? 10 : -10);
            e.Handled = true;
            ShowPosition(target, p.Value.Duration);
            await SeekTo(target);
        };
    }

    private bool IsRetro => _settings.PlayerStyle == AppSettings.PlayerRetro;

    private void ApplyPlayerStyle()
    {
        ModernPlayer.Visibility = Vis(!IsRetro);
        RetroArea.Visibility = Vis(IsRetro);
        ResizeForRetroList();
        UpdateRetroMedia();
        SyncRetroAnimations();
    }

    private void UpdateRetroMedia()
    {
        bool has = _media.HasMedia;
        RetroState.Text = !has ? "\uE71A" : _media.IsPlaying ? "\uE768" : "\uE769"; // durdu · çalıyor · duraklatıldı
        RetroPrevBtn.IsEnabled = RetroPlayBtn.IsEnabled = RetroPauseBtn.IsEnabled =
            RetroStopBtn.IsEnabled = RetroNextBtn.IsEnabled = has;
        RetroApp.Text = has && _media.AppName.Length > 0 ? _media.AppName.ToUpperInvariant() : "---";
        var lit = (Brush)Resources["RetroLcd"];
        var dim = (Brush)Resources["RetroLcdDim"];
        RetroStereo.Foreground = has ? lit : dim;
        RetroSeek.Cursor = _media.CanSeek ? Cursors.Hand : null;

        string text = !has ? L("Şu anda çalan bir şey yok")
            : _media.Artist.Length > 0 ? $"{_media.Artist} - {_media.Title}" : _media.Title;
        if (text != _retroMarqueeText)
        {
            _retroMarqueeText = text;
            _retroMarqueeRunning = false;
            RestartRetroMarquee();
        }
        if (_mode == Mode.Expanded) UpdateProgress();
    }

    private void ShowRetroPosition(TimeSpan? pos, TimeSpan? dur)
    {
        if (pos is not { } p || dur is not { } d)
        {
            RetroTime.Text = _media.HasMedia ? "00:00" : "--:--";
            RetroDur.Text = "";
            RetroLength.Text = "-:--";
            RetroSeekFill.Width = 0;
            RetroSeekKnob.Margin = new Thickness(0);
            return;
        }
        var shown = _retroRemaining ? d - p : p;
        string t = shown.TotalHours >= 1 ? shown.ToString(@"h\:mm\:ss") : shown.ToString(@"mm\:ss");
        RetroTime.Text = _retroRemaining ? "-" + t : t;
        RetroDur.Text = Fmt(d);
        RetroLength.Text = Fmt(d);
        double w = RetroSeek.ActualWidth;
        double frac = d.TotalSeconds > 0 ? Math.Clamp(p.TotalSeconds / d.TotalSeconds, 0, 1) : 0;
        double knob = RetroSeekKnob.Width;
        double x = Math.Max(0, (w - knob) * frac);
        RetroSeekKnob.Margin = new Thickness(x, 0, 0, 0);
        RetroSeekFill.Width = Math.Max(0, x + knob / 2 - 1);
    }

    /// <summary>Spektrum ve kayan yazı yalnızca retro çalar ekranda görünürken çalışır (CPU tasarrufu).</summary>
    private void SyncRetroAnimations()
    {
        if (_retroSpectrum == null || RetroPlayer == null) return;
        bool visible = _mode == Mode.Expanded && !_closed && IsRetro && TabMedia.IsChecked == true;
        bool spectrum = visible && _media.HasMedia && _media.IsPlaying;
        if (spectrum != _retroSpectrumRunning)
        {
            _retroSpectrumRunning = spectrum;
            if (spectrum) _retroSpectrum.Begin(this, true);
            else _retroSpectrum.Stop(this);
        }
        if (visible != _retroMarqueeRunning)
        {
            _retroMarqueeRunning = visible;
            RestartRetroMarquee();
        }
    }

    /// <summary>Şarkı adı kutuya sığmıyorsa sürekli sola kayar ("***" ile ayrılmış kesintisiz döngü).</summary>
    private void RestartRetroMarquee()
    {
        RetroMarquee.BeginAnimation(Canvas.LeftProperty, null);
        Canvas.SetLeft(RetroMarquee, 0);
        string s = _retroMarqueeText;
        RetroMarquee.Text = s;
        double box = RetroMarqueeBox.ActualWidth;
        if (box <= 0) return;
        RetroMarquee.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        if (RetroMarquee.DesiredSize.Width <= box) return;

        string unit = s + "  ***  ";
        RetroMarquee.Text = unit;
        RetroMarquee.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double span = RetroMarquee.DesiredSize.Width;
        RetroMarquee.Text = unit + s;
        if (!_retroMarqueeRunning) return; // görünmüyor: başı sabit dursun
        var anim = new DoubleAnimation(0, -span, TimeSpan.FromSeconds(span / 32))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            BeginTime = TimeSpan.FromSeconds(1),
        };
        Timeline.SetDesiredFrameRate(anim, 30);
        RetroMarquee.BeginAnimation(Canvas.LeftProperty, anim);
    }

    private async void RetroPlay_Click(object sender, RoutedEventArgs e) => await _media.PlayAsync();
    private async void RetroPause_Click(object sender, RoutedEventArgs e) => await _media.PauseAsync();
    private async void RetroStop_Click(object sender, RoutedEventArgs e) => await _media.StopAsync();

    // ---------------------------------------------------------------- retro çalma listesi (son çalınanlar)

    /// <summary>Liste penceresi (118) + üst boşluk (6) − müzik alanında çaların altında zaten kalan boşluk (166 − 149).</summary>
    private const double RetroPlaylistExtra = 108;
    private double _appliedRetroExtra;

    /// <summary>Retro çalar Müzik sekmesinde görünürken panel liste kadar uzar.</summary>
    private double RetroExtraHeight() => IsRetro && TabMedia.IsChecked == true ? RetroPlaylistExtra : 0;

    private void ResizeForRetroList()
    {
        if (RetroArea == null) return;
        double extra = RetroExtraHeight();
        if (Math.Abs(extra - _appliedRetroExtra) < 0.1) return;
        _appliedRetroExtra = extra;
        if (_mode == Mode.Expanded && IsLoaded) SetMode(Mode.Expanded);
    }

    private void UpdateRetroListInfo()
    {
        if (RetroList == null) return;
        var list = _media.Recent;
        RetroListEmpty.Visibility = Vis(list.Count == 0);
        var total = TimeSpan.FromSeconds(list.Sum(t => t.Duration?.TotalSeconds ?? 0));
        string time = total.TotalHours >= 1 ? total.ToString(@"h\:mm\:ss") : total.ToString(@"m\:ss");
        RetroListInfo.Text = L("{0} şarkı · {1}", list.Count, time);
    }

    private void RetroClearList_Click(object sender, RoutedEventArgs e)
    {
        _media.ClearRecent();
        RetroListScroll.ScrollToTop();
    }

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

    // ---------------------------------------------------------------- olaylar

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (MediaPanel == null) return; // InitializeComponent sırasında
        MediaPanel.Visibility = Vis(TabMedia.IsChecked == true);
        BtPanel.Visibility = Vis(TabBt.IsChecked == true);
        NotifPanel.Visibility = Vis(TabNotif.IsChecked == true);
        WeatherPanel.Visibility = Vis(TabWeather.IsChecked == true);
        LyricsPanel.Visibility = Vis(TabLyrics.IsChecked == true);
        TimerPanel.Visibility = Vis(TabTimer.IsChecked == true);
        CalendarPanel.Visibility = Vis(TabCalendar.IsChecked == true);
        ClipPanel.Visibility = Vis(TabClipboard.IsChecked == true);
        ShelfPanel.Visibility = Vis(TabShelf.IsChecked == true);
        LaunchPanel.Visibility = Vis(TabLaunch.IsChecked == true);
        SysPanel.Visibility = Vis(TabSystem.IsChecked == true);
        ControlPanel.Visibility = Vis(TabControl.IsChecked == true);
        ToolsPanel.Visibility = Vis(TabTools.IsChecked == true);
        DailyPanel.Visibility = Vis(TabDaily.IsChecked == true);
        GamePanel.Visibility = Vis(TabGame.IsChecked == true);
        if (TabTools.IsChecked != true && TabGame.IsChecked != true) EndTyping();
        if (TabNotif.IsChecked == true)
        {
            _host.MarkRead();
            // Sekme açılınca kontrol edilir (bir kayıt defteri okuması): kullanıcı Teams ayarını değiştirince ipucu kaybolur
            TeamsHint.Visibility = Vis(_host.NotificationAccess && NotificationService.TeamsUsesBuiltInNotifications());
        }
        ResizeForRetroList();
        SyncLiveTabs();
    }

    /// <summary>Kullanıcının sekme sırasını ve görünürlüğünü uygular.</summary>
    private void ApplyTabs()
    {
        var tabs = TabBar.Children.OfType<RadioButton>().ToList();
        TabBar.Children.Clear();
        RadioButton? firstVisible = null;
        foreach (var id in _settings.TabOrder)
        {
            var tab = tabs.FirstOrDefault(t => (t.Tag as string) == id);
            if (tab == null) continue;
            tabs.Remove(tab);
            TabBar.Children.Add(tab);
            bool visible = !_settings.HiddenTabs.Contains(id)
                           && (id != "weather" || _settings.WeatherEnabled)
                           && (id != "lyrics" || _settings.LyricsEnabled)
                           && (id != "clipboard" || _settings.ClipboardHistory);
            tab.Visibility = Vis(visible);
            if (visible) firstVisible ??= tab;
        }
        foreach (var rest in tabs) { rest.Visibility = Visibility.Collapsed; TabBar.Children.Add(rest); }

        // Hepsi gizlendiyse müzik sekmesi kalsın
        if (firstVisible == null) { TabMedia.Visibility = Visibility.Visible; firstVisible = TabMedia; }

        // Sekmeler sağdaki düğmeler ve saatle birlikte tek satıra sığsın: çoksa her biri biraz daralır
        int shown = TabBar.Children.OfType<RadioButton>().Count(t => t.Visibility == Visibility.Visible);
        const double room = ExpandedWidth - 32 - 6 - 116; // panel kenarları, hap dolgusu, sağdaki düğmeler + saat
        double tabWidth = Math.Clamp(Math.Floor(room / Math.Max(1, shown)), 22, 30);
        foreach (var t in TabBar.Children.OfType<RadioButton>()) t.Width = tabWidth;
        NotifTabGrid.Width = tabWidth;
        var current = TabBar.Children.OfType<RadioButton>().FirstOrDefault(t => t.IsChecked == true);
        if (current == null || current.Visibility != Visibility.Visible) firstVisible.IsChecked = true;
    }

    /// <summary>Canlı veri gerektiren sekmeleri (sözler, sistem) yalnızca görünürken çalıştırır.</summary>
    private void SyncLiveTabs()
    {
        if (TabSystem == null) return;
        bool open = _mode == Mode.Expanded && !_closed;
        _game.Active = open && TabGame.IsChecked == true;
        SyncRetroAnimations();
        bool stats = open && TabSystem.IsChecked == true;
        if (stats != _statsOn)
        {
            _statsOn = stats;
            if (stats) _host.Stats.Acquire(); else _host.Stats.Release();
        }

        // Kulaklık pil yüzdesi: sekme her açılışta bir kez okunur (arka planda yoklama yok)
        bool bt = open && TabBt.IsChecked == true;
        if (bt && !_btOpen) _ = _host.Bluetooth.RefreshBatteryAsync();
        _btOpen = bt;

        bool control = open && TabControl.IsChecked == true;
        if (control && !_controlTimer.IsEnabled)
        {
            _host.Audio.RefreshOutputs();
            _ = _host.Audio.RefreshAppsAsync();
            _ = RefreshAirplaneAsync();
            _controlTimer.Start();
        }
        else if (!control) _controlTimer.Stop();

        SyncLyricsTimer();

        if (open && TabTools.IsChecked == true) OpenTools();
        if (open && TabDaily.IsChecked == true) OpenDaily();

        if (open && TabCalendar.IsChecked == true && _host.Calendar.Events.Count == 0 && _host.Calendar.NoAccess)
            _ = _host.Calendar.RefreshAsync();
    }

    private async void PlayPause_Click(object sender, RoutedEventArgs e) => await _media.PlayPauseAsync();
    private async void Next_Click(object sender, RoutedEventArgs e) => await _media.NextAsync();
    private async void Prev_Click(object sender, RoutedEventArgs e) => await _media.PreviousAsync();

    private void OpenBtSettings_Click(object sender, RoutedEventArgs e) => OpenUri("ms-settings:bluetooth");
    private void OpenNotifSettings_Click(object sender, RoutedEventArgs e) => OpenUri("ms-settings:privacy-notifications");
    private void ClearNotifs_Click(object sender, RoutedEventArgs e) => _host.ClearNotifications();

    private void NotifItem_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<Button>(d) != null) return; // sustur butonu
        if ((sender as FrameworkElement)?.DataContext is NotifItem n) NotificationService.OpenApp(n);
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

    // ---------------------------------------------------------------- zamanlayıcı

    private void UpdateTimerUi()
    {
        if (_closed) return;
        var t = _host.Timer;
        bool wasActive = CompactTimer.Visibility == Visibility.Visible;
        CompactTimer.Visibility = Vis(t.Active);
        string text = TimerService.Format(t.Shown);
        CompactTimerText.Text = text;
        TimerBig.Text = t.Active ? text : "0:00";
        TimerPhase.Text = t.PhaseText;
        TimerPlayBtn.Content = t.Running ? "" : "";
        PomodoroText.Text = $"Pomodoro · {_settings.PomodoroFocus}/{_settings.PomodoroBreak}";
        LapBtn.Visibility = Vis(t.IsStopwatch);
        LapText.Visibility = Vis(t.IsStopwatch && t.Laps.Count > 0);
        if (t.IsStopwatch && t.Laps.Count > 0)
            LapText.Text = string.Join("  ·  ", t.Laps.Take(3).Select((l, i) => $"{t.Laps.Count - i}. {TimerService.Format(l)}"));
        double track = (TimerFill.Parent as FrameworkElement)?.ActualWidth ?? 0;
        // Kronometrede çubuk her dakika dolup boşalır (saniye göstergesi)
        TimerFill.Width = t.IsStopwatch ? track * (t.Elapsed.TotalSeconds % 60) / 60
            : t.Active && t.Total.TotalSeconds > 0
            ? track * Math.Clamp(1 - t.Remaining.TotalSeconds / t.Total.TotalSeconds, 0, 1) : 0;
        if (wasActive != t.Active && _mode == Mode.Compact && IsLoaded) SetMode(Mode.Compact);
    }

    private void TimerPreset_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string s && int.TryParse(s, out int min))
            _host.Timer.StartCountdown(TimeSpan.FromMinutes(min));
    }

    private void TimerAdd_Click(object sender, RoutedEventArgs e) => _host.Timer.Add(TimeSpan.FromMinutes(1));
    private void Pomodoro_Click(object sender, RoutedEventArgs e) => _host.Timer.StartPomodoro();
    private void Stopwatch_Click(object sender, RoutedEventArgs e) => _host.Timer.StartStopwatch();
    private void Lap_Click(object sender, RoutedEventArgs e) => _host.Timer.Lap();
    private void TimerStop_Click(object sender, RoutedEventArgs e) => _host.Timer.Stop();

    private void TimerPlay_Click(object sender, RoutedEventArgs e)
    {
        if (_host.Timer.Active) _host.Timer.PauseResume();
        else _host.Timer.StartCountdown(TimeSpan.FromMinutes(5));
    }

    // ---------------------------------------------------------------- takvim

    private void UpdateCalendarUi()
    {
        if (_closed) return;
        var c = _host.Calendar;
        CalendarEmpty.Visibility = Vis(c.Events.Count == 0);
        CalendarProblem.Text = c.Problem ?? "";
        CalendarAccessBtn.Visibility = Vis(c.NoAccess);
    }

    private void OpenCalendarSettings_Click(object sender, RoutedEventArgs e) => OpenUri("ms-settings:privacy-calendar");
    private async void CalendarRefresh_Click(object sender, RoutedEventArgs e) => await _host.Calendar.RefreshAsync();

    // ---------------------------------------------------------------- kopyalananlar

    private void OnClipChanged(object? sender, EventArgs e)
    {
        if (_closed) return;
        bool any = _host.Clipboard.Items.Count > 0;
        ClipEmpty.Visibility = Vis(!any);
        ClipClearBtn.Visibility = Vis(any);
        ClipHint.Visibility = Vis(any);
    }

    private void ClipItem_Click(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ClipItem item) return;
        _host.Clipboard.Copy(item);
        ClipHint.Text = L("Kopyalandı");
        var reset = MakeTimer(1500, () => ClipHint.Text = L("Tıklayınca yeniden kopyalanır · yalnızca bellekte tutulur"));
        reset.Start();
    }

    private void ClipClear_Click(object sender, RoutedEventArgs e) => _host.Clipboard.Clear();

    // ---------------------------------------------------------------- dosya rafı

    private void OnShelfChanged(object? sender, EventArgs e)
    {
        if (_closed) return;
        bool any = _host.Shelf.Items.Count > 0;
        ShelfEmpty.Visibility = Vis(!any);
        ShelfClearBtn.Visibility = Vis(any);
    }

    private void HookShelfDrop()
    {
        Island.DragEnter += (_, e) =>
        {
            if (_draggingOut || !e.Data.GetDataPresent(DataFormats.FileDrop) || TabShelf.Visibility != Visibility.Visible)
            {
                e.Effects = DragDropEffects.None;
                e.Handled = true;
                return;
            }
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
            _leaveTimer.Stop();
            _hoverTimer.Stop();
            TabShelf.IsChecked = true;
            if (_mode != Mode.Expanded) SetMode(Mode.Expanded);
        };
        Island.DragOver += (_, e) =>
        {
            e.Effects = !_draggingOut && e.Data.GetDataPresent(DataFormats.FileDrop) && TabShelf.Visibility == Visibility.Visible
                ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Island.DragLeave += (_, _) => _leaveTimer.Start();
        Island.Drop += (_, e) =>
        {
            if (!_draggingOut && e.Data.GetData(DataFormats.FileDrop) is string[] files) _host.Shelf.Add(files);
            e.Handled = true;
            _leaveTimer.Start();
        };
    }

    private void ShelfItem_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(this);
        if (e.ClickCount == 2 && (sender as FrameworkElement)?.DataContext is ShelfItem item) OpenUri(item.Path);
    }

    private void ShelfItem_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _draggingOut) return;
        if ((sender as FrameworkElement)?.DataContext is not ShelfItem item) return;
        var d = e.GetPosition(this) - _dragStart;
        if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
        _draggingOut = true;
        try
        {
            var data = new DataObject(DataFormats.FileDrop, new[] { item.Path });
            DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }
        catch (Exception ex) { App.LogError(ex); }
        finally { _draggingOut = false; }
        // Taşındıysa raftan da kaldır
        if (!System.IO.File.Exists(item.Path) && !System.IO.Directory.Exists(item.Path)) _host.Shelf.Remove(item);
        _leaveTimer.Start();
    }

    private void ShelfItem_Remove(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // çentik menüsü açılmasın
        if ((sender as FrameworkElement)?.DataContext is ShelfItem item) _host.Shelf.Remove(item);
    }

    private void ShelfClear_Click(object sender, RoutedEventArgs e) => _host.Shelf.Clear();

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

    // ---------------------------------------------------------------- sistem

    private void UpdateStatsUi()
    {
        if (_closed || !_statsOn) return;
        var s = _host.Stats;
        CpuText.Text = $"%{s.CpuNow:0}";
        MemText.Text = $"%{s.MemPercent:0}";
        MemDetail.Text = L("{0:0.0} / {1:0} GB kullanımda", s.MemUsedGb, s.MemTotalGb);
        double memTrack = (MemFill.Parent as FrameworkElement)?.ActualWidth ?? 0;
        MemFill.Width = memTrack * s.MemPercent / 100;
        NetDown.Text = "↓ " + StatsService.Speed(s.DownKBs);
        NetUp.Text = "↑ " + StatsService.Speed(s.UpKBs);
        double w = Math.Max(10, (CpuSpark.Parent as FrameworkElement)?.ActualWidth ?? 120);
        CpuSpark.Data = StatsService.Spark(s.Cpu, 100, w, CpuSpark.Height);
        NetSpark.Data = StatsService.Spark(s.Net, 64, w, NetSpark.Height);
    }

    private async void FreeMem_Click(object sender, RoutedEventArgs e)
    {
        FreeMemBtn.IsEnabled = false;
        FreeMemText.Text = L("Boşaltılıyor…");
        long freed = 0;
        try { freed = await StatsService.FreeMemoryAsync(); }
        catch (Exception ex) { App.LogError(ex); }
        if (_closed) return;
        double mb = Math.Max(0, freed) / 1048576.0;
        FreeMemText.Text = mb < 1 ? L("Zaten boş")
            : L("{0} boşaltıldı", mb >= 1024 ? $"{mb / 1024:0.0} GB" : $"{mb:0} MB");
        var reset = MakeTimer(3500, () =>
        {
            FreeMemText.Text = L("Belleği boşalt");
            FreeMemBtn.IsEnabled = true;
        });
        reset.Start();
    }

    // ---------------------------------------------------------------- şarkı sözleri

    private void LoadLyrics()
    {
        if (!_settings.LyricsEnabled) return;
        var p = _media.HasMedia ? _media.GetProgress() : null;
        _host.Lyrics.Load(_media.HasMedia ? _media.Title : "", _media.HasMedia ? _media.Artist : "", p?.Duration);
        UpdateLyricsUi();
    }

    private int _lyricIndex = -2;
    private string _lyricKey = "";
    private string _centerWas = "";

    /// <summary>Kompakt çentik görünürken ortada söz gösteriliyor mu.</summary>
    private bool CompactLyricsActive =>
        _mode == Mode.Compact && CompactLyricsMode && !_hiddenForFullscreen && !_slidUp && !_closed;

    /// <summary>Sözler yalnızca Sözler sekmesi açıkken ya da ortada söz gösterilirken istenir.</summary>
    private bool LyricsWanted =>
        _settings.LyricsEnabled && (CompactLyricsActive || (_mode == Mode.Expanded && TabLyrics.IsChecked == true));

    /// <summary>
    /// Söz zamanlayıcısını (300 ms) yalnızca gerektiğinde çalıştırır: Sözler sekmesi açıkken ya da
    /// kompakt çentikte söz modu seçili ve müzik gerçekten çalarken. Duraklatılınca / gizlenince durur.
    /// </summary>
    private void SyncLyricsTimer()
    {
        if (_closed || TabLyrics == null) return;
        bool tab = _mode == Mode.Expanded && TabLyrics.IsChecked == true;
        bool compact = CompactLyricsActive && _settings.LyricsEnabled && _media.IsPlaying;
        if (LyricsWanted) LoadLyrics(); // önbellekte / yüklüyse hemen döner
        else UpdateLyricsLine();        // ortadaki yazıyı güncelle ya da gizle
        if (tab || compact) { if (!_lyricsTimer.IsEnabled) _lyricsTimer.Start(); }
        else _lyricsTimer.Stop();
    }

    private int _lyricAnim;

    private void SetCompactLyric(string? text)
    {
        if (text == null)
        {
            CompactLyric.Visibility = Visibility.Collapsed;
            CompactLyricOld.Visibility = Visibility.Collapsed;
            return;
        }
        bool wasShown = CompactLyric.Visibility == Visibility.Visible && CompactLyric.Text.Length > 0;
        CompactLyric.Visibility = Visibility.Visible;
        if (text == CompactLyric.Text) return;

        // İlk gösterimde (ör. çentik yeni açıldı) kaydırma yok, yalnızca yumuşak beliriş
        if (!wasShown)
        {
            CompactLyric.Text = text;
            ((TranslateTransform)CompactLyric.RenderTransform).BeginAnimation(TranslateTransform.YProperty, null);
            CompactLyric.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
            return;
        }

        // Eski satır yukarı kayıp söner, yenisi aşağıdan yukarı akarak gelir (paneldeki söz listesi gibi)
        var dur = TimeSpan.FromMilliseconds(380);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        CompactLyricOld.Text = CompactLyric.Text;
        CompactLyricOld.MaxWidth = CompactLyric.MaxWidth;
        CompactLyricOld.Visibility = Visibility.Visible;
        var oldMove = new DoubleAnimation(0, -16, dur) { EasingFunction = ease };
        var oldFade = new DoubleAnimation(1, 0, dur) { EasingFunction = ease };
        int token = ++_lyricAnim;
        oldFade.Completed += (_, _) =>
        {
            // Bu arada yeni bir geçiş başladıysa onun eski satırını gizleme
            if (token == _lyricAnim) CompactLyricOld.Visibility = Visibility.Collapsed;
        };
        ((TranslateTransform)CompactLyricOld.RenderTransform).BeginAnimation(TranslateTransform.YProperty, oldMove);
        CompactLyricOld.BeginAnimation(OpacityProperty, oldFade);

        CompactLyric.Text = text;
        ((TranslateTransform)CompactLyric.RenderTransform).BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(16, 0, dur) { EasingFunction = ease });
        CompactLyric.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
    }

    private void UpdateLyricsUi()
    {
        if (_closed) return;
        var ly = _host.Lyrics;
        bool synced = ly.Lines is { Count: > 0 };
        bool plain = !synced && !string.IsNullOrEmpty(ly.Plain);
        LyricsSynced.Visibility = Vis(synced);
        LyricsPlainBox.Visibility = Vis(plain);
        LyricsEmpty.Visibility = Vis(!synced && !plain);
        LyricsStatus.Text = ly.Status;
        if (plain) LyricsPlain.Text = ly.Plain;
        _lyricIndex = -2;
        UpdateLyricsLine();
    }

    private void UpdateLyricsLine()
    {
        if (_closed) return;
        // Şarkı değiştiyse yeni sözleri iste
        string key = _media.HasMedia ? $"{_media.Artist}|{_media.Title}" : "";
        if (key != _lyricKey)
        {
            _lyricKey = key;
            if (LyricsWanted) { LoadLyrics(); return; } // LoadLyrics bu metodu yeniden çağırır
        }
        var ly = _host.Lyrics;
        var lines = ly.Key == key ? ly.Lines : null; // başka şarkının sözleri kalmış olabilir
        var p = lines is { Count: > 0 } ? _media.GetProgress() : null;
        int i = p != null ? ly.IndexAt(p.Value.Position) : -1;
        string At(int k) => lines != null && k >= 0 && k < lines.Count ? (lines[k].Text.Length > 0 ? lines[k].Text : "♪") : "";

        // Kompakt çentiğin ortası: söylenen satır; zamanlı söz yoksa şarkı adı
        SetCompactLyric(!CompactLyricsMode ? null : p != null ? (i < 0 ? "♪" : At(i)) : _media.Title);

        if (p == null || i == _lyricIndex) return;
        _lyricIndex = i;
        LyricPrev2.Text = At(i - 2);
        LyricPrev1.Text = At(i - 1);
        LyricNow.Text = i < 0 ? "♪" : At(i);
        LyricNext1.Text = At(i + 1);
        LyricNext2.Text = At(i + 2);
    }

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T t) return t;
            d = d is Visual ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    // ---------------------------------------------------------------- yazı kutuları (odak)

    private IntPtr _prevForeground;

    /// <summary>Not ya da hesap kutusunda yazı yazılıyor mu (pencere geçici olarak odakta).</summary>
    // Yalnızca odak gerçekten bir yazı kutusundaysa: pencere etkinken odak bir düğmeye geçerse
    // (ör. not yazdıktan sonra bir düğmeye tıklanınca) panel fare çıksa da açık kalıyordu.
    // Oyun sekmesinde oynarken de (klavye oyunda) panel, fare dışarı çıksa da açık kalır.
    private bool IsTyping => IsActive && Keyboard.FocusedElement is TextBox tb && IsAncestorOf(tb) || GameKeys && _game.InPlay;

    /// <summary>Oyun sekmesi açık ve görünürken tuşlar oyuna gider (bir yazı kutusu odakta değilse).</summary>
    private bool GameKeys => _game.Active && TabGame.IsChecked == true && Keyboard.FocusedElement is not TextBox;

    private void HookTyping(TextBox box)
    {
        box.PreviewMouseLeftButtonDown += (_, _) => BeginTyping(box);
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            SetMode(Mode.Compact);
        };
    }

    /// <summary>Çentik normalde odak almaz; kutuya tıklanınca klavye girişi alabilsin diye geçici olarak etkinleşir.</summary>
    private void BeginTyping(IInputElement box)
    {
        if (IsActive) { Keyboard.Focus(box); return; }
        var fg = Native.GetForegroundWindow();
        _prevForeground = fg != _hwnd ? fg : IntPtr.Zero;
        Native.SetActivatable(_hwnd, true);
        Activate();
        if (!IsActive) Native.SetForegroundWindow(_hwnd);
        Dispatcher.BeginInvoke(() => { if (!_closed) Keyboard.Focus(box); }, DispatcherPriority.Input);
    }

    /// <summary>Yazma bitti: odağı önceki pencereye geri verir, çentik yeniden odak almaz hâle gelir.</summary>
    private void EndTyping()
    {
        if (_hwnd == IntPtr.Zero) return;
        _host.Note.Flush();
        bool wasActive = IsActive;
        Native.SetActivatable(_hwnd, false);
        if (!wasActive) return;
        Keyboard.ClearFocus();
        var prev = _prevForeground;
        _prevForeground = IntPtr.Zero;
        if (prev != IntPtr.Zero && Native.IsWindow(prev)) Native.SetForegroundWindow(prev);
    }

    /// <summary>Açık paneli kapatır (ör. renk seçmeye başlarken).</summary>
    public void CollapsePanel()
    {
        if (_mode == Mode.Expanded) SetMode(Mode.Compact);
    }

    // ---------------------------------------------------------------- araçlar

    private bool _noteLoaded, _syncingNote;
    private string _calcCopy = "";
    private static readonly System.Globalization.CultureInfo UiCulture =
        System.Globalization.CultureInfo.GetCultureInfo(English ? "en-US" : "tr-TR");

    private void OpenTools()
    {
        if (!_noteLoaded)
        {
            _noteLoaded = true; // not yalnızca sekme ilk açılınca dosyadan okunur
            SetNoteText(_host.Note.Text);
        }
        UpdateToolTiles();
        UpdateCalc();
    }

    private void SetNoteText(string text)
    {
        _syncingNote = true;
        NoteBox.Text = text;
        _syncingNote = false;
        NotePlaceholder.Visibility = Vis(text.Length == 0);
    }

    private void NoteBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        NotePlaceholder.Visibility = Vis(NoteBox.Text.Length == 0);
        if (_syncingNote || !_noteLoaded) return;
        _host.Note.Set(NoteBox.Text, this);
        NoteStatus.Text = L("Kaydedildi");
    }

    /// <summary>Başka bir ekrandaki panelde not değişti.</summary>
    private void OnNoteChanged(object? source)
    {
        if (source == this || !_noteLoaded || _closed) return;
        SetNoteText(_host.Note.Text);
    }

    private void CalcBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateCalc();

    private void UpdateCalc()
    {
        if (_closed || CalcBox == null) return;
        string text = CalcBox.Text;
        CalcPlaceholder.Visibility = Vis(text.Length == 0);
        CalcStatus.Text = "";
        var r = text.Trim().Length == 0 ? null : Calculator.Evaluate(text, _host.Currency, UiCulture);
        if (r?.NeedsRates == true)
        {
            _ = _host.Currency.EnsureAsync();
            CalcStatus.Text = _host.Currency.Problem ?? L("Kurlar yükleniyor…");
        }
        _calcCopy = r?.Copy ?? "";
        CalcResult.Text = r == null ? (text.Trim().Length == 0 ? "" : "–") : r.NeedsRates ? "…" : "= " + r.Text;
        CalcResult.Opacity = r == null ? 0.4 : 1;
    }

    private void OnCurrencyChanged()
    {
        if (_closed) return;
        if (CalcBox.Text.Length > 0) UpdateCalc();
        if (_mode == Mode.Expanded && TabDaily.IsChecked == true) UpdateDailyUi();
    }

    private void CalcResult_Click(object sender, MouseButtonEventArgs e) => CopyCalcResult();

    private void CopyCalcResult()
    {
        if (_calcCopy.Length == 0) return;
        try { Clipboard.SetText(_calcCopy); } catch { return; }
        CalcStatus.Text = L("Kopyalandı");
    }

    private void ColorTile_Click(object sender, RoutedEventArgs e) => _host.StartColorPick();

    private async void ThemeTile_Click(object sender, RoutedEventArgs e)
    {
        ThemeTile.IsEnabled = false;
        await SystemToggles.SetDarkAsync(!SystemToggles.IsDark());
        ThemeTile.IsEnabled = true;
        UpdateToolTiles();
    }

    private void NightTile_Click(object sender, RoutedEventArgs e)
    {
        // Bu Windows sürümünde değer tanınmazsa Gece Işığı ayarları açılır
        if (!SystemToggles.ToggleNightLight()) { OpenUri("ms-settings:nightlight"); return; }
        UpdateToolTiles();
    }

    private void UpdateToolTiles()
    {
        if (_closed) return;
        var last = _host.Picker.Last;
        ColorTileSwatch.Visibility = Vis(last != null);
        ColorTileGlyph.Visibility = Vis(last == null);
        if (last is { } c) ColorTileSwatch.Background = new SolidColorBrush(c);
        ColorTileState.Text = last is { } lc ? ColorPicker.Hex(lc) : _settings.ColorPickHotkey ? "Win+Shift+C" : L("Ekrandan");
        ColorTile.ToolTip = L("Ekrandaki bir rengin kodunu kopyalar") + (_settings.ColorPickHotkey ? " · Win+Shift+C" : "");

        bool dark = SystemToggles.IsDark();
        SetTile(ThemeTile, dark);
        ThemeTileState.Text = OnOff(dark);

        bool? night = SystemToggles.IsNightLightOn();
        SetTile(NightTile, night == true);
        NightTileState.Text = night == null ? L("Ayarlar") : OnOff(night.Value);
    }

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

    // ---------------------------------------------------------------- yardımcılar

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out CursorPoint p);
    private struct CursorPoint { public int X, Y; }

    /// <summary>İmleç gerçekten çentiğin üstünde mi (WPF'nin IsMouseOver'ı fare yakalandıktan sonra eski kalabilir).</summary>
    private bool CursorOverIsland()
    {
        try
        {
            if (!GetCursorPos(out var c)) return Island.IsMouseOver;
            Point p = Island.PointFromScreen(new Point(c.X, c.Y));
            return p.X >= 0 && p.Y >= 0 && p.X <= Island.ActualWidth && p.Y <= Island.ActualHeight;
        }
        catch (InvalidOperationException) { return Island.IsMouseOver; }
    }

    private static DispatcherTimer MakeTimer(int ms, Action action, bool repeat = false)
    {
        var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) =>
        {
            if (!repeat) t.Stop();
            action();
        };
        return t;
    }

    private static void OpenUri(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
    }

    private static Visibility Vis(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
}
