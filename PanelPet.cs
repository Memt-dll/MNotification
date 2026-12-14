using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MNotification.Services;

namespace MNotification;

/// <summary>
/// Açık paneldeki sekme şeridinin üstünde gezinen piksel karakter (Tazmanya canavarı, fare,
/// pelerinli kahraman ya da ağ kahramanı). Fareyle tutulup panel içinde sürüklenebilir; bırakılınca
/// her biri kendine özgü bir yolla eski yerine döner. Müzikte dans eder, bildirimde zıplar.
/// Yalnızca panel açıkken çalışır; görüntüler bir kez çizilip önbellekte tutulur.
/// </summary>
public sealed class PanelPet
{
    public const int Cols = 17, Rows = 15;
    private const double BasePx = 2;            // ölçek 1'de bir pikselin ekrandaki boyu
    private const double BaseFootOverlap = 4;   // ayakların şeridin içine girdiği pay

    /// <summary>Verilen ölçekte karakterin sekme şeridinin üstünde kapladığı yükseklik.</summary>
    /// <summary>Başın üstünde zıplama / uçuş için bırakılan pay da dahildir.</summary>
    public static double SpaceAbove(double scale) => Rows * BasePx * scale - BaseFootOverlap * scale + Headroom * scale;
    private const double Headroom = 10;

    // ================================================================ karakterler

    private enum ReturnStyle { Tornado, Cheese, Fly, Web, Pounce, Burrow }

    private sealed record Skin(
        string Key, ReturnStyle Return, char Fur, Dictionary<char, Brush> Palette,
        string[] Head, string[] MouthOpen, string[] MouthShut, string[] Body,
        string LegsA, string LegsB, string LegsKick)
    {
        /// <summary>Yürümek yerine sekerek ilerler (tavşan).</summary>
        public bool Hops { get; init; }
        /// <summary>Kulak oynatma / kuyruk sallama karesinde yerine çizilen satırlar (yoksa oynatmaz).</summary>
        public (int Row, string Text)[]? Alt { get; init; }
    }

    // Ortak: < ve > gözün sol / sağ yarısıdır (bakış yönüne göre göz akı ya da bebek olur).
    // Her satır 17 karakter; '.' boş.

    private static readonly Skin Devil = new(
        AppSettings.PetDevil, ReturnStyle.Tornado, 'B',
        new()
        {
            ['B'] = Frozen("#7A5040"), ['D'] = Frozen("#2E211D"), ['W'] = Frozen("#F4EFE6"),
            ['P'] = Frozen("#F28B9B"), ['Q'] = Frozen("#E8667A"), ['E'] = Frozen("#FFFFFF"),
            ['K'] = Frozen("#111111"), ['N'] = Frozen("#1A1210"), ['R'] = Frozen("#9E2236"),
            ['T'] = Frozen("#FFFFFF"),
        },
        new[]
        {
            ".PP...........PP.",
            ".PPBB.......BBPP.",
            "..BBBBBBBBBBBBB..",
            ".BBDDBBBBBBBDDBB.",   // çatık kaşlar
            ".BBB<>BBBBB<>BBB.",
            ".BBBBBBNNNBBBBBB.",
        },
        new[]
        {
            "BBBRTTTTTTTTTRBBB",   // geniş çene, üst dişler
            "BBBRRRRQQQRRRRBBB",
            ".BBBTRTRTRTRTBBB.",   // alt dişler
        },
        new[]
        {
            ".BBBBDDDDDDDBBBB.",
            ".BBBBBTBBBTBBBBB.",   // dışarı taşan iki diş
            "..BBBBBBBBBBBBB..",
        },
        new[]
        {
            ".BWWWWWWWWWWWWWB.",   // göğüsteki beyaz bant
            "BB.BBBBBBBBBBB.BB",
            "DB.BBBBBBBBBBB.BD",   // pençeler
            "...BBBBBBBBBBB...",
            "....BBBBBBBBB....",
        },
        "...DDD.....DDD...", "....DDD...DDD....", "...D.D.....D.D...");

    private static readonly Skin Mouse = new(
        AppSettings.PetMouse, ReturnStyle.Cheese, 'G',
        new()
        {
            ['G'] = Frozen("#9A9AA8"), ['g'] = Frozen("#6E6E7C"), ['P'] = Frozen("#F2A0B4"),
            ['W'] = Frozen("#ECEAF2"), ['N'] = Frozen("#E8607E"), ['D'] = Frozen("#3A3A46"),
            ['E'] = Frozen("#FFFFFF"), ['K'] = Frozen("#111111"), ['R'] = Frozen("#9E2236"),
            ['T'] = Frozen("#FFFFFF"),
        },
        new[]
        {
            ".GGGG.......GGGG.",   // yuvarlak büyük kulaklar
            "GGPPGG.....GGPPGG",
            "GGPPGGGGGGGGGPPGG",
            ".GGGGGGGGGGGGGGG.",
            "..GG<>GGGGG<>GG..",
            "..GGGGGWWWGGGGG..",
        },
        new[]
        {
            "DD.GGWWNNNWWGG.DD",   // bıyıklar ve pembe burun
            "...GGWRRRRRWGG...",
            "DD..GGWTTTWGG..DD",   // öndeki kemirgen dişleri
        },
        new[]
        {
            "DD.GGWWNNNWWGG.DD",
            "...GGWWWDWWWGG...",
            "DD..GGWWTWWGG..DD",
        },
        new[]
        {
            "....GGWWWWWGG....",
            "...GGGWWWWWGGG...",
            "..PGGGWWWWWGGGP..",   // pembe patiler
            "...GGGGGGGGGGGgg.",   // kuyruk
            "....GGGGGGGGG..gg",
        },
        "...PPP.....PPP...", "....PPP...PPP....", "...P.P.....P.P...");

    private static readonly Skin Cape = new(
        AppSettings.PetCape, ReturnStyle.Fly, 'S',
        new()
        {
            ['S'] = Frozen("#2FA36B"), ['C'] = Frozen("#F08A24"), ['c'] = Frozen("#B8611A"),
            ['F'] = Frozen("#F2C9A0"), ['H'] = Frozen("#2B1E16"), ['Y'] = Frozen("#FFD23F"),
            ['B'] = Frozen("#1F3D2C"), ['D'] = Frozen("#6B3A1A"), ['E'] = Frozen("#FFFFFF"),
            ['K'] = Frozen("#111111"), ['R'] = Frozen("#9E2236"), ['T'] = Frozen("#FFFFFF"),
        },
        new[]
        {
            "....HHHHHHHHH....",
            "...HHHHHHHHHHH...",
            "...HFFFFFFFFFH...",
            "...FHHFFFFFHHF...",
            "...F<>FFFFF<>F...",
            "...FFFFFFFFFFF...",
        },
        new[]
        {
            "...FFFFRRRFFFF...",
            "....FFFTTTFFF....",
            "......FFFFF......",
        },
        new[]
        {
            "...FFFFFFFFFFF...",
            "....FFFRRRFFF....",   // gülümseme
            "......FFFFF......",
        },
        new[]
        {
            "..CSSSSSSSSSSSC..",   // arkadan taşan pelerin
            ".CCSSSSYYYSSSSCC.",   // göğüs arması
            ".CFSSSSSYSSSSSFC.",   // yumruklar
            ".CC.BBBBBBBBB.CC.",   // kemer
            "..c.SSSSSSSSS.c..",
        },
        "...DDD.....DDD...", "....DDD...DDD....", "...D.D.....D.D...");

    private static readonly Skin Web = new(
        AppSettings.PetWeb, ReturnStyle.Web, 'M',
        new()
        {
            ['M'] = Frozen("#2A2F5C"), ['V'] = Frozen("#1FB5A8"), ['D'] = Frozen("#14162E"),
            ['E'] = Frozen("#FFF4C2"), ['K'] = Frozen("#E0A800"), ['R'] = Frozen("#14162E"),
            ['T'] = Frozen("#FFFFFF"),
        },
        new[]
        {
            "......MMMMM......",
            "....MMMMMMMMM....",
            "...MMMMMMMMMMM...",
            "...MEEEMMMEEEM...",   // iri maske camları
            "...ME<>MMM<>EM...",
            "...MMEEMMMEEMM...",
        },
        new[]
        {
            "...MMMMMMMMMMM...",
            "....MMMDDDMMM....",
            "......MMMMM......",
        },
        new[]
        {
            "...MMMMMMMMMMM...",
            "....MMMMMMMMM....",
            "......MMMMM......",
        },
        new[]
        {
            "...VVMMMMMMMVV...",
            "..VVMMMMVMMMMVV..",
            ".MM.MMMVVVMMM.MM.",
            "....MMMMMMMMM....",
            "....VVVV.VVVV....",
        },
        "...DDD.....DDD...", "....DDD...DDD....", "...D.D.....D.D...");

