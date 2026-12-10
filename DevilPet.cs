using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace MNotification;

/// <summary>
/// Açık paneldeki sekme şeridinin üstünde gezinen piksel Tazmanya canavarı.
/// Fareyle tutulup panel içinde sürüklenebilir; bırakılınca kendi etrafında dönüp
/// altında bir kasırga çıkararak eski yerine döner. Müzikte dans eder, bildirimde zıplar.
/// </summary>
public sealed class DevilPet
{
    private const double Px = 2;            // bir pikselin ekrandaki boyu
    private const int Cols = 17, Rows = 15;
    private const double W = Cols * Px, H = Rows * Px;
    private const double FootOverlap = 4;   // ayakların şeridin içine girdiği pay

    private static readonly Dictionary<char, Brush> Palette = new()
    {
        ['B'] = Frozen("#7A5040"), // gövde
        ['D'] = Frozen("#2E211D"), // koyu (kaş, ayak, pençe, kapalı ağız)
        ['W'] = Frozen("#F4EFE6"), // göğüsteki beyaz bant
        ['P'] = Frozen("#F28B9B"), // pembe kulaklar
        ['Q'] = Frozen("#E8667A"), // dil
        ['E'] = Frozen("#FFFFFF"), // göz akı
        ['K'] = Frozen("#111111"), // göz bebeği
        ['N'] = Frozen("#1A1210"), // burun
        ['R'] = Frozen("#9E2236"), // ağız içi
        ['T'] = Frozen("#FFFFFF"), // dişler
    };

    // < ve >: gözün sol ve sağ yarısı (bakış yönüne göre göz akı ya da bebek olur)
    private static readonly string[] Head =
    {
        ".PP...........PP.",
        ".PPBB.......BBPP.",
        "..BBBBBBBBBBBBB..",
        ".BBDDBBBBBBBDDBB.",   // çatık kaşlar
        ".BBB<>BBBBB<>BBB.",
        ".BBBBBBNNNBBBBBB.",
    };
    private static readonly string[] MouthOpen =
    {
        "BBBRTTTTTTTTTRBBB",   // geniş çene, üst dişler
        "BBBRRRRQQQRRRRBBB",
        ".BBBTRTRTRTRTBBB.",   // alt dişler
    };
    private static readonly string[] MouthShut =
    {
        ".BBBBDDDDDDDBBBB.",
        ".BBBBBTBBBTBBBBB.",   // dışarı taşan iki diş
        "..BBBBBBBBBBBBB..",
    };
    private static readonly string[] Body =
    {
        ".BWWWWWWWWWWWWWB.",
        "BB.BBBBBBBBBBB.BB",
        "DB.BBBBBBBBBBB.BD",   // pençeler
        "...BBBBBBBBBBB...",
        "....BBBBBBBBB....",
    };
    private const string LegsA = "...DDD.....DDD...";
    private const string LegsB = "....DDD...DDD....";
    private const string LegsKick = "...D.D.....D.D...";

    private enum State { Idle, Walk, Held, Return, Dance, Excite }

    private readonly Canvas _layer;
    private readonly FrameworkElement _perch;
    private readonly Border _island;
    private readonly Image _img = new() { Width = W, Height = H, Stretch = Stretch.Fill, Cursor = Cursors.Hand };
    private readonly ScaleTransform _scale = new(1, 1, W / 2, H);
    private readonly DispatcherTimer _timer;
    private readonly Random _rnd = new();
    private readonly Dictionary<string, ImageSource> _cache = new();

    private State _state = State.Idle;
    private double _x = double.NaN, _y, _targetX, _homeX;
    private int _tick, _wait = 30, _blink, _squashTicks;
    private bool _lookRight = true;
    private Point _grab;
    private double _fromX, _fromY;

    // Dönerek dönüş: hızlanma → kasırgayla yolculuk → yavaşlama
    private const int SpinUpTicks = 12, SpinDownTicks = 16;
    private int _flight, _travelTicks;
    private double _spin, _spinSpeed;

