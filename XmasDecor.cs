using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace MNotification;

/// <summary>
/// Yılbaşı süsleri: çentiğin kenarına yay gibi sarılmış, kenar boyunca akarak ilerleyen ışık kablosu
/// (önden geçen kısmı parlak, arkaya dolanan kısmı soluk), yanıp sönen yuvarlak ampuller, yağan kar
/// ve sağ üst köşede süslü küçük bir çam ağacı. Island'ın içindeki tıklanamaz bir Canvas'a çizilir.
/// </summary>
public sealed class XmasDecor
{
    private static readonly Color[] BulbColors =
    {
        Color.FromRgb(0xFF, 0x4D, 0x5E), Color.FromRgb(0xFF, 0xD2, 0x3F), Color.FromRgb(0x3D, 0xDC, 0x84),
        Color.FromRgb(0x4D, 0xA8, 0xFF), Color.FromRgb(0xFF, 0x8A, 0x3D), Color.FromRgb(0xC9, 0x7B, 0xFF),
    };
    private static readonly Brush[] BulbBrushes = BulbColors.Select(c => Frozen(new RadialGradientBrush(
        Color.FromRgb((byte)Math.Min(255, c.R + 90), (byte)Math.Min(255, c.G + 90), (byte)Math.Min(255, c.B + 90)), c)
        { GradientOrigin = new Point(0.35, 0.3), Center = new Point(0.4, 0.35), RadiusX = 0.7, RadiusY = 0.7 })).ToArray();
    private static readonly Brush[] GlowBrushes = BulbColors.Select(c => Frozen(new RadialGradientBrush(
        Color.FromArgb(0x99, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B)))).ToArray();
    private static readonly Brush WireFront = Frozen(new SolidColorBrush(Color.FromRgb(0x3E, 0x8E, 0x55)));
    private static readonly Brush WireBack = Frozen(new SolidColorBrush(Color.FromArgb(0x55, 0x2E, 0x6E, 0x40)));
    private static readonly Brush SnowBrush = Frozen(new RadialGradientBrush(
        Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x30, 0xE8, 0xF2, 0xFF)));

    private sealed class Light
    {
        public readonly Ellipse Glow = new(), Bulb = new();
        public double Phase, Speed;
    }

    private sealed class Flake
    {
        public readonly Ellipse E = new() { Fill = SnowBrush, IsHitTestVisible = false };
        public double X, Y, Vy, Sway, Size;
    }

    private readonly Canvas _layer, _outer;
    private readonly Canvas _wrap = new();   // kablo ve ampuller; çentiğin yerine taşınır
    private readonly Border _island;
    private readonly Canvas _tree;
    private readonly Path _back = new() { Stroke = WireBack, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly Path _front = new() { Stroke = WireFront, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly List<Light> _lights = new();
    private readonly List<Flake> _flakes = new();
    private readonly List<(Shape Ball, double Phase)> _balls = new();
    private readonly DispatcherTimer _timer;
    private readonly Random _rnd = new();
    private bool _enabled, _showTree = true;
    private double _t, _phase;
    private Size _lastSize;
    private CornerRadius _lastRadius;
    private bool _lastIsland;

    // Kenarın örnekleri: eşit aralıklı noktalar, teğet ve içe bakan normal
    private Point[] _pts = Array.Empty<Point>();
    private Vector[] _tan = Array.Empty<Vector>(), _nrm = Array.Empty<Vector>();
    private double _ds, _len, _pitch, _band, _bulb;
    private bool _closedPath;

    /// <summary>Çentik "Dynamic Island" biçiminde mi (üst kenar da serbest; kablo dört kenarı dolaşır).</summary>
    public bool Island { get; set; }

    public XmasDecor(Canvas layer, Canvas outer, Canvas santa, Border island)
    {
        _layer = layer;
        _outer = outer;
        _outer.IsHitTestVisible = false;
        _outer.Children.Add(_wrap);
        _island = island;
        _santaLayer = santa;
        // Katmanın arka planı yok: yalnızca ağaç tıklanır, geri kalan tıklamalar alttaki içeriğe geçer
        _layer.IsHitTestVisible = true;
        _tree = BuildTree();
        _tree.Background = Brushes.Transparent;
        _tree.Cursor = System.Windows.Input.Cursors.Hand;
        _tree.ToolTip = Services.Loc.L("Ağacı salla");
        _tree.MouseLeftButtonDown += (_, e) => { e.Handled = true; ShakeTree(); };
        _tree.MouseLeftButtonUp += (_, e) => e.Handled = true;
        BuildSanta();
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
        _timer.Tick += (_, _) => Animate();
        _island.SizeChanged += (_, _) => Relayout();
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            _layer.Visibility = _outer.Visibility = _santaLayer.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            if (value) { _lastSize = default; Relayout(); _timer.Start(); }
            else
            {
                _timer.Stop();
                _flying = false;
                _sleigh.Visibility = Visibility.Collapsed;
                foreach (var p in _pieces) p.Hide();
                foreach (var (e, _) in _sparkles) _santaLayer.Children.Remove(e);
                _sparkles.Clear();
            }
        }
    }

    /// <summary>Ağaç yalnızca kompakt çentikte ve açık panelde görünür (kısa bildirimde içeriğin üstüne binmesin).</summary>
    public bool ShowTree
    {
        get => _showTree;
        set { _showTree = value; _tree.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }
    }

    /// <summary>Kompakt çentikte ağacın kapladığı genişlik (içerik bu kadar sola çekilir).</summary>
    public const double CompactTreeSpace = 16;

    // ================================================================ yerleşim

    public void Relayout()
    {
        if (!_enabled) return;
        double w = _island.ActualWidth, h = _island.ActualHeight;
        if (w < 20 || h < 20) return;
        var cr = _island.CornerRadius;
        if (Math.Abs(w - _lastSize.Width) < 0.5 && Math.Abs(h - _lastSize.Height) < 0.5
            && cr == _lastRadius && Island == _lastIsland) return;
        _lastSize = new Size(w, h); _lastRadius = cr; _lastIsland = Island;

        bool small = h < 45;
        _band = small ? 4 : 5.5;        // kablonun kenarın iki yanına taştığı pay (dışarı / içeri)
        _bulb = small ? 3.6 : 4.8;
        _front.StrokeThickness = small ? 1.1 : 1.4;
        _back.StrokeThickness = small ? 0.8 : 1.0;

        // Kenarı eşit aralıklarla örnekle
        var flat = BorderPath(w, h, cr, 0).GetFlattenedPathGeometry(0.2, ToleranceType.Absolute);
        _len = Length(flat);
        int n = Math.Max(8, (int)(_len / 1.5));
        _ds = _len / n;
        _closedPath = Island;
        _pts = new Point[n + 1]; _tan = new Vector[n + 1]; _nrm = new Vector[n + 1];
        for (int i = 0; i <= n; i++)
        {
            flat.GetPointAtFractionLength(i / (double)n, out Point p, out Point tg);
            var t = new Vector(tg.X, tg.Y);
            if (t.Length > 0) t.Normalize();
            _pts[i] = p; _tan[i] = t; _nrm[i] = new Vector(t.Y, -t.X);
        }
        // Halkada tam sayıda tur olsun ki birleşim yerinde kablo kopmasın
        double pitch = small ? 15 : 21;
        _pitch = _closedPath ? _len / Math.Max(3, Math.Round(_len / pitch)) : pitch;

        int bulbs = (int)Math.Ceiling(_len / _pitch) + 2;
        while (_lights.Count < bulbs)
        {
            int c = _lights.Count % BulbColors.Length;
            var l = new Light { Phase = _rnd.NextDouble() * Math.PI * 2, Speed = 0.6 + _rnd.NextDouble() * 0.9 };
            l.Glow.Fill = GlowBrushes[c]; l.Bulb.Fill = BulbBrushes[c];
            _lights.Add(l);
        }

        int flakes = (int)Math.Clamp(w * h / 2000, 6, 70);
        while (_flakes.Count < flakes) _flakes.Add(NewFlake(w, h, anywhere: true));
        if (_flakes.Count > flakes) _flakes.RemoveRange(flakes, _flakes.Count - flakes);
        foreach (var f in _flakes) { f.X = Math.Min(f.X, w); f.Y = Math.Min(f.Y, h); }

        _layer.Children.Clear();
        foreach (var f in _flakes) _layer.Children.Add(f.E);
        _wrap.Children.Clear();
        _wrap.Children.Add(_back);
        _wrap.Children.Add(_front);
        for (int i = 0; i < bulbs; i++) { _wrap.Children.Add(_lights[i].Glow); _wrap.Children.Add(_lights[i].Bulb); }
        for (int i = bulbs; i < _lights.Count; i++) { _lights[i].Glow.Visibility = _lights[i].Bulb.Visibility = Visibility.Collapsed; }
        _activeLights = bulbs;

        PlaceTree(w, h, cr);
        _layer.Children.Add(_tree);
        foreach (var p in _pieces) _layer.Children.Add(p.Element); // ağaçtan saçılanlar ağacın önünde
        Animate(advance: false);
    }

    private int _activeLights;

    private Flake NewFlake(double w, double h, bool anywhere)
    {
        var f = new Flake { Size = 1.2 + _rnd.NextDouble() * 2.2 };
        f.X = _rnd.NextDouble() * w;
        f.Y = anywhere ? _rnd.NextDouble() * h : -f.Size - _rnd.NextDouble() * 10;
        f.Vy = 0.25 + f.Size * 0.18 + _rnd.NextDouble() * 0.2; // büyük taneler daha hızlı (yakında)
        f.Sway = _rnd.NextDouble() * Math.PI * 2;
        f.E.Width = f.E.Height = f.Size;
        f.E.Opacity = 0.45 + f.Size / 3.4 * 0.5;
        return f;
    }

    /// <summary>Kenar: çentikte sol üstten aşağı, alttan sağa, sağdan yukarı; adada aynı yönde kapalı halka.
    /// Yürüme yönü hep aynı olduğundan iç normal (ty, -tx) olur.</summary>
    private PathGeometry BorderPath(double w, double h, CornerRadius cr, double i)
    {
        double bl = Math.Max(0, Math.Min(cr.BottomLeft - i, h / 2 - i)), br = Math.Max(0, Math.Min(cr.BottomRight - i, h / 2 - i));
        double tl = Math.Max(0, Math.Min(cr.TopLeft - i, h / 2 - i)), tr = Math.Max(0, Math.Min(cr.TopRight - i, h / 2 - i));
        double l = i, t = i, r = w - i, b = h - i;
        var fig = new PathFigure { IsClosed = Island };
        if (Island) fig.StartPoint = new Point(l, t + tl);
        else { fig.StartPoint = new Point(l, 0); tl = tr = 0; }
        fig.Segments.Add(new LineSegment(new Point(l, b - bl), true));
        if (bl > 0) fig.Segments.Add(new ArcSegment(new Point(l + bl, b), new Size(bl, bl), 0, false, SweepDirection.Counterclockwise, true));
        fig.Segments.Add(new LineSegment(new Point(r - br, b), true));
        if (br > 0) fig.Segments.Add(new ArcSegment(new Point(r, b - br), new Size(br, br), 0, false, SweepDirection.Counterclockwise, true));
        if (Island)
        {
            fig.Segments.Add(new LineSegment(new Point(r, t + tr), true));
            if (tr > 0) fig.Segments.Add(new ArcSegment(new Point(r - tr, t), new Size(tr, tr), 0, false, SweepDirection.Counterclockwise, true));
            fig.Segments.Add(new LineSegment(new Point(l + tl, t), true));
            if (tl > 0) fig.Segments.Add(new ArcSegment(new Point(l, t + tl), new Size(tl, tl), 0, false, SweepDirection.Counterclockwise, true));
        }
        else fig.Segments.Add(new LineSegment(new Point(r, 0), true));
        var g = new PathGeometry();
        g.Figures.Add(fig);
        return g;
    }

    private static double Length(PathGeometry flat)
    {
        double len = 0;
        foreach (var fig in flat.Figures)
        {
            Point prev = fig.StartPoint, start = fig.StartPoint;
            foreach (var seg in fig.Segments)
            {
                if (seg is not PolyLineSegment pl) continue;
                foreach (var p in pl.Points) { len += (p - prev).Length; prev = p; }
            }
            if (fig.IsClosed) len += (start - prev).Length;
        }
        return len;
    }

    // ================================================================ sarmal kablo

    /// <summary>Kenar boyunca s uzaklığındaki sarmal noktası; z &gt; 0 ise kablo önden geçiyor.</summary>
    private Point Helix(double s, out double z)
    {
        double th = 2 * Math.PI * s / _pitch + _phase;
        z = Math.Cos(th);
        if (_closedPath) { s %= _len; if (s < 0) s += _len; }
        double fi = Math.Clamp(s / _ds, 0, _pts.Length - 1);
        int i = Math.Min((int)fi, _pts.Length - 2);
        double u = fi - i;
        Point p = _pts[i] + (_pts[i + 1] - _pts[i]) * u;
        Vector t = _tan[i], nr = _nrm[i];
        // Enine: önden geçerken kenarın dışından (-band) içine (+band) çapraz iner, arkadan geri döner
        return p + nr * (_band * Math.Sin(th));
    }

    private void Animate(bool advance = true)
    {
        if (!_enabled || _pts.Length < 2) return;
        if (advance) { _t += 0.04; _phase -= 0.09; } // kablo kenar boyunca akar

        // Kablo katmanı çentiği izlesin (gizlenip kayarken de)
        try
        {
            Point o = _island.TranslatePoint(new Point(0, 0), _outer);
            Canvas.SetLeft(_wrap, o.X); Canvas.SetTop(_wrap, o.Y);
        }
        catch (InvalidOperationException) { }

        // Kabloyu ön ve arka parçalara ayırarak çiz
        var front = new StreamGeometry();
        var back = new StreamGeometry();
        using (var fc = front.Open())
        using (var bc = back.Open())
        {
            double step = 1.2;
            int count = (int)Math.Ceiling(_len / step);
            bool? wasFront = null;
            Point prev = default;
            for (int k = 0; k <= count; k++)
            {
                double s = Math.Min(_len, k * step);
                Point p = Helix(s, out double z);
                bool isFront = z >= 0;
                if (!isFront && Math.Sin(2 * Math.PI * s / _pitch + _phase) > 0.1)
                {
                    // Arkadan dönen kablonun içeride kalan kısmı çentiğin arkasında: çizilmez
                    wasFront = null;
                    prev = p;
                    continue;
                }
                if (wasFront != isFront)
                {
                    // Yeni parça: önceki noktadan başlasın ki kablo kesintisiz görünsün
                    var ctx = isFront ? fc : bc;
                    ctx.BeginFigure(wasFront == null ? p : prev, false, false);
                    ctx.LineTo(p, true, true);
                }
                else (isFront ? fc : bc).LineTo(p, true, true);
                wasFront = isFront;
                prev = p;
            }
        }
        front.Freeze(); back.Freeze();
        _front.Data = front; _back.Data = back;

        // Ampuller sarmalın önden geçen tepesinde (θ = 0) durur, kabloyla birlikte akar
        double k0 = Math.Ceiling(_phase / (2 * Math.PI) - 1);
        for (int i = 0; i < _activeLights; i++)
        {
            var l = _lights[i];
            double s = ((k0 + i) * 2 * Math.PI - _phase) / (2 * Math.PI) * _pitch;
            // Halkada s ve s + uzunluk aynı yer: yalnızca (0, uzunluk] aralığındakiler çizilir
            if (!_closedPath && (s < -_bulb || s > _len + _bulb) || _closedPath && (s <= 0 || s > _len))
            {
                l.Glow.Visibility = l.Bulb.Visibility = Visibility.Collapsed;
                continue;
            }
            l.Glow.Visibility = l.Bulb.Visibility = Visibility.Visible;
            Point p = Helix(s, out _);
            double v = 0.5 + 0.5 * Math.Sin(_t * l.Speed * 5 + l.Phase);
            double b = _bulb, gs = b * 3.6;
            l.Bulb.Width = l.Bulb.Height = b;
            l.Glow.Width = l.Glow.Height = gs;
            Canvas.SetLeft(l.Bulb, p.X - b / 2); Canvas.SetTop(l.Bulb, p.Y - b / 2);
            Canvas.SetLeft(l.Glow, p.X - gs / 2); Canvas.SetTop(l.Glow, p.Y - gs / 2);
            l.Bulb.Opacity = 0.6 + 0.4 * v;
            l.Glow.Opacity = 0.15 + 0.85 * v * v;
        }

        // Kar
        double w = _lastSize.Width, h = _lastSize.Height;
        for (int i = 0; i < _flakes.Count; i++)
        {
            var f = _flakes[i];
            if (advance)
            {
                f.Y += f.Vy;
                f.X += Math.Sin(_t * 1.6 + f.Sway) * 0.25;
                if (f.Y > h + f.Size)
                {
                    var nf = NewFlake(w, h, anywhere: false);
                    f.X = nf.X; f.Y = nf.Y; f.Vy = nf.Vy; f.Sway = nf.Sway;
                }
                if (f.X < -f.Size) f.X = w; else if (f.X > w + f.Size) f.X = 0;
            }
            Canvas.SetLeft(f.E, f.X - f.Size / 2);
            Canvas.SetTop(f.E, f.Y - f.Size / 2);
        }

        foreach (var (ball, phase) in _balls)
            ball.Opacity = phase == 0 ? 0.8 + 0.2 * Math.Sin(_t * 6) : 0.6 + 0.4 * (0.5 + 0.5 * Math.Sin(_t * 5 + phase));

        if (advance)
        {
            StepSanta(w, h);
            StepPieces(h);
            if (_treeShake > 0)
            {
                _treeShake--;
                _treeRot.Angle = 9 * (_treeShake / 14.0) * Math.Sin(_treeShake * 1.4);
            }
        }
    }

    // ================================================================ Noel Baba kızağı

    private readonly Canvas _santaLayer;
    private readonly Image _sleigh = new() { Stretch = Stretch.Fill, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly ScaleTransform _sleighFlip = new(1, 1);
    private ImageSource[] _sleighFrames = Array.Empty<ImageSource>();
    private readonly List<(Ellipse E, double Life)> _sparkles = new();
    private bool _flying;
    private double _syTarget;
    private double _sx, _sy, _sdir, _sphase;
    private int _sframe;
    private const double SleighPx = 2;

    // Sola uçan kızak: iki ren geyiği (biri burnu kırmızı), dizginler, Noel Baba ve hediye çuvalı
    private static readonly string[] Deer =
    {
        "A..A......",
        ".AA.......",
        ".BB.......",
        "NBEB......",
        "..BBBBBBBB",
        "..BBBBBBBB",
        "...bbbbbB.",
    };
    private static readonly string[][] DeerLegs =
    {
        new[] { "...B.B.B.B", "...B.B.B.B" },
        new[] { "..B..BB..B", ".B...B...B" },
    };
    private static readonly string[] Sleigh =
    {
        "........WRR......",
        "........RRRR.....",
        "........WWWW.GGG.",
        "........FEFF.GGGG",
        "........WWWW.GGGG",
        "C......RRWWRRGGGG",
        "CC.....CCCCCCCCCC",
        ".CCCCCCCCCCCCCCCC",
        "..CCCCCCCCCCCCCC.",
        "..Y.........Y....",
        "YYYYYYYYYYYYYYYY.",
    };
    private static readonly Dictionary<char, Brush> SantaPalette = new()
    {
        ['A'] = Frozen(new SolidColorBrush(Color.FromRgb(0xD8, 0xB0, 0x70))),
        ['B'] = Frozen(new SolidColorBrush(Color.FromRgb(0x8B, 0x5A, 0x2B))),
        ['b'] = Frozen(new SolidColorBrush(Color.FromRgb(0xC0, 0x92, 0x60))),
        ['N'] = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x3B))),
        ['E'] = Frozen(new SolidColorBrush(Color.FromRgb(0x11, 0x11, 0x11))),
        ['L'] = Frozen(new SolidColorBrush(Color.FromRgb(0x6A, 0x42, 0x20))),
        ['R'] = Frozen(new SolidColorBrush(Color.FromRgb(0xD7, 0x26, 0x3D))),
        ['W'] = Frozen(new SolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF4))),
        ['F'] = Frozen(new SolidColorBrush(Color.FromRgb(0xF2, 0xC6, 0xA0))),
        ['G'] = Frozen(new SolidColorBrush(Color.FromRgb(0x9A, 0x70, 0x40))),
        ['C'] = Frozen(new SolidColorBrush(Color.FromRgb(0xC0, 0x18, 0x2E))),
        ['Y'] = Frozen(new SolidColorBrush(Color.FromRgb(0xE8, 0xC0, 0x40))),
    };
    private const int SleighCols = 43, SleighRows = 11;

    private void BuildSanta()
    {
        RenderOptions.SetEdgeMode(_sleigh, EdgeMode.Aliased);
        RenderOptions.SetBitmapScalingMode(_sleigh, BitmapScalingMode.NearestNeighbor);
        _sleigh.Width = SleighCols * SleighPx;
        _sleigh.Height = SleighRows * SleighPx;
        _sleigh.RenderTransformOrigin = new Point(0.5, 0.5);
        _sleigh.RenderTransform = _sleighFlip;
        _sleighFrames = new[] { SleighFrame(0), SleighFrame(1) };
        _santaLayer.Children.Add(_sleigh);
    }

    private static ImageSource SleighFrame(int legs)
    {
        var grid = new char[SleighRows, SleighCols];
        for (int r = 0; r < SleighRows; r++) for (int c = 0; c < SleighCols; c++) grid[r, c] = '.';
        void Stamp(string[] rows, int top, int left)
        {
            for (int r = 0; r < rows.Length; r++)
                for (int c = 0; c < rows[r].Length; c++)
                    if (rows[r][c] != '.') grid[top + r, left + c] = rows[r][c];
        }
        // Öndeki geyik bir kare ileride: koşarken bacakları ters adım atar
        Stamp(Deer, 2, 0); Stamp(DeerLegs[legs], 9, 0);
        Stamp(Deer, 2, 12); Stamp(DeerLegs[1 - legs], 9, 12);
        for (int c = 10; c <= 11; c++) grid[6, c] = 'L';     // dizginler
        for (int c = 22; c <= 25; c++) grid[6, c] = 'L';
        Stamp(Sleigh, 0, 26);

        var g = new DrawingGroup();
        for (int r = 0; r < SleighRows; r++)
            for (int c = 0; c < SleighCols; c++)
                if (grid[r, c] != '.')
                    g.Children.Add(new GeometryDrawing(SantaPalette[grid[r, c]], null, new RectangleGeometry(new Rect(c, r, 1, 1))));
        g.Freeze();
        var img = new DrawingImage(g);
        img.Freeze();
        return img;
    }

    /// <summary>
    /// Panel açıkken kızak karların önünde sürekli dolaşır: kenara gelince döner, her dönüşte başka bir yüksekliğe
    /// süzülür; arkasında yıldız tozu bırakır.
    /// </summary>
    private void StepSanta(double w, double h)
    {
        bool room = h >= 100; // yalnızca açık panelde (kompakt çentik çok dar)
        if (!room)
        {
            if (_flying) { _flying = false; _sleigh.Visibility = Visibility.Collapsed; }
            foreach (var (e, _) in _sparkles) _santaLayer.Children.Remove(e);
            _sparkles.Clear();
            return;
        }

        double sw = _sleigh.Width, sh = _sleigh.Height;
        double maxY = Math.Max(6, h - sh - 10);
        if (!_flying)
        {
            // Panel açılınca hemen, rastgele bir yerden uçmaya başlar
            _flying = true;
            _sdir = _rnd.Next(2) == 0 ? -1 : 1;
            _sx = 8 + _rnd.NextDouble() * Math.Max(0, w - sw - 16);
            _sy = _syTarget = 6 + _rnd.NextDouble() * (maxY - 6);
            _sphase = _rnd.NextDouble() * Math.PI * 2;
            _sleighFlip.ScaleX = _sdir < 0 ? 1 : -1;            // görüntü sola bakıyor: sağa giderken aynala
            _sleigh.Visibility = Visibility.Visible;
        }

        _sx += _sdir * 1.8;
        // Kenara gelince geri döner ve başka bir yüksekliğe süzülür
        if (_sdir < 0 && _sx <= 6 || _sdir > 0 && _sx + sw >= w - 6)
        {
            _sdir = -_sdir;
            _sleighFlip.ScaleX = _sdir < 0 ? 1 : -1;
            _syTarget = 6 + _rnd.NextDouble() * (maxY - 6);
        }
        _sx = Math.Clamp(_sx, 6, Math.Max(6, w - sw - 6));
        _sy += (_syTarget - _sy) * 0.02;
        double y = Math.Clamp(_sy + Math.Sin(_t * 2.2 + _sphase) * 4, 2, Math.Max(2, h - sh - 4));
        if (_tickCount++ % 4 == 0) { _sframe ^= 1; _sleigh.Source = _sleighFrames[_sframe]; }
        Canvas.SetLeft(_sleigh, _sx);
        Canvas.SetTop(_sleigh, y);

        DropFromSleigh(y);

        // Kızağın arkasından dökülen yıldız tozu
        if (_tickCount % 2 == 0)
        {
            var e = new Ellipse
            {
                Width = 2, Height = 2, IsHitTestVisible = false,
                Fill = _rnd.Next(3) == 0 ? BulbBrushes[1] : SnowBrush,
            };
            double tailX = _sdir < 0 ? _sx + _sleigh.Width - 4 : _sx + 4;
            Canvas.SetLeft(e, tailX + (_rnd.NextDouble() - 0.5) * 4);
            Canvas.SetTop(e, y + _sleigh.Height - 4 + (_rnd.NextDouble() - 0.5) * 6);
            _santaLayer.Children.Add(e);
            _sparkles.Add((e, 1));
        }
        for (int i = _sparkles.Count - 1; i >= 0; i--)
        {
            var (e, life) = _sparkles[i];
            life -= 0.04;
            if (life <= 0) { _santaLayer.Children.Remove(e); _sparkles.RemoveAt(i); continue; }
            e.Opacity = life * 0.8;
            Canvas.SetTop(e, Canvas.GetTop(e) + 0.4);
            _sparkles[i] = (e, life);
        }
    }

    private int _tickCount;

    // ================================================================ ağacı sallayınca: kar ve hediye paketleri

    private readonly RotateTransform _treeRot = new();
    private int _treeShake;

    private sealed class Piece
    {
        public FrameworkElement Element = null!;
        public RotateTransform Rot = new();
        public double X, Y, Vx, Vy, Spin, Size, Fade;
        public bool Gift, Live, Landed;
        public void Hide() { Live = false; Element.Visibility = Visibility.Collapsed; }
    }
    private readonly List<Piece> _pieces = new();
    private const int MaxGifts = 14, MaxSnowBits = 45;

    private static readonly (Color Box, Color Ribbon)[] GiftColors =
    {
        (Color.FromRgb(0xE0, 0x30, 0x48), Color.FromRgb(0xFF, 0xD2, 0x3F)),
        (Color.FromRgb(0x2E, 0x9E, 0x5B), Color.FromRgb(0xF4, 0xF4, 0xF4)),
        (Color.FromRgb(0x3D, 0x7D, 0xFF), Color.FromRgb(0xFF, 0x8A, 0xB8)),
        (Color.FromRgb(0xFF, 0xD2, 0x3F), Color.FromRgb(0xE0, 0x30, 0x48)),
        (Color.FromRgb(0xA4, 0x5B, 0xFF), Color.FromRgb(0x7F, 0xE8, 0xC8)),
    };

    private Piece NewGift(int i)
    {
        var (box, ribbon) = GiftColors[i % GiftColors.Length];
        var boxB = Frozen(new SolidColorBrush(box));
        var ribB = Frozen(new SolidColorBrush(ribbon));
        var c = new Canvas { Width = 8, Height = 8, IsHitTestVisible = false };
        c.Children.Add(new Rectangle { Width = 8, Height = 6, Fill = boxB, Margin = new Thickness(0, 2, 0, 0) });
        c.Children.Add(new Rectangle { Width = 2, Height = 6, Fill = ribB, Margin = new Thickness(3, 2, 0, 0) });
        c.Children.Add(new Rectangle { Width = 8, Height = 1.5, Fill = ribB, Margin = new Thickness(0, 4.2, 0, 0) });
        c.Children.Add(new Ellipse { Width = 3, Height = 2.4, Fill = ribB, Margin = new Thickness(1.2, 0, 0, 0) }); // fiyonk
        c.Children.Add(new Ellipse { Width = 3, Height = 2.4, Fill = ribB, Margin = new Thickness(3.8, 0, 0, 0) });
        var p = new Piece { Element = c, Gift = true, Size = 8 };
        c.RenderTransformOrigin = new Point(0.5, 0.5);
        c.RenderTransform = p.Rot;
        c.Visibility = Visibility.Collapsed;
        return p;
    }

    private Piece NewSnowBit()
    {
        var e = new Ellipse { Fill = SnowBrush, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        return new Piece { Element = e };
    }

    /// <summary>Ağaçtan ve kızaktan dökülen hediye / kar parçalarının havuzu (ilk gerektiğinde bir kez oluşturulur).</summary>
    private void EnsurePieces()
    {
        if (_pieces.Count > 0) return;
        for (int i = 0; i < MaxGifts; i++) _pieces.Add(NewGift(i));
        for (int i = 0; i < MaxSnowBits; i++) _pieces.Add(NewSnowBit());
        foreach (var p in _pieces) _layer.Children.Add(p.Element);
    }

    /// <summary>Kızağın çuvalından arkasına kar ve arada bir hediye paketi düşer.</summary>
    private void DropFromSleigh(double y)
    {
        EnsurePieces();
        double sw = _sleigh.Width;
        // Çuval kızağın arka ucunda (sola giderken sağda, sağa giderken solda)
        double sackX = _sdir < 0 ? _sx + sw - 7 : _sx + 7;
        double sackY = y + 8;

        if (_tickCount % 5 == 0 && _pieces.FirstOrDefault(p => !p.Gift && !p.Live) is { } s)
        {
            s.Size = 1.5 + _rnd.NextDouble() * 1.8;
            ((Ellipse)s.Element).Width = ((Ellipse)s.Element).Height = s.Size;
            s.X = sackX + (_rnd.NextDouble() - 0.5) * 6;
            s.Y = sackY + _rnd.NextDouble() * 4;
            s.Vx = -_sdir * (0.2 + _rnd.NextDouble() * 0.5);   // kızağın gittiği yönün tersine savrulur
            s.Vy = _rnd.NextDouble() * 0.4;
            Launch(s);
        }
        if (--_giftWait <= 0 && _pieces.FirstOrDefault(p => p.Gift && !p.Live) is { } g)
        {
            g.X = sackX;
            g.Y = sackY;
            g.Vx = -_sdir * (0.3 + _rnd.NextDouble() * 0.6);
            g.Vy = -(0.3 + _rnd.NextDouble() * 0.8);           // çuvaldan hafifçe zıplayıp düşer
            g.Spin = (_rnd.NextDouble() - 0.5) * 16;
            g.Rot.Angle = _rnd.Next(360);
            Launch(g);
            _giftWait = 35 + _rnd.Next(55);                    // 1,5–3,5 sn'de bir paket
        }
    }

    private int _giftWait = 20;

    /// <summary>Ağaç sallanır; dallarından kar savrulur ve hediye paketleri düşer.</summary>
    private void ShakeTree()
    {
        if (!_enabled) return;
        EnsurePieces();
        _treeShake = 14;

        double s = _tree.RenderTransform is TransformGroup tg && tg.Children[0] is ScaleTransform st ? st.ScaleX : 1;
        double tx = Canvas.GetLeft(_tree), ty = Canvas.GetTop(_tree);
        double tw = TreeW * s, th = TreeH * s;
        bool small = _lastSize.Height < 45;

        int gifts = small ? 2 + _rnd.Next(2) : 3 + _rnd.Next(3);
        int snow = small ? 10 : 18;
        foreach (var p in _pieces.Where(p => p.Gift && !p.Live).Take(gifts))
        {
            p.X = tx + tw / 2 + (_rnd.NextDouble() - 0.5) * tw;
            p.Y = ty + th * (0.3 + _rnd.NextDouble() * 0.4);
            p.Vx = -(0.6 + _rnd.NextDouble() * 2.2);            // ağaç sağda: paketler panelin içine doğru savrulur
            p.Vy = -(1.2 + _rnd.NextDouble() * 1.8);
            p.Spin = (_rnd.NextDouble() - 0.5) * 24;
            p.Rot.Angle = _rnd.Next(360);
            Launch(p);
        }
        foreach (var p in _pieces.Where(p => !p.Gift && !p.Live).Take(snow))
        {
            p.Size = 1.5 + _rnd.NextDouble() * 2;
            ((Ellipse)p.Element).Width = ((Ellipse)p.Element).Height = p.Size;
            p.X = tx + _rnd.NextDouble() * tw;
            p.Y = ty + _rnd.NextDouble() * th * 0.8;
            p.Vx = (_rnd.NextDouble() - 0.7) * 2.4;
            p.Vy = -(0.4 + _rnd.NextDouble() * 1.6);
            Launch(p);
        }
    }

    private static void Launch(Piece p)
    {
        p.Live = true; p.Landed = false; p.Fade = 1;
        p.Element.Opacity = 1;
        p.Element.Visibility = Visibility.Visible;
    }

    private void StepPieces(double h)
    {
        foreach (var p in _pieces)
        {
            if (!p.Live) continue;
            if (!p.Landed)
            {
                p.Vy += p.Gift ? 0.22 : 0.07;
                if (!p.Gift) { p.Vx *= 0.97; p.X += Math.Sin(_t * 3 + p.Y) * 0.2; p.Vy = Math.Min(p.Vy, 1.2); }
                p.X += p.Vx; p.Y += p.Vy;
                p.Rot.Angle += p.Spin;
                if (p.Y >= h - p.Size - 2)
                {
                    p.Y = h - p.Size - 2;
                    if (p.Gift && p.Vy > 1.5) { p.Vy = -p.Vy * 0.35; p.Vx *= 0.6; p.Spin *= 0.5; } // bir kez sekip oturur
                    else { p.Landed = true; p.Rot.Angle = Math.Round(p.Rot.Angle / 90) * 90; }
                }
            }
            else
            {
                p.Fade -= p.Gift ? 0.012 : 0.03;                  // paketler biraz durup kaybolur, kar hemen erir
                p.Element.Opacity = Math.Clamp(p.Fade * 1.5, 0, 1);
                if (p.Fade <= 0) { p.Hide(); continue; }
            }
            Canvas.SetLeft(p.Element, p.X - p.Size / 2);
            Canvas.SetTop(p.Element, p.Y);
        }
    }

    // ================================================================ ağaç

    private const double TreeW = 18, TreeH = 23;

    private Canvas BuildTree()
    {
        var c = new Canvas { Width = TreeW, Height = TreeH };
        var dark = Frozen(new SolidColorBrush(Color.FromRgb(0x1E, 0x7A, 0x45)));
        var mid = Frozen(new SolidColorBrush(Color.FromRgb(0x2E, 0x9E, 0x5B)));
        var light = Frozen(new SolidColorBrush(Color.FromRgb(0x3F, 0xBF, 0x6E)));

        var trunk = new Rectangle { Width = 3.2, Height = 3.5, Fill = Frozen(new SolidColorBrush(Color.FromRgb(0x7A, 0x4A, 0x26))) };
        Canvas.SetLeft(trunk, TreeW / 2 - 1.6); Canvas.SetTop(trunk, TreeH - 3.6);
        c.Children.Add(trunk);

        c.Children.Add(Tri(TreeW / 2, 10.5, TreeW, 9.5, dark));
        c.Children.Add(Tri(TreeW / 2, 6, 14, 8.5, mid));
        c.Children.Add(Tri(TreeW / 2, 2.6, 9.5, 7, light));

        c.Children.Add(new Polyline
        {
            Stroke = Frozen(new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xE0, 0x8A))), StrokeThickness = 0.8,
            Points = new PointCollection { new(5.2, 9.5), new(12.6, 12), new(3.6, 15.6), new(15, 18.6) },
        });

        (double X, double Y, int C)[] balls = { (8, 8.2, 0), (11.4, 9.6, 3), (6, 12.8, 1), (11, 14.6, 2), (4, 18.2, 4), (9.4, 18.5, 0), (14.6, 17.6, 5) };
        foreach (var (x, y, ci) in balls)
        {
            var e = new Ellipse { Width = 2.4, Height = 2.4, Fill = BulbBrushes[ci] };
            Canvas.SetLeft(e, x - 1.2); Canvas.SetTop(e, y - 1.2);
            c.Children.Add(e);
            _balls.Add((e, 0.1 + _rnd.NextDouble() * Math.PI * 2));
        }

        var star = new Polygon { Fill = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xD2, 0x3F))) };
        var sp = new PointCollection();
        for (int i = 0; i < 10; i++)
        {
            double a = -Math.PI / 2 + i * Math.PI / 5, rad = i % 2 == 0 ? 3.1 : 1.3;
            sp.Add(new Point(TreeW / 2 + rad * Math.Cos(a), 2.6 + rad * Math.Sin(a)));
        }
        star.Points = sp;
        c.Children.Add(star);
        _balls.Add((star, 0));
        return c;
    }

    private static Polygon Tri(double cx, double top, double width, double height, Brush fill) => new()
    {
        Fill = fill,
        Points = new PointCollection { new(cx, top), new(cx + width / 2, top + height), new(cx - width / 2, top + height) },
    };

    private void PlaceTree(double w, double h, CornerRadius cr)
    {
        bool small = h < 45;
        double s = small ? Math.Min(1, (h - 7) / TreeH) : 1.15;
        _treeRot.CenterX = TreeW / 2 * s; _treeRot.CenterY = TreeH * s; // gövdesinden sallanır (ölçekten sonra)
        _tree.RenderTransform = new TransformGroup { Children = { new ScaleTransform(s, s), _treeRot } };
        double tw = TreeW * s, th = TreeH * s;
        double x, y;
        if (small)
        {
            double edge = Island ? h / 2 - 3 : Math.Max(9, cr.BottomRight * 0.45);
            x = w - edge - tw;
            y = (h - th) / 2 - (Island ? 0 : 1.5);
        }
        else
        {
            double edge = Island ? Math.Max(18, cr.TopRight * 0.7) : 16;
            x = w - edge - tw;
            y = Island ? 9 : 5;
        }
        Canvas.SetLeft(_tree, x);
        Canvas.SetTop(_tree, y);
    }

    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }
}
