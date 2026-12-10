using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MNotification;

/// <summary>
/// Açık paneldeki sekme şeridinin üstünde gezinen piksel Tazmanya canavarı.
/// Fareyle tutulup panel içinde sürüklenebilir; bırakılınca zıplayarak eski yerine döner.
/// </summary>
public sealed class DevilPet
{
    private const double Px = 1.5;          // bir pikselin ekrandaki boyu
    private const int Cols = 13, Rows = 11;
    private const double W = Cols * Px, H = Rows * Px;
    private const double FootOverlap = 3;   // ayakların şeridin içine girdiği pay

    private static readonly Dictionary<char, Brush> Palette = new()
    {
        ['B'] = Frozen("#6B4A3E"), // gövde
        ['D'] = Frozen("#2E211D"), // koyu (ayak, kapalı göz / ağız)
        ['W'] = Frozen("#F4EFE6"), // göğüsteki beyaz bant
        ['P'] = Frozen("#F28B9B"), // pembe kulaklar
        ['E'] = Frozen("#FFFFFF"), // göz akı
        ['K'] = Frozen("#111111"), // göz bebeği
        ['R'] = Frozen("#C2384A"), // ağız içi
        ['T'] = Frozen("#FFFFFF"), // dişler
    };

    // L / R: gözün sol ve sağ yarısı (bakış yönüne göre göz akı ya da bebek olur)
    private static readonly string[] Head =
    {
        ".PP.......PP.",
        ".PBBBBBBBBBP.",
        ".BBBBBBBBBBB.",
        ".BBLRBBBLRBB.",
        ".BBBBBBBBBBB.",
    };
    private static readonly string[] MouthOpen = { ".BBTRTRTRTBB.", ".BBRRRRRRRBB." };
    private static readonly string[] MouthShut = { ".BBBDDDDDBBB.", ".BBBBBBBBBBB." };
    private static readonly string[] Body = { "BBWWWWWWWWWBB", "B.BBBBBBBBB.B", "..BBBBBBBBB.." };
    private static readonly string LegsA = "..DD.....DD..";
    private static readonly string LegsB = "...DD...DD...";
    private static readonly string LegsKick = "..D.D...D.D..";

    private enum State { Idle, Walk, Held, Return, Dance, Excite }

    private readonly Canvas _layer;
    private readonly FrameworkElement _perch;
    private readonly Border _island;
    private readonly Image _img = new() { Width = W, Height = H, Stretch = Stretch.Fill, Cursor = Cursors.Hand };
    private readonly ScaleTransform _squash = new(1, 1, W / 2, H);
    private readonly DispatcherTimer _timer;
    private readonly Random _rnd = new();
    private readonly Dictionary<string, ImageSource> _cache = new();