    private int _excite;                    // heyecan zıplamasının kalan kare sayısı
    private bool _pendingExcite;            // panel kapalıyken gelen bildirim: açılınca zıplar
    private const int ExciteTicks = 30;     // iki zıplama
    private bool _enabled = true;

    // Kasırga: aşağı doğru daralan, dalgalanan toz halkaları ve etrafında savrulan toz zerreleri
    private const double StormW = 48, StormH = 30;
    private readonly Canvas _storm = new() { Width = StormW, Height = StormH, IsHitTestVisible = false, Opacity = 0, Visibility = Visibility.Collapsed };
    private readonly Ellipse[] _rings = new Ellipse[5];
    private readonly Rectangle[] _specks = new Rectangle[7];

    /// <summary>Müzik çalıyor: yerinde dans eder.</summary>
    public bool Dancing { get; set; }

    /// <summary>Ayarlardan açıp kapatma.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            _img.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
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

    /// <summary>Yeni bildirim: iki kez heyecanla zıplar (panel kapalıysa açılınca).</summary>
    public void Excite()
    {
        if (!_enabled) return;
        if (!_layer.IsVisible) { _pendingExcite = true; return; }
        if (_state is State.Held or State.Return) return;
        _state = State.Excite;
        _excite = ExciteTicks;
    }