    private static readonly Skin Cat = new(
        AppSettings.PetChase, ReturnStyle.Pounce, 'O',
        new()
        {
            ['O'] = Frozen("#E8913A"), ['o'] = Frozen("#B5631E"), ['W'] = Frozen("#F6EEE2"),
            ['P'] = Frozen("#F29AAE"), ['D'] = Frozen("#3A2414"), ['E'] = Frozen("#D8F5B0"),
            ['K'] = Frozen("#1F4D22"), ['R'] = Frozen("#9E2236"), ['T'] = Frozen("#FFFFFF"),
        },
        new[]
        {
            ".OO...........OO.",   // sivri kulaklar
            ".OPO.........OPO.",
            ".OOOOOoOoOoOOOOO.",   // alında çizgiler
            ".OOOOOOOOOOOOOOO.",
            ".OOO<>OOOOO<>OOO.",   // yeşil gözler
            "DDOOOOWWPWWOOOODD",   // bıyıklar, pembe burun
        },
        new[]
        {
            "..OOOWWRRRWWOOO..",
            "DD.OOOWTRTWOOO.DD",
            "....OOOWWWOOO....",
        },
        new[]
        {
            "..OOOWWWDWWWOOO..",
            "DD.OOOWDWDWOOO.DD",
            "....OOOWWWOOO....",
        },
        new[]
        {
            "...OOOWWWWWOOO...",
            "..OoOOWWWWWOOoO..",
            "..WOoOWWWWWOoOW..",   // beyaz patiler
            "...OOOOOOOOOOOoO.",   // çizgili kuyruk
            "....OoOOOOOoO..oO",
        },
        "...WWW.....WWW...", "....WWW...WWW....", "...W.W.....W.W...");

    private static readonly Skin Rabbit = new(
        AppSettings.PetRabbit, ReturnStyle.Burrow, 'C',
        new()
        {
            ['C'] = Frozen("#D8B48A"), ['c'] = Frozen("#A9825A"), ['P'] = Frozen("#F4A6B8"),
            ['W'] = Frozen("#FFF6E8"), ['N'] = Frozen("#E8607E"), ['D'] = Frozen("#4A3524"),
            ['E'] = Frozen("#FFFFFF"), ['K'] = Frozen("#3B2414"), ['R'] = Frozen("#9E2236"),
            ['T'] = Frozen("#FFFFFF"), ['Q'] = Frozen("#F5A3A3"), ['S'] = Frozen("#2BB3A3"),
            ['s'] = Frozen("#1C7F74"),
        },
        new[]
        {
            "....CC.....cCCC..",   // uzun kulaklar; sağdakinin ucu yana kıvrık
            "....CP.....PC....",
            "....CP.....PC....",
            "...CCPCCCCCPCC...",
            "..CC<>CCCCC<>CC..",
            "..CQCCCWNWCCCQC..",   // pembe yanaklar
        },
        new[]
        {
            ".DCCCWWRRRWWCCCD.",
            "...CCWWTTTWWCC...",   // ön dişler
            "....CCWWWWWCC....",
        },
        new[]
        {
            ".DCCCWWWDWWWCCCD.",
            "...CCWWWTWWWCC...",
            "....CCWWWWWCC....",
        },
        new[]
        {
            "....SSSSSSSSS....",   // turkuaz atkı
            "...CCCWWWWWCSss..",   // atkının sarkan ucu
            "..WCCCWWWWWCCCW..",
            "...CCCCCCCCCCCWW.",   // pamuk kuyruk
            "....CCCCCCCCC.WW.",
        },
        "..WWWW...WWWW....", "...WWWW.WWWW.....", "..W..W...W..W....")
    {
        Hops = true,
        // Kulak oynatma: kıvrık uç öbür kulağa geçer
        Alt = new[] { (0, "..cCCC.....CC....") },
    };

    private static Skin SkinFor(string key) => key switch
    {
        AppSettings.PetMouse => Mouse,
        AppSettings.PetCape => Cape,
        AppSettings.PetWeb => Web,
        AppSettings.PetChase => Cat,
        AppSettings.PetRabbit => Rabbit,
        _ => Devil,
    };

    // ================================================================ durum

    private enum State { Idle, Walk, Held, Return, Dance, Excite }

    private readonly Canvas _layer;
    private readonly FrameworkElement _perch;
    private readonly Border _island;
    private readonly Image _img = new() { Stretch = Stretch.Fill, Cursor = Cursors.Hand };
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly RotateTransform _rot = new();
    private readonly DispatcherTimer _timer;
    private readonly Random _rnd = new();
    private readonly Dictionary<string, ImageSource> _cache = new();

    private Skin _skin = Devil;
    private double _s = 1, _w, _h;                 // ölçek, ekrandaki genişlik / yükseklik

    private State _state = State.Idle;
    private double _x = double.NaN, _y, _targetX, _homeX;
    private int _tick, _wait = 30, _blink, _squashTicks;
    private bool _lookRight = true;
    private Point _grab;

    private int _excite;                    // heyecan zıplamasının kalan kare sayısı
    private bool _pendingExcite;            // panel kapalıyken gelen bildirim: açılınca zıplar
    private const int ExciteTicks = 30;     // iki zıplama
    private bool _enabled = true;

    // Dönüş: başlangıç → yolculuk → varış; her karakterde süreler aynı, efekt farklı
    private const int StartTicks = 12, EndTicks = 16;
    private double _fromX, _fromY;
    private int _flight, _travelTicks;
    private double _spin, _spinSpeed, _travelSign;

    // Kedi ile fare: kedi (asıl karakter) küçük fareyi kovalar, fare kaçar
    private const double BuddyScale = 0.62;
    private readonly Image _buddy = new() { Stretch = Stretch.Fill, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly ScaleTransform _buddyScale = new(1, 1);
    private bool _chase;
    private double _bx = double.NaN, _by, _bw, _bh;
    private bool _bRight;
    private int _bHop, _bHopLen;
    private double _bHopFrom, _bHopTo, _bHopH;
    private int _chaseTimer = 200;
    private bool _catResting;

    /// <summary>Müzik çalıyor: yerinde dans eder.</summary>
    public bool Dancing { get; set; }


    public PanelPet(Canvas layer, FrameworkElement perch, Border island)
    {
        _layer = layer;
        _perch = perch;
        _island = island;

        RenderOptions.SetEdgeMode(_img, EdgeMode.Aliased);
        RenderOptions.SetBitmapScalingMode(_img, BitmapScalingMode.NearestNeighbor);
        _img.RenderTransform = new TransformGroup { Children = { _scale, _rot } };
        _layer.Children.Add(_web);           // ağ ipi karakterin arkasında
        _layer.Children.Add(_webDot);
        _layer.Children.Add(_cheese);        // peynir tekerleği karakterin altında
        foreach (var t in _trail) _layer.Children.Add(t);
        _layer.Children.Add(_hole1);
        _layer.Children.Add(_hole2);
        _layer.Children.Add(_mound);
        RenderOptions.SetEdgeMode(_buddy, EdgeMode.Aliased);
        _buddy.RenderTransform = _buddyScale;
        _layer.Children.Add(_buddy);
        _layer.Children.Add(_img);
        _layer.Children.Add(_carrot);        // havuç ağızda, önde
        _layer.Children.Add(_stub);
        BuildStorm();
        BuildCheese();
        BuildCarrot();
        BuildStub();
        _layer.Children.Add(_storm);         // kasırga önde: alt gövdeyi sarar
        _layer.Children.Add(_hatHost);       // yılbaşı şapkası karakterin önünde
        BuildHat();
        ApplyScale(1);

        _img.MouseLeftButtonDown += OnDown;
        _img.MouseMove += OnMove;
        _img.MouseLeftButtonUp += OnUp;
        _img.LostMouseCapture += (_, _) => { if (_state == State.Held) StartReturn(); };

        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) => Step();

        _layer.IsVisibleChanged += (_, _) =>
        {
            if (_layer.IsVisible)
            {
                if (!_enabled) return;
                _timer.Start();
                if (_pendingExcite) { _pendingExcite = false; Excite(); }
                Step();
            }
            else
            {
                _timer.Stop();
                if (_state == State.Held) _img.ReleaseMouseCapture();
                if (_state is State.Held or State.Return) Land(_homeX);
            }
        };
    }