    private State _state = State.Idle;
    private double _x = double.NaN, _y, _targetX, _homeX;
    private int _tick, _wait = 30, _blink, _squashTicks;
    private bool _lookRight = true;
    private Point _grab;
    private double _fromX, _fromY;
    private int _flight;
    private const int FlightTicks = 16;
    private int _excite;                    // heyecan zıplamasının kalan kare sayısı
    private bool _pendingExcite;            // panel kapalıyken gelen bildirim: açılınca zıplar
    private const int ExciteTicks = 30;     // iki zıplama
    private bool _enabled = true;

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
        _img.RenderTransform = _squash;
        _layer.Children.Add(_img);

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
        minX = Math.Max(p.X + 8, corner);
        maxX = Math.Max(minX, p.X + _perch.ActualWidth - 8 - W);
        perchY = p.Y + FootOverlap - H;
        return true;
    }

    // ---------------------------------------------------------------- döngü

    private void Step()
    {
        _tick++;
        if (!TryBounds(out double minX, out double maxX, out double perchY)) return;
        if (double.IsNaN(_x)) { _x = _targetX = _homeX = minX + (maxX - minX) * _rnd.NextDouble(); _y = perchY; }

        bool walkFrame = false, mouthOpen = false, kick = false;
        if (Dancing && _state is State.Idle or State.Walk) { _state = State.Dance; _x = Math.Clamp(_x, minX, maxX); }
        switch (_state)
        {
            case State.Dance:
                if (!Dancing) { _y = perchY; Land(_x); break; }
                // ~115 BPM: her 8 karede bir zıplar, iki vuruşta bir yön değiştirir
                int beat = _tick % 8;
                _y = perchY - 3.5 * Math.Sin(Math.PI * beat / 8);
                if (beat == 0) _squashTicks = 3;
                _lookRight = _tick / 16 % 2 == 0;
                walkFrame = _tick / 4 % 2 == 1;
                mouthOpen = _tick / 8 % 4 == 0;
                _homeX = _x;
                break;

            case State.Excite:
                // Ağzı açık, ayakları çırparak iki yüksek zıplama
                double ph = (ExciteTicks - _excite) / (ExciteTicks / 2.0); // 0..2
                _y = perchY - 9 * Math.Abs(Math.Sin(Math.PI * ph));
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
                    if (Math.Abs(_targetX - _x) < 12) { _wait = 20; break; }
                    _lookRight = _targetX > _x;
                    _state = State.Walk;
                }
                else if (_wait % 47 == 0 && _rnd.Next(3) == 0) _lookRight = !_lookRight; // etrafa bakınır
                mouthOpen = _wait % 90 < 12; // arada bir esner
                break;

            case State.Walk:
                _y = perchY;
                double dir = Math.Sign(_targetX - _x);
                _x += dir * 0.9;
                walkFrame = _tick / 5 % 2 == 1;
                if (walkFrame) _y -= 0.75; // adım atarken hafif sekme
                if (Math.Abs(_targetX - _x) <= 0.9 || _x < minX || _x > maxX)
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
                _flight++;
                double t = Math.Min(1, _flight / (double)FlightTicks);
                double e = 1 - Math.Pow(1 - t, 2);
                double tx = Math.Clamp(_homeX, minX, maxX);
                _x = _fromX + (tx - _fromX) * e;
                _y = _fromY + (perchY - _fromY) * e - 14 * Math.Sin(Math.PI * t);
                mouthOpen = true;
                kick = true;
                if (t >= 1) { Land(tx); _y = perchY; _squashTicks = 6; }
                break;
        }

        if (_blink > 0) _blink--;
        else if (_rnd.Next(110) == 0) _blink = 4;

        // İnişte basılıp toparlanma
        if (_squashTicks > 0)
        {
            _squashTicks--;
            double k = _squashTicks / 6.0;
            _squash.ScaleY = 1 - 0.25 * k;
            _squash.ScaleX = 1 + 0.15 * k;
        }
        else { _squash.ScaleX = _squash.ScaleY = 1; }

        string legs = kick ? LegsKick : walkFrame ? LegsB : LegsA;
        _img.Source = Frame(mouthOpen, legs, _blink > 0 ? 'B' : _lookRight ? 'R' : 'L');
        Canvas.SetLeft(_img, _x);
        Canvas.SetTop(_img, _y);
    }

    private void Land(double x)
    {
        _x = x;
        _state = State.Idle;
        _wait = 30 + _rnd.Next(60);
    }

    private void StartReturn()
    {
        _state = State.Return;
        _fromX = _x; _fromY = _y; _flight = 0;
        _lookRight = _homeX > _x;
    }

    // ---------------------------------------------------------------- sürükleme

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_state != State.Held && _state != State.Return) _homeX = _x;
        _grab = e.GetPosition(_img);
        _state = State.Held;
        _squashTicks = 0;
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

    private ImageSource Frame(bool mouthOpen, string legs, char eye)
    {
        string key = $"{mouthOpen}{legs}{eye}";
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
            if (ch is 'L' or 'R')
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

    private static Brush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
