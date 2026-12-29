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
    private PeekItem? _peekItem;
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
        _game = new PixelGame(GamePanel, () => _settings.Game, _settings.Save);
        _game.EscapePressed += () => SetMode(Mode.Compact);
        _game.EnlargedChanged += SyncGameSize;
        _game.ZoomClicked += CycleGameZoom;
        _windowShrinkTimer = MakeTimer(420, () => { _windowZoom = _panelZoom; ApplyLayout(); });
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
        Resources["CopyCodeTip"] = L("Kodu kopyala");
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
        _hoverTimer = MakeTimer(140, () => { if (CursorOverIsland() && !PeekHasAction) SetMode(Mode.Expanded); });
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
            if (PeekHasAction && CursorOverIsland())
            {
                _peekTimer!.Interval = TimeSpan.FromSeconds(1); // fare üstündeyken bekle, ayrılınca kapan
                _peekTimer.Start();
                return;
            }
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
            SyncGameSize();
        };
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(() => { ApplyLayout(); SyncGameSize(); }, DispatcherPriority.Background);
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

    private void OnSettingsChanged()
    {
        if (_closed) return;
        ApplyPet();
        ApplyLayout();
        SyncGameSize();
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
        Width = (BaseWidth + GamePanelWidth(WidestGameZoom) - ExpandedWidth) * s;
        // Retro modda çalma listesine, büyük oyunda oyun alanına yer (ikisi aynı anda görünmez)
        Height = (BaseHeight + Math.Max(IsRetro ? RetroPlaylistExtra : 0, GameExtraHeight(_windowZoom))) * s;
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
            Mode.Expanded => (GamePanelWidth(_panelZoom), PetTopSpace() + ExpandedContentAndBottom + RetroExtraHeight() + GameExtraHeight(_panelZoom), 30d, (FrameworkElement)ExpandedView),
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

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T t) return t;
            d = d is Visual ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }
}