    /// <summary>Ayarlardan açıp kapatma.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            _img.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            _buddy.Visibility = value && _chase ? Visibility.Visible : Visibility.Collapsed;
            if (!value)
            {
                if (_state == State.Held) _img.ReleaseMouseCapture();
                _timer.Stop();
                _pendingExcite = false;
                if (!double.IsNaN(_x)) Land(_homeX);
            }
            else if (_layer.IsVisible) _timer.Start();
        }
    }

    /// <summary>Karakteri ve boyutunu değiştirir.</summary>
    public void Configure(string kind, double scale)
    {
        var skin = SkinFor(kind);
        bool changed = skin != _skin || Math.Abs(scale - _s) > 0.001;
        if (!changed) return;
        if (_state == State.Held) _img.ReleaseMouseCapture();
        if (skin != _skin) { _skin = skin; _cache.Clear(); }
        _chase = skin == Cat;
        _buddy.Visibility = _chase && _enabled ? Visibility.Visible : Visibility.Collapsed;
        ApplyScale(scale);
        _x = _bx = double.NaN; // yeni boyda şeridin üstüne yeniden yerleşsin
        _state = State.Idle;
        _wait = 20;
        HideEffects();
        if (_layer.IsVisible && _enabled) Step();
    }

    private void ApplyScale(double s)
    {
        _s = s;
        _w = Cols * BasePx * s;
        _h = Rows * BasePx * s;
        _img.Width = _w;
        _img.Height = _h;
        _scale.CenterX = _w / 2; _scale.CenterY = _h;
        _rot.CenterX = _w / 2; _rot.CenterY = _h / 2;
        _storm.RenderTransform = new ScaleTransform(s, s);
        _cheeseScale.ScaleX = _cheeseScale.ScaleY = s;
        _bw = Cols * BasePx * s * BuddyScale;
        _bh = Rows * BasePx * s * BuddyScale;
        _buddy.Width = _bw;
        _buddy.Height = _bh;
        _buddyScale.CenterX = _bw / 2; _buddyScale.CenterY = _bh;
    }

    /// <summary>Yeni bildirim: iki kez heyecanla zıplar (panel kapalıysa açılınca).</summary>
    public void Excite()
    {
        if (!_enabled) return;
        if (!_layer.IsVisible) { _pendingExcite = true; return; }
        if (_state is State.Held or State.Return) return;
        _state = State.Excite;
        _excite = ExciteTicks;
    }

    // ================================================================ konum sınırları

    private bool TryBounds(out double minX, out double maxX, out double perchY)
    {
        minX = maxX = perchY = 0;
        if (!_perch.IsVisible || _perch.ActualWidth <= 0) return false;
        Point p = _perch.TranslatePoint(new Point(0, 0), _layer);
        // Ada biçiminde üst köşeler çok yuvarlak: köşede kırpılmasın
        Point origin = _layer.TranslatePoint(new Point(0, 0), _island);
        double corner = _island.CornerRadius.TopLeft - origin.X + 4;
        minX = Math.Max(p.X + 6, corner);
        maxX = Math.Max(minX, p.X + _perch.ActualWidth - 6 - _w);
        perchY = p.Y + BaseFootOverlap * _s - _h;
        return true;
    }

    // ================================================================ döngü

    private void Step()
    {
        _tick++;
        if (!TryBounds(out double minX, out double maxX, out double perchY)) return;
        if (double.IsNaN(_x)) { _x = _targetX = _homeX = minX + (maxX - minX) * _rnd.NextDouble(); _y = perchY; }

        var f = new Pose();
        if (Dancing && _state is State.Idle or State.Walk) { _state = State.Dance; _x = Math.Clamp(_x, minX, maxX); }
        if (_chase && _state is State.Idle or State.Walk) StepChaseCat(minX, maxX, perchY, ref f);
        else switch (_state)
        {
            case State.Dance:
                if (!Dancing) { _y = perchY; Land(_x); break; }
                // ~115 BPM: her 8 karede bir zıplar, iki vuruşta bir yön değiştirir
                int beat = _tick % 8;
                _y = perchY - 4 * _s * Math.Sin(Math.PI * beat / 8);
                if (beat == 0) _squashTicks = 3;
                _lookRight = _tick / 16 % 2 == 0;
                f.Walk = _tick / 4 % 2 == 1;
                f.MouthOpen = _tick / 8 % 4 == 0;
                _homeX = _x;
                break;

            case State.Excite:
                // Ağzı açık, ayakları çırparak iki yüksek zıplama
                double ph = (ExciteTicks - _excite) / (ExciteTicks / 2.0); // 0..2
                _y = perchY - 10 * _s * Math.Abs(Math.Sin(Math.PI * ph));
                f.MouthOpen = f.Kick = true;
                _lookRight = _excite / 5 % 2 == 0;
                if (--_excite <= 0)
                {
                    _y = perchY;
                    _squashTicks = 6;
                    Land(_x);
                }
                break;

            case State.Idle:
                _y = perchY;
                _x = Math.Clamp(_x, minX, maxX);
                if (_eat > 0)
                {
                    // Tavşan havucunu kemiriyor: ağzı açılıp kapanır, havuç kısalır
                    if (--_eat == 0) StartCarrotToss(); // bitince artığı arkaya fırlatır
                    f.MouthOpen = _eat / 5 % 2 == 0;
                    f.Ear = _eat % 40 < 4;              // keyifle kulak oynatır
                    break;
                }
                if (_skin == Rabbit)
                {
                    f.Ear = _tick % 90 < 5;              // arada kulak oynatır
                    // Sevinç zıplaması: havada kendi etrafında dönüp ayak çırpar
                    if (_binky == 0 && _rnd.Next(350) == 0) _binky = BinkyTicks;
                    if (_binky > 0)
                    {
                        double bt = 1 - --_binky / (double)BinkyTicks;
                        _y = perchY - 9 * _s * Math.Sin(Math.PI * bt);
                        f.Kick = true;
                        f.Ear = true;
                        f.MouthOpen = true;
                        if (_binky == BinkyTicks / 2) _lookRight = !_lookRight;      // havada döner
                        f.Angle = (_lookRight ? 1 : -1) * 18 * Math.Sin(Math.PI * bt);
                        if (_binky == 0) _squashTicks = 5;
                        break;
                    }
                }
                if (--_wait <= 0)
                {
                    _targetX = minX + (maxX - minX) * _rnd.NextDouble();
                    if (Math.Abs(_targetX - _x) < 14 * _s) { _wait = 20; break; }
                    _lookRight = _targetX > _x;
                    _state = State.Walk;
                }
                else if (_wait % 47 == 0 && _rnd.Next(3) == 0) _lookRight = !_lookRight; // etrafa bakınır
                f.MouthOpen = _wait % 90 < 12; // arada bir esner
                break;

            case State.Walk:
                _y = perchY;
                double speed = 1.0 * _s;
                if (_skin.Hops)
                {
                    // Tavşan: 12 karelik döngünün 8'inde havada, yalnızca havadayken ilerler
                    int hp = _tick % 12;
                    if (hp < 8)
                    {
                        _x += Math.Sign(_targetX - _x) * speed * 1.5;
                        _y = perchY - 6 * _s * Math.Sin(Math.PI * hp / 8);
                        f.Walk = true;
                    }
                }
                else
                {
                    _x += Math.Sign(_targetX - _x) * speed;
                    f.Walk = _tick / 5 % 2 == 1;
                    if (f.Walk) _y -= _s; // adım atarken hafif sekme
                }
                if (Math.Abs(_targetX - _x) <= speed * 1.5 || _x < minX || _x > maxX)
                {
                    _x = Math.Clamp(_targetX, minX, maxX);
                    _y = perchY;
                    _state = State.Idle;
                    _wait = 40 + _rnd.Next(90);
                    if (_skin == Rabbit && _rnd.Next(2) == 0) _eat = EatTicks; // durunca havuç çıkarır
                }
                break;

            case State.Held:
                f.MouthOpen = true;
                f.Kick = _tick / 3 % 2 == 0; // havada ayak çırpar
                break;

            case State.Return:
                StepReturn(minX, maxX, perchY, ref f);
                break;
        }

        if (_blink > 0) _blink--;
        else if (_rnd.Next(110) == 0) _blink = 4;

        if (_chase) StepBuddy(minX, maxX, perchY);
        if (_state != State.Idle) _eat = _binky = 0;
        UpdateCarrot();
        UpdateStub();

        // İnişte basılıp toparlanma
        double sx = 1, sy = 1;
        if (_squashTicks > 0)
        {
            _squashTicks--;
            double k = _squashTicks / 6.0;
            sy = 1 - 0.25 * k;
            sx = 1 + 0.15 * k;
        }
        _scale.ScaleX = sx * f.SpinX;
        _scale.ScaleY = Math.Max(0.001, sy * f.SinkY);
        _rot.Angle = f.Angle;

        string legs = f.Kick ? _skin.LegsKick : f.Walk ? _skin.LegsB : _skin.LegsA;
        _img.Source = Frame(_skin, f.MouthOpen, legs, _blink > 0 ? 'B' : _lookRight ? '>' : '<', f.Back, f.Ear);
        Canvas.SetLeft(_img, _x);
        Canvas.SetTop(_img, _y);
        UpdateHat();
    }

    /// <summary>Bir karede çizilecek duruş.</summary>
    private struct Pose
    {
        public bool Walk, MouthOpen, Kick, Back, Ear;   // Ear: kulak oynatma karesi
        public double SpinX, Angle, SinkY;   // SinkY: deliğe girerken ayaklarından aşağı küçülme
        public Pose() { SpinX = 1; SinkY = 1; }
    }

    // ================================================================ kedi ile fare

    /// <summary>Kedi fareyi kovalar; arada yorulup oturur, esner.</summary>
    private void StepChaseCat(double minX, double maxX, double perchY, ref Pose f)
    {
        _x = Math.Clamp(_x, minX, maxX);
        _y = perchY;
        if (double.IsNaN(_bx)) return;
        double catC = _x + _w / 2, mouseC = _bx + _bw / 2;
        _lookRight = mouseC > catC;

        if (_catResting)
        {
            _state = State.Idle;
            f.MouthOpen = _chaseTimer % 70 < 12; // esner
            if (--_chaseTimer <= 0) { _catResting = false; _chaseTimer = 150 + _rnd.Next(200); }
            return;
        }

        _state = State.Walk;
        double gap = mouseC - catC;
        if (Math.Abs(gap) > 8 * _s) _x = Math.Clamp(_x + Math.Sign(gap) * 1.4 * _s, minX, maxX);
        f.Walk = _tick / 3 % 2 == 0;
        if (f.Walk) _y -= _s;
        f.MouthOpen = _tick / 20 % 3 == 0;      // hırlar
        if (--_chaseTimer <= 0) { _catResting = true; _chaseTimer = 70 + _rnd.Next(80); }
    }

    /// <summary>Fare: kedi yaklaşınca kaçar, köşeye sıkışınca kedinin üstünden atlar; kedi tutulunca güler.</summary>
    private void StepBuddy(double minX, double maxX, double perchY)
    {
        double ground = perchY + _h - BaseFootOverlap * _s;
        double baseY = ground - _bh + BaseFootOverlap * _s * BuddyScale;
        double bMin = minX, bMax = Math.Max(minX, maxX + _w - _bw);
        if (double.IsNaN(_bx))
        {
            // Kedinin uzağında başlasın
            _bx = _x + _w / 2 < (bMin + bMax) / 2 ? bMax : bMin;
            _by = baseY;
        }

        bool walk = false, mouth = false, kick = false;
        double catC = _x + _w / 2;
        if (_bHop > 0)
        {
            // Kedinin üstünden atlayış
            double t = 1 - --_bHop / (double)_bHopLen;
            _bx = _bHopFrom + (_bHopTo - _bHopFrom) * t;
            _by = baseY - _bHopH * Math.Sin(Math.PI * t);
            kick = true;
            mouth = true;
        }
        else
        {
            _by = baseY;
            double mouseC = _bx + _bw / 2, gap = mouseC - catC;
            switch (_state)
            {
                case State.Held or State.Return:
                    // Kedinin hâline güler: yerinde zıplar
                    _bRight = catC > mouseC;
                    mouth = _tick / 4 % 2 == 0;
                    _by = baseY - 2 * _s * Math.Abs(Math.Sin(_tick * 0.4));
                    break;
                case State.Dance:
                    _by = baseY - 3 * _s * BuddyScale * Math.Sin(Math.PI * (_tick % 8) / 8);
                    _bRight = _tick / 16 % 2 == 1;
                    walk = _tick / 4 % 2 == 0;
                    break;
                case State.Excite:
                    _by = baseY - 6 * _s * BuddyScale * Math.Abs(Math.Sin(_tick * 0.2));
                    kick = mouth = true;
                    break;
                default:
                    if (!_catResting && Math.Abs(gap) < 46 * _s)
                    {
                        // Kaç! Kediden uzağa koşar
                        double dir = gap >= 0 ? 1 : -1;
                        double nx = _bx + dir * 2.1 * _s;
                        if (nx < bMin || nx > bMax)
                        {
                            // Köşeye sıkıştı: kedinin üstünden öbür tarafa atlar
                            _bHopLen = 18;
                            _bHop = _bHopLen;
                            _bHopFrom = _bx;
                            _bHopTo = Math.Clamp(catC - dir * 40 * _s - _bw / 2, bMin, bMax);
                            _bHopH = _h + 6 * _s;
                            _bRight = _bHopTo > _bx;
                        }
                        else
                        {
                            _bx = nx;
                            _bRight = dir > 0;
                            walk = _tick / 2 % 2 == 0;
                            _by = baseY - (walk ? 0.8 * _s : 0);
                        }
                    }
                    else
                    {
                        // Güvende: kediye bakıp dil çıkarır
                        _bRight = gap < 0;
                        mouth = _tick % 50 < 10;
                    }
                    break;
            }
        }

        string legs = kick ? Mouse.LegsKick : walk ? Mouse.LegsB : Mouse.LegsA;
        _buddy.Source = Frame(Mouse, mouth, legs, _bRight ? '>' : '<', false);
        Canvas.SetLeft(_buddy, _bx);
        Canvas.SetTop(_buddy, _by);
    }

    private void Land(double x)
    {
        _x = x;
        _state = State.Idle;
        _wait = 30 + _rnd.Next(60);
        HideEffects();
    }

    /// <summary>Fareyle tutulup bırakıldığında (panel, fare dışarıdaysa kapanabilsin diye).</summary>
    public event Action? Released;

    /// <summary>Şu anda fareyle tutulup sürükleniyor mu.</summary>
    public bool Held => _state == State.Held;

    private void StartReturn()
    {
        _state = State.Return;
        Released?.Invoke();
        // Bırakıldığı yerden uzakta, şeridin üstünde rastgele bir yere iner
        if (TryBounds(out double minX, out double maxX, out _) && maxX > minX)
        {
            double span = maxX - minX, pick = minX + span * _rnd.NextDouble();
            for (int i = 0; i < 4 && Math.Abs(pick - _homeX) < span * 0.2; i++)
                pick = minX + span * _rnd.NextDouble();
            _homeX = pick;
        }
        _fromX = _x; _fromY = _y; _flight = 0; _spin = 0;
        _travelTicks = (int)Math.Clamp(24 + Math.Abs(_homeX - _x) / 4, 30, 70); // uzak yol daha uzun sürer
        _travelSign = Math.Abs(_homeX - _x) < 2 ? 0 : Math.Sign(_homeX - _x);
        _lookRight = _homeX > _x;
        _trailCount = 0;
    }

    // ================================================================ yerine dönüş

    private void StepReturn(double minX, double maxX, double perchY, ref Pose f)
    {
        _flight++;
        double tx = Math.Clamp(_homeX, minX, maxX);
        int travelEnd = StartTicks + _travelTicks, end = travelEnd + EndTicks;
        // Aşama ve aşama içindeki ilerleme (0..1)
        int phase = _flight <= StartTicks ? 0 : _flight <= travelEnd ? 1 : 2;
        double t = phase switch
        {
            0 => _flight / (double)StartTicks,
            1 => (_flight - StartTicks) / (double)_travelTicks,
            _ => Math.Min(1, (_flight - travelEnd) / (double)EndTicks),
        };
        double e = t * t * (3 - 2 * t); // yumuşak başla, yumuşak dur

        switch (_skin.Return)
        {
            case ReturnStyle.Tornado: ReturnTornado(phase, t, e, tx, perchY, ref f); break;
            case ReturnStyle.Cheese: ReturnCheese(phase, t, e, tx, perchY, ref f); break;
            case ReturnStyle.Fly: ReturnFly(phase, t, e, tx, perchY, ref f); break;
            case ReturnStyle.Web: ReturnWeb(phase, t, e, tx, perchY, ref f); break;
            case ReturnStyle.Pounce: ReturnPounce(phase, t, e, tx, perchY, ref f); break;
            case ReturnStyle.Burrow: ReturnBurrow(phase, t, e, tx, perchY, ref f); break;
        }
        if (_skin.Return != ReturnStyle.Web) KeepInsidePanel(f.Angle);

        if (_flight >= end)
        {
            Land(tx);
            _y = perchY;
            _squashTicks = 6;
            f = new Pose();
        }
    }

    /// <summary>Dönüş sırasında karakter panelin kenarlarından taşmasın (yatıkken kapladığı alan da hesaba katılır).</summary>
    private void KeepInsidePanel(double angle)
    {
        Point io = _island.TranslatePoint(new Point(0, 0), _layer);
        double a = angle * Math.PI / 180;
        // Merkez etrafında döndürülmüş kutunun yarı genişliği / yüksekliği
        double halfW = (Math.Abs(Math.Cos(a)) * _w + Math.Abs(Math.Sin(a)) * _h) / 2;
        double halfH = (Math.Abs(Math.Sin(a)) * _w + Math.Abs(Math.Cos(a)) * _h) / 2;
        double cx = _x + _w / 2, cy = _y + _h / 2;
        // Ada biçiminde üst köşeler yuvarlak: kenarlardan biraz daha içeride kalsın
        double side = _island.CornerRadius.TopLeft > 20 ? 14 : 3;
        cx = Math.Clamp(cx, io.X + side + halfW, Math.Max(io.X + side + halfW, io.X + _island.ActualWidth - side - halfW));
        cy = Math.Max(cy, io.Y + 2 + halfH);
        _x = cx - _w / 2;
        _y = cy - _h / 2;
    }

    // ---------------------------------------------------------------- Tazmanya: kasırga

    /// <summary>Kendi etrafında dönerek, altında kasırgayla gider.</summary>
    private void ReturnTornado(int phase, double t, double e, double tx, double perchY, ref Pose f)
    {
        double hover = 7 * _s; // kasırganın üstünde biraz havada
        double y0 = Math.Min(_fromY, perchY - hover);
        double opacity;
        if (phase == 0)
        {
            _spinSpeed = 0.35 + 0.85 * t;            // yerinde hızlanır
            opacity = t;
            _x = _fromX;
            _y = _fromY + (y0 - _fromY) * t;
        }
        else if (phase == 1)
        {
            _spinSpeed = 1.2;
            opacity = 1;
            _x = _fromX + (tx - _fromX) * e + Math.Sin(_flight * 0.9) * 1.2 * _s; // savrularak
            _y = y0 + (perchY - hover - y0) * e;
        }
        else
        {
            _spinSpeed = 1.2 * (1 - t) + 0.15;       // yavaşlar, kasırga dağılır
            opacity = 1 - t;
            _x = tx;
            _y = perchY - hover * (1 - t);
        }
        _spin += _spinSpeed;
        double c = Math.Cos(_spin);
        f.Back = c < 0;                               // arkası dönükken yüz görünmez
        f.SpinX = Math.Max(0.2, Math.Abs(c));         // dönerken incelip kalınlaşır
        f.MouthOpen = f.Kick = true;
        UpdateStorm(opacity);
    }

    // ---------------------------------------------------------------- Fare: peynir tekerleği

    /// <summary>
    /// Yere iner, etrafında halka biçiminde bir peynir tekerleği belirir; fare içinde koşarak
    /// tekerleği yuvarlar (hamster tekerleği gibi), yerine varınca tekerlek dağılır.
    /// Tekerlek fareyle aynı yükseklikte kalır, panelden taşmaz.
    /// </summary>
    private void ReturnCheese(int phase, double t, double e, double tx, double perchY, ref Pose f)
    {
        double d = CheeseD * _s;
        double ground = perchY + _h - BaseFootOverlap * _s;      // şeridin üst çizgisi
        double runY = perchY - 2 * _s;                           // tekerleğin içinde, tabanına basarak

        if (phase == 0)
        {
            // Yere iner, tekerlek etrafında büyüyerek belirir
            _x = _fromX;
            _y = _fromY + (runY - _fromY) * e;
            _cheese.Opacity = t;
            _cheeseScale.ScaleX = _cheeseScale.ScaleY = _s * (0.6 + 0.4 * e);
            f.Kick = t < 0.6;
        }
        else if (phase == 1)
        {
            _cheese.Opacity = 1;
            _cheeseScale.ScaleX = _cheeseScale.ScaleY = _s;
            double nx = _fromX + (tx - _fromX) * e;
            _cheeseRot.Angle += (nx - _x) / (d / 2) * 180 / Math.PI; // kaymadan yuvarlanır
            _x = nx;
            _y = runY - Math.Abs(Math.Sin(_flight * 0.8)) * 1.2 * _s; // tıpış tıpış
            f.Walk = _flight / 2 % 2 == 0;                              // hızlı hızlı adım atar
            f.Angle = 8 * _travelSign;                                  // koşarken öne eğilir
        }
        else
        {
            // Tekerlek büyüyüp solarak dağılır, fare yerine iner
            _cheese.Opacity = 1 - t;
            _cheeseScale.ScaleX = _cheeseScale.ScaleY = _s * (1 + 0.3 * t);
            _x = tx;
            _y = runY + (perchY - runY) * e - 4 * _s * Math.Sin(Math.PI * t);
            f.MouthOpen = t > 0.2 && t < 0.7;
        }
        _cheese.Visibility = Visibility.Visible;
        double cd = CheeseD * _cheeseScale.ScaleX;
        // Tekerleğin merkezi farenin gövdesinde, tabanı şeride biraz gömülü
        double cy = ground + BaseFootOverlap * _s * 2 - d / 2;
        Canvas.SetLeft(_cheese, _x + _w / 2 - cd / 2);
        Canvas.SetTop(_cheese, cy - cd / 2);
    }

    // ---------------------------------------------------------------- Pelerinli kahraman: uçuş

    /// <summary>Havalanır, yumruk önde yatay uçar, arkasında hız çizgileri bırakır; dikilip iner.</summary>
    private void ReturnFly(int phase, double t, double e, double tx, double perchY, ref Pose f)
    {
        double lift = 8 * _s;
        double flyY = Math.Min(_fromY, perchY) - lift;
        double tilt = 72 * (_travelSign == 0 ? 0 : _travelSign);
        double trailAlpha;
        if (phase == 0)
        {
            _x = _fromX;
            _y = _fromY + (flyY - _fromY) * e;
            f.Angle = tilt * e;
            f.Kick = t < 0.5;
            trailAlpha = t;
        }
        else if (phase == 1)
        {
            _x = _fromX + (tx - _fromX) * e;
            _y = flyY + Math.Sin(_flight * 0.35) * 1.5 * _s;      // süzülür
            f.Angle = tilt;
            trailAlpha = 1;
        }
        else
        {
            _x = tx;
            _y = flyY + (perchY - flyY) * e;
            f.Angle = tilt * (1 - e);                             // dikilerek iner
            trailAlpha = 1 - t;
        }
        UpdateTrail(trailAlpha);
    }

    // ---------------------------------------------------------------- Ağ kahramanı: ağla sallanma

    /// <summary>Yerinin üstüne ağ atar, iple sallanarak gider, ip uzayıp yere iner, ağ geri çekilir.</summary>
    private void ReturnWeb(int phase, double t, double e, double tx, double perchY, ref Pose f)
    {
        Point top = _island.TranslatePoint(new Point(0, 0), _layer);
        double ax = tx + _w / 2, ay = top.Y + 1;                  // ağın tutunduğu nokta: yerinin tam üstü
        double r1 = perchY - ay;                                  // inince ipin boyu

        // Başlangıç: ip karakterin başına bağlı
        double sx0 = _fromX + _w / 2 - ax, sy0 = Math.Max(4 * _s, _fromY - ay);
        double r0 = Math.Max(6 * _s, Math.Sqrt(sx0 * sx0 + sy0 * sy0));
        double a0 = Math.Atan2(sx0, sy0);

        double hx, hy;      // ipin ucu (karakterin başı)
        double lineEnd = 1; // ipin ne kadarının çizildiği (0..1)
        if (phase == 0)
        {
            // Ağ fırlatılır: ip karakterden yukarı doğru uzar
            _x = _fromX; _y = _fromY;
            hx = _x + _w / 2; hy = _y;
            lineEnd = e;
            f.Kick = true;
            f.MouthOpen = true;
            _webDot.Opacity = t > 0.9 ? 1 : 0;
            DrawWeb(hx, hy, hx + (ax - hx) * lineEnd, hy + (ay - hy) * lineEnd);
            f.Angle = 0;
            return;
        }
        if (phase == 1)
        {
            // Sönümlü sarkaç: öbür tarafa geçip geri gelir, bu sırada ip boyu iniş boyuna yaklaşır
            double a = a0 * Math.Cos(1.5 * Math.PI * t) * (1 - t);
            double r = r0 + (Math.Max(r1 * 0.7, r0 * 0.6) - r0) * e;
            hx = ax + Math.Sin(a) * r; hy = ay + Math.Cos(a) * r;
            f.Angle = -a * 180 / Math.PI;                          // iple birlikte yatar
            f.Kick = true;
        }
        else
        {
            // İp uzar, karakter yerine iner; sonunda ip yukarı çekilir
            double r = Math.Max(r1 * 0.7, r0 * 0.6);
            double down = Math.Min(1, e * 1.6);
            hx = ax; hy = ay + r + (r1 - r) * down;
            if (t > 0.6) lineEnd = 1 - (t - 0.6) / 0.4;           // ip geri sarılır
            f.Kick = down < 1;
        }
        _x = hx - _w / 2;
        _y = hy;
        _webDot.Opacity = lineEnd;
        // İp yukarıdan aşağı çizilir; geri sarılırken üst uç sabit kalır
        DrawWeb(ax, ay, ax + (hx - ax) * lineEnd, ay + (hy - ay) * lineEnd);
    }

    // ---------------------------------------------------------------- Kedi: sıçrayışlarla

    /// <summary>Yere iner, çömelir, uzun sıçrayışlarla yerine gider, inince silkinir.</summary>
    private void ReturnPounce(int phase, double t, double e, double tx, double perchY, ref Pose f)
    {
        if (phase == 0)
        {
            // Yere düşer ve sıçramaya hazırlanır (çömelir)
            _x = _fromX;
            _y = _fromY + (perchY - _fromY) * Math.Min(1, t * 2);
            if (t > 0.5) f.SinkY = 1 - 0.22 * Math.Sin(Math.PI * (t - 0.5)); // çömelir
            f.Kick = t < 0.5;
        }
        else if (phase == 1)
        {
            // Mesafeye göre bir ya da birkaç sıçrayış
            int leaps = (int)Math.Clamp(Math.Round(Math.Abs(tx - _fromX) / (60 * _s)), 1, 4);
            double lt = t * leaps, local = lt - Math.Floor(lt);
            _x = _fromX + (tx - _fromX) * t;
            _y = perchY - 9 * _s * Math.Sin(Math.PI * local);
            bool air = local > 0.08 && local < 0.92;
            f.Kick = air;
            f.MouthOpen = air;
            f.Angle = air ? _travelSign * (local < 0.5 ? -14 : 10) : 0; // kalkışta burun yukarı, inişte aşağı
            if (!air) f.SinkY = 0.85;                                  // iki sıçrayış arası çömelme
        }
        else
        {
            // Silkinir
            _x = tx;
            _y = perchY;
            f.Angle = Math.Sin(t * Math.PI * 6) * 8 * (1 - t);
            f.MouthOpen = t < 0.3;
        }
    }

    // ---------------------------------------------------------------- Tavşan: toprak altından

    /// <summary>
    /// Bırakıldığı yerde, ayaklarının altında delik açıp toprağa girer; toprak kabarığı oradan
    /// yerine doğru ilerler; yerindeki delikten fırlar.
    /// </summary>
    private void ReturnBurrow(int phase, double t, double e, double tx, double perchY, ref Pose f)
    {
        double ground = perchY + _h - BaseFootOverlap * _s;       // yerinin zemini (şeridin üstü)
        double dropGround = _fromY + _h - BaseFootOverlap * _s;   // bırakıldığı yerde ayaklarının altı
        double holeW = 20 * _s, holeH = 5 * _s;
        if (phase == 0)
        {
            // Bırakıldığı yerde kalır: delik açılır, tavşan içine gömülür
            _x = _fromX;
            _y = _fromY;
            double k = Math.Min(1, t / 0.35);                    // önce delik açılır
            ShowHole(_hole1, _fromX + _w / 2, dropGround, holeW, holeH, k);
            if (t < 0.35) f.Kick = true;                           // telaşla eşelenir
            else f.SinkY = 1 - (t - 0.35) / 0.65;                  // sonra gömülür
            return;
        }
        if (phase == 1)
        {
            // Görünmez; toprağın altında bir kabarık bırakıldığı yerden yerine doğru ilerler
            f.SinkY = 0;
            _x = _fromX + (tx - _fromX) * e;
            _y = _fromY + (perchY - _fromY) * e;
            double mx = _x + _w / 2, my = dropGround + (ground - dropGround) * e;
            ShowHole(_hole1, _fromX + _w / 2, dropGround, holeW, holeH, Math.Max(0, 1 - t * 3));
            ShowHole(_hole2, tx + _w / 2, ground, holeW, holeH, Math.Max(0, (t - 0.7) / 0.3));
            _mound.Visibility = Visibility.Visible;
            _mound.Width = 16 * _s;
            _mound.Height = (5 + Math.Abs(Math.Sin(_flight * 0.6)) * 2) * _s;   // toprak kıpırdar
            _mound.Opacity = t < 0.9 ? 1 : (1 - t) * 10;
            Canvas.SetLeft(_mound, mx - _mound.Width / 2);
            Canvas.SetTop(_mound, my - _mound.Height * 0.7);
            return;
        }
        // Yerindeki delikten fırlar, delik kapanır
        _mound.Visibility = Visibility.Collapsed;
        _x = tx;
        double up = Math.Min(1, t / 0.45);
        f.SinkY = up;
        _y = perchY - 9 * _s * Math.Sin(Math.PI * Math.Min(1, t / 0.8));
        f.Kick = t < 0.7;
        f.MouthOpen = t > 0.2 && t < 0.6;
        ShowHole(_hole2, tx + _w / 2, ground, holeW, holeH, 1 - Math.Max(0, (t - 0.5) / 0.5));
    }

    private static void ShowHole(Ellipse hole, double cx, double ground, double w, double h, double opacity)
    {
        hole.Visibility = Visibility.Visible;
        hole.Width = w; hole.Height = h;
        hole.Opacity = Math.Clamp(opacity, 0, 1);
        Canvas.SetLeft(hole, cx - w / 2);
        Canvas.SetTop(hole, ground - h / 2);
    }

    // ================================================================ efektler

    private readonly Ellipse _hole1 = NewHole(), _hole2 = NewHole();
    private readonly Ellipse _mound = new()
    {
        Fill = Frozen("#7A5638"), Stroke = Frozen("#5A3D26"), StrokeThickness = 1,
        IsHitTestVisible = false, Visibility = Visibility.Collapsed,
    };

    private static Ellipse NewHole() => new()
    {
        Fill = Frozen("#1E140C"), Stroke = Frozen("#7A5638"), StrokeThickness = 1.5,
        IsHitTestVisible = false, Visibility = Visibility.Collapsed,
    };

    private void HideEffects()
    {
        _hole1.Visibility = _hole2.Visibility = _mound.Visibility = Visibility.Collapsed;
        _storm.Opacity = 0; _storm.Visibility = Visibility.Collapsed;
        _cheese.Visibility = Visibility.Collapsed;
        foreach (var r in _trail) r.Visibility = Visibility.Collapsed;
        _web.Visibility = _webDot.Visibility = Visibility.Collapsed;
        _rot.Angle = 0;
    }

    // ---------------------------------------------------------------- yılbaşı şapkası

    // Sağa bakarken ucu arkaya (sola) sarkan Noel Baba şapkası; sola bakınca aynalanır.
    // R kırmızı, r koyu kırmızı, W beyaz kürk, w kürk gölgesi
    private static readonly string[] HatRows =
    {
        "WW...........",
        "WwRR.........",
        "..RRRr.......",
        "...RRRRRr....",
        "..RRRRRRRRr..",
        ".RRRRRRRRRRr.",
        "WWWWWWWWWWWWW",
        "wWWWWWWWWWWWw",
    };
    private const int HatCols = 13;
    private static readonly Dictionary<char, Brush> HatPalette = new()
    {
        ['R'] = Frozen("#D7263D"), ['r'] = Frozen("#9E1A2C"), ['W'] = Frozen("#F7F7F7"), ['w'] = Frozen("#C9CFDC"),
    };

    private bool _festive;
    private readonly Canvas _hatHost = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Image _hat = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private ImageSource? _hatRight, _hatLeft;
    private Skin? _hatSkin;
    private int _skullRow, _skullL, _skullR;

    /// <summary>Yılbaşı süsleri açık: karakterin başında Noel Baba şapkası olur.</summary>
    public bool Festive
    {
        get => _festive;
        set
        {
            if (_festive == value) return;
            _festive = value;
            if (!value) _hatHost.Visibility = Visibility.Collapsed;
        }
    }

    private void BuildHat()
    {
        RenderOptions.SetEdgeMode(_hat, EdgeMode.Aliased);
        RenderOptions.SetBitmapScalingMode(_hat, BitmapScalingMode.NearestNeighbor);
        _hatHost.Children.Add(_hat);
        // Karakterle aynı ölçek / dönme dönüşümleri: zıplarken, dönerken şapka da onunla hareket eder
        _hatHost.RenderTransform = _img.RenderTransform;
        _hatRight = HatImage(mirror: false);
        _hatLeft = HatImage(mirror: true);
    }

    private static ImageSource HatImage(bool mirror)
    {
        var g = new DrawingGroup();
        for (int r = 0; r < HatRows.Length; r++)
            for (int c = 0; c < HatCols; c++)
            {
                char ch = HatRows[r][mirror ? HatCols - 1 - c : c];
                if (ch == '.') continue;
                g.Children.Add(new GeometryDrawing(HatPalette[ch], null, new RectangleGeometry(new Rect(c, r, 1, 1))));
            }
        g.Freeze();
        var img = new DrawingImage(g);
        img.Freeze();
        return img;
    }

    /// <summary>Başın üstü: en az 9 piksellik kesintisiz ilk satır (kulakların altı).</summary>
    private void MeasureSkull()
    {
        if (_hatSkin == _skin) return;
        _hatSkin = _skin;
        _skullRow = 2; _skullL = 2; _skullR = Cols - 3;
        for (int r = 0; r < _skin.Head.Length; r++)
        {
            string row = _skin.Head[r];
            int best = 0, bestL = 0, run = 0;
            for (int c = 0; c < row.Length; c++)
            {
                run = row[c] == '.' ? 0 : run + 1;
                if (run > best) { best = run; bestL = c - run + 1; }
            }
            if (best < 9) continue;
            _skullRow = r; _skullL = bestL; _skullR = bestL + best - 1;
            break;
        }
    }

    /// <summary>Şapkayı karakterin kafasına oturtur (karakterle aynı kutuda, kafanın üstüne taşarak).</summary>
    private void UpdateHat()
    {
        bool show = _festive && _enabled && !double.IsNaN(_x) && _img.Visibility == Visibility.Visible
                    && _scale.ScaleY > 0.3; // deliğe girerken / gömülürken gizlenir
        if (!show) { _hatHost.Visibility = Visibility.Collapsed; return; }
        MeasureSkull();
        double px = BasePx * _s;
        _hatHost.Width = _w; _hatHost.Height = _h;
        _hat.Width = HatCols * px;
        _hat.Height = HatRows.Length * px;
        _hat.Source = _lookRight ? _hatRight : _hatLeft;
        double center = (_skullL + _skullR + 1) / 2.0;
        Canvas.SetLeft(_hat, (center - HatCols / 2.0) * px);
        // Kürk bandı kafanın en üst satırına biner
        Canvas.SetTop(_hat, (_skullRow + 1 - HatRows.Length) * px);
        Canvas.SetLeft(_hatHost, _x);
        Canvas.SetTop(_hatHost, _y);
        _hatHost.Visibility = Visibility.Visible;
    }

    // ---------------------------------------------------------------- kasırga

    private const double StormW = 48, StormH = 30;
    private readonly Canvas _storm = new() { Width = StormW, Height = StormH, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Ellipse[] _rings = new Ellipse[5];
    private readonly Rectangle[] _specks = new Rectangle[7];

    private void BuildStorm()
    {
        RenderOptions.SetEdgeMode(_storm, EdgeMode.Aliased);
        var light = Frozen("#E6DCD0");
        var dust = Frozen("#B08A6E");
        for (int i = 0; i < _rings.Length; i++)
        {
            _rings[i] = new Ellipse
            {
                Width = StormW - i * 9, Height = 8,
                Stroke = i % 2 == 0 ? light : dust, StrokeThickness = 2,
                StrokeDashArray = new DoubleCollection { 3, 2 },
            };
            _storm.Children.Add(_rings[i]);
        }
        for (int i = 0; i < _specks.Length; i++)
        {
            _specks[i] = new Rectangle { Width = 2, Height = 2, Fill = i % 2 == 0 ? light : dust };
            _storm.Children.Add(_specks[i]);
        }
    }

    private void UpdateStorm(double opacity)
    {
        _storm.Visibility = Visibility.Visible;
        _storm.Opacity = Math.Clamp(opacity, 0, 1);
        double cx = StormW / 2;
        for (int i = 0; i < _rings.Length; i++)
        {
            var r = _rings[i];
            // Halkalar aşağı doğru daralır ve birbirinden farklı yöne sallanır
            double wob = Math.Sin(_tick * 0.8 + i * 1.3) * (1.5 + i * 0.6);
            Canvas.SetLeft(r, cx - r.Width / 2 + wob);
            Canvas.SetTop(r, i * 5.5);
            r.StrokeDashOffset = -_tick * (1.5 + i * 0.4); // dönüyormuş gibi akan kesikler
        }
        for (int i = 0; i < _specks.Length; i++)
        {
            double a = _tick * 0.55 + i * (Math.PI * 2 / _specks.Length);
            double level = i % 4;
            double radius = (StormW / 2 + 2) - level * 7;
            Canvas.SetLeft(_specks[i], cx + Math.Cos(a) * radius - 1);
            Canvas.SetTop(_specks[i], 2 + level * 5.5 + Math.Sin(a) * 3);
        }
        // Huni karakterin beline oturur, sivri ucu yere değer
        Canvas.SetLeft(_storm, _x + _w / 2 - StormW * _s / 2);
        Canvas.SetTop(_storm, _y + _h - (StormH - 8) * _s);
    }

    // ---------------------------------------------------------------- peynir tekerleği

    // Halka biçiminde peynir: fare ortasında koşar
    private const double CheeseD = 34, CheeseRing = 5;
    private readonly Canvas _cheese = new() { Width = CheeseD, Height = CheeseD, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly RotateTransform _cheeseRot = new(0, CheeseD / 2, CheeseD / 2);
    private readonly ScaleTransform _cheeseScale = new(1, 1);

    private void BuildCheese()
    {
        _cheese.RenderTransform = new TransformGroup { Children = { _cheeseRot, _cheeseScale } };
        _cheese.Children.Add(new Ellipse
        {
            Width = CheeseD, Height = CheeseD,
            Stroke = Frozen("#F7C948"), StrokeThickness = CheeseRing,
        });
        _cheese.Children.Add(new Ellipse
        {
            Width = CheeseD, Height = CheeseD, Stroke = Frozen("#C9962A"), StrokeThickness = 1,
        });
        // Halkanın üstündeki peynir delikleri: dönerken yuvarlandığı belli olsun
        var hole = Frozen("#C9962A");
        double r = CheeseD / 2 - CheeseRing / 2;
        for (int i = 0; i < 6; i++)
        {
            double a = i * Math.PI / 3, d = i % 2 == 0 ? 3 : 2;
            var h = new Ellipse { Width = d, Height = d, Fill = hole };
            Canvas.SetLeft(h, CheeseD / 2 + Math.Cos(a) * r - d / 2);
            Canvas.SetTop(h, CheeseD / 2 + Math.Sin(a) * r - d / 2);
            _cheese.Children.Add(h);
        }
    }

    // ---------------------------------------------------------------- havuç

    private const int EatTicks = 150;        // ~5 sn kemirme
    private int _eat;
    private const int BinkyTicks = 18;
    private int _binky;                      // sevinç zıplamasının kalan karesi

    // Biten havucun artığı: arkaya doğru dönerek uçar ve kaybolur
    private const int TossTicks = 22;
    private int _toss;
    private double _tossX, _tossY, _tossDir;
    private readonly RotateTransform _stubRot = new(0, 3.5, 1);
    private readonly ScaleTransform _stubScale = new(1, 1);
    private readonly Canvas _stub = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };

    private void BuildStub()
    {
        RenderOptions.SetEdgeMode(_stub, EdgeMode.Aliased);
        _stub.RenderTransform = new TransformGroup { Children = { _stubRot, _stubScale } };
        _stub.Children.Add(new Polygon
        {
            Points = new PointCollection { new(0, 1), new(3, 0), new(3, 2) },
            Fill = Frozen("#F28C28"),
        });
        _stub.Children.Add(new Polygon
        {
            Points = new PointCollection { new(3, 0.5), new(7, -2), new(5, 1), new(7, 4), new(3, 1.5) },
            Fill = Frozen("#4CAF50"),
        });
    }

    private void StartCarrotToss()
    {
        _toss = TossTicks;
        _tossDir = _lookRight ? -1 : 1;   // omzunun üstünden arkaya
        _tossX = _x + _w / 2;
        _tossY = _y + 6 * BasePx * _s;
    }

    private void UpdateStub()
    {
        if (_toss <= 0) { _stub.Visibility = Visibility.Collapsed; return; }
        double t = 1 - --_toss / (double)TossTicks;
        _stub.Visibility = Visibility.Visible;
        _stub.Opacity = t < 0.7 ? 1 : (1 - t) / 0.3;
        _stubRot.Angle = _tossDir * 720 * t;
        _stubScale.ScaleX = _stubScale.ScaleY = _s * 1.4;
        double x = _tossX + _tossDir * 30 * _s * t;
        double y = _tossY - 14 * _s * Math.Sin(Math.PI * t) + 10 * _s * t;   // kavis çizip aşağı
        Canvas.SetLeft(_stub, x);
        Canvas.SetTop(_stub, y);
    }
    private readonly Canvas _carrot = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly ScaleTransform _carrotScale = new(1, 1, 0, 3);

    private void BuildCarrot()
    {
        RenderOptions.SetEdgeMode(_carrot, EdgeMode.Aliased);
        _carrot.RenderTransform = _carrotScale;
        // Yerel koordinatlar: sivri ucu (0,3) ağızda, yaprakları x=12'den sonra
        _carrot.Children.Add(new Polygon
        {
            Points = new PointCollection { new(0, 3), new(12, 0.5), new(12, 5.5) },
            Fill = Frozen("#F28C28"), Stroke = Frozen("#C2621A"), StrokeThickness = 0.6,
        });
        _carrot.Children.Add(new Polygon
        {
            Points = new PointCollection { new(11.5, 2), new(16, -1), new(14, 2.5), new(17, 3), new(14, 3.5), new(16, 7), new(11.5, 4) },
            Fill = Frozen("#4CAF50"),
        });
    }

    /// <summary>Havucu tavşanın ağzına yerleştirir; ısırdıkça kısalır.</summary>
    private void UpdateCarrot()
    {
        if (_eat <= 0 || _skin != Rabbit || _state != State.Idle) { _carrot.Visibility = Visibility.Collapsed; return; }
        _carrot.Visibility = Visibility.Visible;
        double left = _eat / (double)EatTicks;           // kalan oran
        double len = 0.35 + 0.65 * left;
        double dir = _lookRight ? 1 : -1;
        _carrotScale.ScaleX = dir * _s * len;
        _carrotScale.ScaleY = _s;
        // Ağız: ızgarada 7. satır, yüzün ortası; havuç baktığı yöne doğru uzanır
        double mouthX = _x + _w / 2 + dir * 2 * BasePx * _s;
        double mouthY = _y + 7 * BasePx * _s + (_eat / 5 % 2 == 0 ? _s : 0); // çiğnerken oynar
        Canvas.SetLeft(_carrot, mouthX);
        Canvas.SetTop(_carrot, mouthY - 3);
    }

    // ---------------------------------------------------------------- hız çizgileri

    private readonly Rectangle[] _trail = Enumerable.Range(0, 6).Select(i => new Rectangle
    {
        Height = 2, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
        Fill = i % 3 == 1 ? Frozen("#F08A24") : Frozen("#FFFFFF"),
    }).ToArray();
    private readonly Point[] _trailPos = new Point[12];
    private int _trailCount;

    private void UpdateTrail(double alpha)
    {
        // Son konumları sakla; çizgiler karakterin geride bıraktığı yerlerde, gittikçe soluk
        for (int i = _trailPos.Length - 1; i > 0; i--) _trailPos[i] = _trailPos[i - 1];
        _trailPos[0] = new Point(_x + _w / 2, _y + _h / 2);
        _trailCount = Math.Min(_trailCount + 1, _trailPos.Length);

        for (int i = 0; i < _trail.Length; i++)
        {
            var r = _trail[i];
            int idx = 2 + i * 2;
            if (idx >= _trailCount || _travelSign == 0) { r.Visibility = Visibility.Collapsed; continue; }
            Point p = _trailPos[idx];
            r.Visibility = Visibility.Visible;
            r.Width = (14 - i) * _s;
            r.Height = 2 * _s;
            r.Opacity = Math.Clamp(alpha * (1 - i / (double)_trail.Length), 0, 1);
            double lane = (i % 3 - 1) * 5 * _s;                    // üç şerit: üst, orta, alt
            Canvas.SetLeft(r, p.X - r.Width / 2);
            Canvas.SetTop(r, p.Y + lane);
        }
    }

    // ---------------------------------------------------------------- ağ ipi

    private readonly Line _web = new()
    {
        Stroke = Frozen("#EDEFF7"), StrokeThickness = 1.2, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
    };
    private readonly Ellipse _webDot = new()
    {
        Width = 5, Height = 5, Fill = Frozen("#EDEFF7"), IsHitTestVisible = false, Visibility = Visibility.Collapsed,
    };

    private void DrawWeb(double x1, double y1, double x2, double y2)
    {
        _web.Visibility = _webDot.Visibility = Visibility.Visible;
        _web.StrokeThickness = Math.Max(1, 1.2 * _s);
        _web.X1 = x1; _web.Y1 = y1; _web.X2 = x2; _web.Y2 = y2;
        // Ağ yumağı: fırlatılırken ipin ucunda, sonra tutunduğu noktada
        bool shooting = _flight <= StartTicks;
        Canvas.SetLeft(_webDot, (shooting ? x2 : x1) - 2.5);
        Canvas.SetTop(_webDot, (shooting ? y2 : y1) - 2.5);
    }

    // ================================================================ sürükleme

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_state != State.Held && _state != State.Return) _homeX = _x;
        _grab = e.GetPosition(_img);
        _state = State.Held;
        _squashTicks = 0;
        HideEffects();
        _scale.ScaleX = _scale.ScaleY = 1;
        _img.CaptureMouse();
        e.Handled = true;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_state != State.Held) return;
        // Panelin (Island) içinde kalsın
        Point io = _island.TranslatePoint(new Point(0, 0), _layer);
        Point m = e.GetPosition(_layer);
        double nx = Math.Clamp(m.X - _grab.X, io.X + 2, Math.Max(io.X + 2, io.X + _island.ActualWidth - _w - 2));
        double ny = Math.Clamp(m.Y - _grab.Y, io.Y, Math.Max(io.Y, io.Y + _island.ActualHeight - _h - 4));
        if (Math.Abs(nx - _x) > 0.5) _lookRight = nx > _x;
        _x = nx; _y = ny;
        Canvas.SetLeft(_img, _x);
        Canvas.SetTop(_img, _y);
        e.Handled = true;
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (_state != State.Held) return;
        StartReturn();
        _img.ReleaseMouseCapture();
        e.Handled = true;
    }

    // ================================================================ çizim

    private ImageSource Frame(Skin skin, bool mouthOpen, string legs, char eye, bool back, bool ear = false)
    {
        ear &= skin.Alt != null;
        string key = $"{skin.Key}{mouthOpen}{legs}{eye}{back}{ear}";
        if (_cache.TryGetValue(key, out var src)) return src;

        var rows = new List<string>(skin.Head);
        if (ear) foreach (var (row, text) in skin.Alt!) rows[row] = text;
        rows.AddRange(mouthOpen ? skin.MouthOpen : skin.MouthShut);
        rows.AddRange(skin.Body);
        rows.Add(legs);

        var groups = new Dictionary<char, GeometryGroup>();
        for (int r = 0; r < Rows; r++)
        for (int c = 0; c < Cols; c++)
        {
            char ch = rows[r][c];
            if (ch == '.') continue;
            if (back)
            {
                // Arkadan: kulaklar ve ayaklar kalır, gerisi kürk; ortada küçük kuyruk
                bool isLegs = r == Rows - 1;
                if (!(ch == 'P' && r < 2) && !isLegs) ch = skin.Fur;
                if (r is >= 11 and <= 12 && c == 8) ch = 'D';
            }
            else if (ch is '<' or '>')
                ch = eye == 'B' ? 'D' : (ch == eye ? 'K' : 'E'); // bebek bakılan tarafta
            if (!skin.Palette.ContainsKey(ch)) continue;
            if (!groups.TryGetValue(ch, out var g)) groups[ch] = g = new GeometryGroup();
            g.Children.Add(new RectangleGeometry(new Rect(c, r, 1, 1)));
        }

        var dg = new DrawingGroup();
        // Tuval her karede aynı boyda kalsın
        dg.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, Cols, Rows))));
        foreach (var (ch, g) in groups) dg.Children.Add(new GeometryDrawing(skin.Palette[ch], null, g));
        dg.Freeze();
        var img = new DrawingImage(dg);
        img.Freeze();
        _cache[key] = img;
        return img;
    }

    private static SolidColorBrush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
