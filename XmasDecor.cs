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
        public readonly Ellipse E = new() { Fill = SnowBrush };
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

    public XmasDecor(Canvas layer, Canvas outer, Border island)
    {
        _layer = layer;
        _outer = outer;
        _outer.IsHitTestVisible = false;
        _outer.Children.Add(_wrap);
        _island = island;
        _layer.IsHitTestVisible = false;
        _tree = BuildTree();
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
            _layer.Visibility = _outer.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            if (value) { _lastSize = default; Relayout(); _timer.Start(); }
            else _timer.Stop();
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
        _tree.RenderTransform = new ScaleTransform(s, s);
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