    public DevilPet(Canvas layer, FrameworkElement perch, Border island)
    {
        _layer = layer;
        _perch = perch;
        _island = island;

        RenderOptions.SetEdgeMode(_img, EdgeMode.Aliased);
        RenderOptions.SetBitmapScalingMode(_img, BitmapScalingMode.NearestNeighbor);
        _img.RenderTransform = _scale;
        _layer.Children.Add(_img);
        BuildStorm();
        _layer.Children.Add(_storm); // canavarın önünde: alt gövdesini sarar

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

    // ---------------------------------------------------------------- konum sınırları

    private bool TryBounds(out double minX, out double maxX, out double perchY)
    {
        minX = maxX = perchY = 0;
        if (!_perch.IsVisible || _perch.ActualWidth <= 0) return false;
        Point p = _perch.TranslatePoint(new Point(0, 0), _layer);
        // Ada biçiminde üst köşeler çok yuvarlak: köşede kırpılmasın
        Point origin = _layer.TranslatePoint(new Point(0, 0), _island);
        double corner = _island.CornerRadius.TopLeft - origin.X + 4;
        minX = Math.Max(p.X + 6, corner);
        maxX = Math.Max(minX, p.X + _perch.ActualWidth - 6 - W);
        perchY = p.Y + FootOverlap - H;
        return true;
    }

    // ---------------------------------------------------------------- döngü

    private void Step()
    {
        _tick++;
        if (!TryBounds(out double minX, out double maxX, out double perchY)) return;
        if (double.IsNaN(_x)) { _x = _targetX = _homeX = minX + (maxX - minX) * _rnd.NextDouble(); _y = perchY; }

        bool walkFrame = false, mouthOpen = false, kick = false, back = false;
        double spinX = 1;
        if (Dancing && _state is State.Idle or State.Walk) { _state = State.Dance; _x = Math.Clamp(_x, minX, maxX); }
        switch (_state)
        {
            case State.Dance:
                if (!Dancing) { _y = perchY; Land(_x); break; }
                // ~115 BPM: her 8 karede bir zıplar, iki vuruşta bir yön değiştirir
                int beat = _tick % 8;
                _y = perchY - 4 * Math.Sin(Math.PI * beat / 8);
                if (beat == 0) _squashTicks = 3;
                _lookRight = _tick / 16 % 2 == 0;
                walkFrame = _tick / 4 % 2 == 1;
                mouthOpen = _tick / 8 % 4 == 0;
                _homeX = _x;
                break;

            case State.Excite:
                // Ağzı açık, ayakları çırparak iki yüksek zıplama
                double ph = (ExciteTicks - _excite) / (ExciteTicks / 2.0); // 0..2
                _y = perchY - 10 * Math.Abs(Math.Sin(Math.PI * ph));
                mouthOpen = true;
                kick = true;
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
                if (--_wait <= 0)
                {
                    _targetX = minX + (maxX - minX) * _rnd.NextDouble();
                    if (Math.Abs(_targetX - _x) < 14) { _wait = 20; break; }
                    _lookRight = _targetX > _x;
                    _state = State.Walk;
                }
                else if (_wait % 47 == 0 && _rnd.Next(3) == 0) _lookRight = !_lookRight; // etrafa bakınır
                mouthOpen = _wait % 90 < 12; // arada bir esner
                break;

            case State.Walk:
                _y = perchY;
                double dir = Math.Sign(_targetX - _x);
                _x += dir * 1.0;
                walkFrame = _tick / 5 % 2 == 1;
                if (walkFrame) _y -= 1; // adım atarken hafif sekme
                if (Math.Abs(_targetX - _x) <= 1.0 || _x < minX || _x > maxX)
                {
                    _x = Math.Clamp(_targetX, minX, maxX);
                    _y = perchY;
                    _state = State.Idle;
                    _wait = 40 + _rnd.Next(90);
                }
                break;

            case State.Held:
                mouthOpen = true;
                kick = _tick / 3 % 2 == 0; // havada ayak çırpar
                break;

            case State.Return:
                StepReturn(minX, maxX, perchY, ref spinX, ref back);
                mouthOpen = true;
                kick = true;
                break;
        }

        if (_blink > 0) _blink--;
        else if (_rnd.Next(110) == 0) _blink = 4;

        // İnişte basılıp toparlanma
        double sx = 1, sy = 1;
        if (_squashTicks > 0)
        {
            _squashTicks--;
            double k = _squashTicks / 6.0;
            sy = 1 - 0.25 * k;
            sx = 1 + 0.15 * k;
        }
        _scale.ScaleX = sx * spinX;
        _scale.ScaleY = sy;

        string legs = kick ? LegsKick : walkFrame ? LegsB : LegsA;
        _img.Source = Frame(mouthOpen, legs, _blink > 0 ? 'B' : _lookRight ? '>' : '<', back);
        Canvas.SetLeft(_img, _x);
        Canvas.SetTop(_img, _y);
    }

    /// <summary>Kendi etrafında dönerek, altında kasırgayla eski yerine gider.</summary>
    private void StepReturn(double minX, double maxX, double perchY, ref double spinX, ref bool back)
    {
        _flight++;
        double tx = Math.Clamp(_homeX, minX, maxX);
        const double Hover = 7; // kasırganın üstünde biraz havada
        int travelEnd = SpinUpTicks + _travelTicks, end = travelEnd + SpinDownTicks;

        double stormOpacity;
        if (_flight <= SpinUpTicks)
        {
            // Yerinde hızlanır, kasırga belirir
            double t = _flight / (double)SpinUpTicks;
            _spinSpeed = 0.35 + 0.85 * t;
            stormOpacity = t;
            _y = _fromY + (Math.Min(_fromY, perchY - Hover) - _fromY) * t;
            _x = _fromX;
        }
        else if (_flight <= travelEnd)
        {
            double t = (_flight - SpinUpTicks) / (double)_travelTicks;
            double e = t * t * (3 - 2 * t); // yumuşak başla, yumuşak dur
            _spinSpeed = 1.2;
            stormOpacity = 1;
            double y0 = Math.Min(_fromY, perchY - Hover);
            _x = _fromX + (tx - _fromX) * e + Math.Sin(_flight * 0.9) * 1.2; // savrularak
            _y = y0 + (perchY - Hover - y0) * e;
        }
        else
        {
            // Yerinde yavaşlar, kasırga dağılır, yere iner
            double t = Math.Min(1, (_flight - travelEnd) / (double)SpinDownTicks);
            _spinSpeed = 1.2 * (1 - t) + 0.15;
            stormOpacity = 1 - t;
            _x = tx;
            _y = perchY - Hover * (1 - t);
        }

        _spin += _spinSpeed;
        double c = Math.Cos(_spin);
        back = c < 0;                           // arkası dönükken yüz görünmez
        spinX = Math.Max(0.2, Math.Abs(c));     // dönerken incelip kalınlaşır
        UpdateStorm(stormOpacity);

        if (_flight >= end)
        {
            HideStorm();
            Land(tx);
            _y = perchY;
            _squashTicks = 6;
            _lookRight = !_lookRight;
            spinX = 1;
            back = false;
        }
    }

    private void Land(double x)
    {
        _x = x;
        _state = State.Idle;
        _wait = 30 + _rnd.Next(60);
        HideStorm();
    }

    private void StartReturn()
    {
        _state = State.Return;
        _fromX = _x; _fromY = _y; _flight = 0; _spin = 0;
        _travelTicks = (int)Math.Clamp(24 + Math.Abs(_homeX - _x) / 4, 30, 70); // uzak yol daha uzun sürer
        _storm.Visibility = Visibility.Visible;
        _lookRight = _homeX > _x;
    }

    // ---------------------------------------------------------------- kasırga

    private void BuildStorm()
    {
        RenderOptions.SetEdgeMode(_storm, EdgeMode.Aliased);
        var light = Frozen("#E6DCD0");
        var dust = Frozen("#B08A6E");
        for (int i = 0; i < _rings.Length; i++)
        {
            _rings[i] = new Ellipse
            {
                Width = StormW - i * 9,
                Height = 8,
                Stroke = i % 2 == 0 ? light : dust,
                StrokeThickness = 2,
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
        // Huni canavarın beline oturur, sivri ucu yere değer
        Canvas.SetLeft(_storm, _x + W / 2 - StormW / 2);
        Canvas.SetTop(_storm, _y + H - StormH + 8);
    }

    private void HideStorm()
    {
        _storm.Opacity = 0;
        _storm.Visibility = Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- sürükleme

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_state != State.Held && _state != State.Return) _homeX = _x;
        _grab = e.GetPosition(_img);
        _state = State.Held;
        _squashTicks = 0;
        HideStorm();
        _img.CaptureMouse();
        e.Handled = true;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_state != State.Held) return;
        // Panelin (Island) içinde kalsın
        Point io = _island.TranslatePoint(new Point(0, 0), _layer);
        Point m = e.GetPosition(_layer);
        double nx = Math.Clamp(m.X - _grab.X, io.X + 2, Math.Max(io.X + 2, io.X + _island.ActualWidth - W - 2));
        double ny = Math.Clamp(m.Y - _grab.Y, io.Y, Math.Max(io.Y, io.Y + _island.ActualHeight - H - 4));
        if (Math.Abs(nx - _x) > 0.5) _lookRight = nx > _x;
        _x = nx; _y = ny;
        _scale.ScaleX = _scale.ScaleY = 1;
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

    // ---------------------------------------------------------------- çizim

    private ImageSource Frame(bool mouthOpen, string legs, char eye, bool back)
    {
        string key = $"{mouthOpen}{legs}{eye}{back}";
        if (_cache.TryGetValue(key, out var src)) return src;

        var rows = new List<string>(Head);
        rows.AddRange(mouthOpen ? MouthOpen : MouthShut);
        rows.AddRange(Body);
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
                if (!(ch == 'P' && r < 2) && !isLegs) ch = 'B';
                if (r >= 11 && r <= 12 && (c == 8)) ch = 'D';
            }
            else if (ch is '<' or '>')
                ch = eye == 'B' ? 'D' : (ch == eye ? 'K' : 'E'); // bebek bakılan tarafta
            if (!Palette.ContainsKey(ch)) continue;
            if (!groups.TryGetValue(ch, out var g)) groups[ch] = g = new GeometryGroup();
            g.Children.Add(new RectangleGeometry(new Rect(c, r, 1, 1)));
        }

        var dg = new DrawingGroup();
        // Tuval her karede aynı boyda kalsın
        dg.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, Cols, Rows))));
        foreach (var (ch, g) in groups) dg.Children.Add(new GeometryDrawing(Palette[ch], null, g));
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
