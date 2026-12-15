using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MNotification.Services;
using static MNotification.Services.Loc;

namespace MNotification;

/// <summary>
/// Oyun sekmesindeki küçük piksel platform oyunu: tilki kahraman, 3 bölüm. Ekran 240×80 piksellik bir
/// bit eşleme olarak her karede yeniden çizilir ve 2 kat büyütülerek gösterilir. Yalnızca sekme açıkken
/// çalışır (<see cref="Active"/>). Yılbaşı açıkken (<see cref="Snowy"/>) bölümler karlı olur.
/// Çentik penceresi odak almadığından oyun sürerken tuşlar <see cref="GameKeyHook"/> ile yakalanır; başka bir
/// pencere öne gelince oyun duraklar ve kanca kaldırılır.
/// </summary>
public sealed class PixelGame
{
    private const int W = 240, H = 80, T = 8, Rows = 10, PW = 8, PH = 12;
    private const double Dt = 1.0 / 60;

    private enum State { Title, Playing, Paused, Dying, Clear, GameOver, Won }

    private sealed record Theme(int SkyTop, int SkyBottom, int SnowSkyTop, int SnowSkyBottom,
        int HillFar, int HillNear, int Grass, int GrassDark, int Dirt, int DirtDark, bool Night, bool Stone, int Flag);

    private sealed class Mob
    {
        public double X, Y, Vx, Vy;
        public bool Hopper, OnGround, Awake, Dead, Flipped;
        public int Timer;
    }

    private sealed class Bit
    {
        public double X, Y, Vx, Vy;
        public int Color, Life;
        public bool Coin;
    }

    private sealed class Flake
    {
        public double X, Y, Vy, Phase;
        public bool Big;
    }

    // ================================================================ bölümler
    // Her parça 10 satırdır; parçalar yan yana eklenir.
    // # zemin  = tuğla  ? yıldız kutusu  X taş  ^ diken  o altın  g böcek  h zıpzıp  @ başlangıç  F bayrak

    private static readonly string[][][] Levels =
    {
        new[]
        {
            new[]
            {
                "................",
                "................",
                "................",
                "................",
                "......?.=?=.....",
                "................",
                "............ooo.",
                ".@..........g...",
                "################",
                "################",
            },
            new[]
            {
                "..............",
                "..............",
                "..............",
                "..............",
                "..............",
                "..........X...",
                "....o.o..XX...",
                "........XXX.g.",
                "####..########",
                "####..########",
            },
            new[]
            {
                "..................",
                "..................",
                "..........ooo.....",
                "..........=?==....",
                "..................",
                "......?...........",
                "..................",
                "........g...g.....",
                "##################",
                "##################",
            },
            new[]
            {
                "................",
                "................",
                "................",
                "................",
                "......ooo.......",
                ".....=====......",
                "................",
                "................",
                "###.........####",
                "###.........####",
            },
            new[]
            {
                "....................",
                "....................",
                "....................",
                "....................",
                "........=?=?=.......",
                "....................",
                "....................",
                "...g.......g...g....",
                "####################",
                "####################",
            },
            new[]
            {
                "......................",
                "......................",
                "................F.....",
                "......................",
                "..........X...........",
                ".........XX...........",
                "........XXX...........",
                ".......XXXX...........",
                "######################",
                "######################",
            },
        },
        new[]
        {
            new[]
            {
                "..............",
                "..............",
                "..............",
                "..............",
                "..............",
                "......o.o.o...",
                "..............",
                ".@............",
                "##############",
                "##############",
            },
            new[]
            {
                "..................",
                "..................",
                "..................",
                "..................",
                "...ooo............",
                "..................",
                "..................",
                "..........h.......",
                "##....######...###",
                "##....######...###",
            },
            new[]
            {
                "....................",
                "....................",
                "....................",
                "......=?=?=.........",
                "....................",
                "....................",
                "....................",
                "...g.......^^...g...",
                "####################",
                "####################",
            },
            new[]
            {
                "......................",
                "......................",
                "......................",
                "...........ooo........",
                "..........XXXXX.......",
                "......................",
                "....XXX..........XXX..",
                "......................",
                "###..................#",
                "###..................#",
            },
            new[]
            {
                "......................",
                "......................",
                "......................",
                "......................",
                "...............o......",
                "......h.......XXX.....",
                ".............XXXXX....",
                "...g........XXXXXXX...",
                "######################",
                "######################",
            },
            new[]
            {
                "..................",
                "..................",
                "............F.....",
                "..................",
                "..................",
                "....XXX...........",
                "...XXXX...........",
                "..XXXXX....h......",
                "##################",
                "##################",
            },
        },
        new[]
        {
            new[]
            {
                "................",
                "................",
                "................",
                "................",
                "................",
                "................",
                "................",
                ".@..............",
                "################",
                "################",
            },
            new[]
            {
                "......................",
                "......................",
                "......................",
                "......................",
                ".......o..o..o........",
                "......XX.XX.XX........",
                "......................",
                "......^^^^^^^^...h....",
                "######################",
                "######################",
            },
            new[]
            {
                "........................",
                "........................",
                "........................",
                "...............ooo......",
                "..............=====.....",
                "........................",
                "........h...............",
                "......XXXXX.............",
                "###...XXXXX.........####",
                "###...XXXXX.........####",
            },
            new[]
            {
                "XXXXXXXXXXXXXXXXXXXX",
                "XXXXXXXXXXXXXXXXXXXX",
                "....................",
                "....................",
                "..o.o.o.o.o.o.o.....",
                "....................",
                "....................",
                "....g......g.....g..",
                "####################",
                "####################",
            },
            new[]
            {
                "........................",
                "........................",
                "........................",
                "........................",
                "..........?.............",
                "........................",
                "........................",
                "....^^.......h....^^....",
                "########....############",
                "########....############",
            },
            new[]
            {
                "......................",
                "......................",
                "...............F......",
                "......................",
                "........X.............",
                ".......XX.............",
                "......XXX.............",
                ".....XXXX.....g.......",
                "######################",
                "######################",
            },
        },
    };

    private static readonly Theme[] Themes =
    {
        // Çayır
        new(0x4FA8EE, 0xB8E2FF, 0x7F9FC8, 0xD6E2F0, 0x6DB86A, 0x3E8A48, 0x4CC25A, 0x2E8B3E, 0xB5713A, 0x8A4F24, false, false, 0xE84855),
        // Gün batımı tepeleri
        new(0xE8705A, 0xFFD08A, 0xB07AA8, 0xF2C8C8, 0xA8688A, 0x7A4466, 0x5BBF4A, 0x2F8A3A, 0xA8642E, 0x7A421C, false, false, 0x3C7DE8),
        // Gece kalesi
        new(0x0E1230, 0x2E2860, 0x0E1230, 0x2E2860, 0x2C2852, 0x1E1A3E, 0x9A96B4, 0x4E4A66, 0x6E6A88, 0x4E4A66, true, true, 0xF2C84B),
    };

    // ================================================================ çizimler

    private static readonly Dictionary<char, int> FoxPal = new()
    {
        ['O'] = 0xE8913A, ['o'] = 0xB5631E, ['W'] = 0xF6EEE2, ['K'] = 0x1A1210,
        ['S'] = 0x2BB3A3, ['s'] = 0x1C7F74, ['R'] = 0xD7263D, ['r'] = 0x9E1A2C, ['H'] = 0xF7F7F7,
    };

    private static readonly string[] FoxTop =
    {
        "..o.....o.",
        ".oO....oO.",
        ".OOOOOOOO.",
        ".OOOOOKOO.",
        ".OOOWWWWWK",
        "..OOWWWW..",
        ".SSSSSSSs.",
        "OOOWWWOO..",
        "WOOWWWOOO.",
        "W.OOOOOO..",
    };
    private static readonly string[][] FoxLegs =
    {
        new[] { "..OO..OO..", "..KK..KK.." },   // duruş
        new[] { ".OO....OO.", ".KK....KK." },   // yürüme 1
        new[] { "...OOOO...", "...KKKK..." },   // yürüme 2
        new[] { ".OO...OO..", "KK.....KK." },   // zıplama
    };
    private static readonly string[] SantaHat =
    {
        "H.rRR.....",
        ".rRRRRR...",
        ".HHHHHHHH.",
    };

    private static readonly Dictionary<char, int> BugPal = new()
    {
        ['P'] = 0x8E44C8, ['p'] = 0x5E2A8A, ['W'] = 0xFFFFFF, ['K'] = 0x111111, ['L'] = 0xC08AEE,
    };
    private static readonly string[] Bug =
    {
        "...PP...",
        ".PLPPPP.",
        "PLpPPpPP",
        "PPPPPPPP",
        "PWKPPWKP",
        "PPPPPPPP",
        ".pPPPPp.",
    };
    private static readonly string[][] BugLegs = { new[] { ".K.KK.K." }, new[] { "K.K..K.K" } };
    private static readonly string[] BugFlat =
    {
        ".PPPPPP.",
        "PWKPPWKP",
        "pppppppp",
    };

    private static readonly Dictionary<char, int> SlimePal = new()
    {
        ['B'] = 0x2FA0E8, ['b'] = 0x1C6AA8, ['L'] = 0xA8DEFF, ['W'] = 0xFFFFFF, ['K'] = 0x111111,
    };
    private static readonly string[] Slime =
    {
        "........",
        "..BBBB..",
        ".BLBBBB.",
        "BLBBBBBB",
        "BWKBBWKB",
        "BBBBBBBB",
        "BBBBBBBB",
        ".bbbbbb.",
    };
    private static readonly string[] SlimeSquat =
    {
        "........",
        "........",
        "........",
        "..BBBB..",
        ".BLBBBB.",
        "BWKBBWKB",
        "BBBBBBBB",
        "bbbbbbbb",
    };
    private static readonly string[] SlimeTall =
    {
        "..BBBB..",
        ".BLBBBB.",
        ".BBBBBB.",
        ".WKBBWK.",
        ".BBBBBB.",
        ".BBBBBB.",
        "..bbbb..",
        "........",
    };

    private static readonly Dictionary<char, int> CoinPal = new()
    {
        ['Y'] = 0xFFD23F, ['y'] = 0xC8901A, ['W'] = 0xFFF6C8,
    };
    private static readonly string[][] CoinFrames =
    {
        new[] { ".YYYY.", "YYWYYy", "YWYYYy", "YWYYYy", "YWYYYy", "YWYYYy", "YYYYyy", ".yyyy." },
        new[] { "..YY..", ".YWYy.", ".YWYy.", ".YWYy.", ".YWYy.", ".YWYy.", ".YYyy.", "..yy.." },
        new[] { "..Yy..", "..Yy..", "..Yy..", "..Yy..", "..Yy..", "..Yy..", "..Yy..", "..Yy.." },
        new[] { "..YY..", ".YWYy.", ".YWYy.", ".YWYy.", ".YWYy.", ".YWYy.", ".YYyy.", "..yy.." },
    };

    private const int Snow = 0xF4F8FF, SnowShade = 0xC6D6EA;

    // ================================================================ durum

    private readonly Grid _root;
    private readonly WriteableBitmap _bmp;
    private readonly int[] _pix = new int[W * H];
    private readonly Border _msgBox;
    private readonly TextBlock _msg, _sub;
    private readonly Run _hLevel = new(), _hCoins = new(), _hLives = new(), _hScore = new();
    private readonly Stopwatch _sw = Stopwatch.StartNew();
    private readonly Random _rnd = new();
    private double _last, _acc;
    private bool _active, _snowy;

    private State _state = State.Title;
    private int _stateT, _bannerT, _frame;
    private int _level, _score, _coins, _lives = 3;

    private char[,] _map = new char[Rows, 1];
    private int _cols, _flagCol, _flagRow;
    private Theme _theme = Themes[0];
    private readonly List<Mob> _mobs = new();
    private readonly List<Bit> _bits = new();
    private readonly List<Flake> _flakes = new();
    private readonly (int X, int Y)[] _stars;
    private double _cam, _lastCam;
    private int _bumpC = -1, _bumpR = -1, _bumpT;

    // Oyuncu
    private double _px, _py, _pvx, _pvy, _walkT;
    private bool _onGround, _faceLeft, _jumping;
    private int _coyote, _jumpBuf;
    // Girdi
    private bool _left, _right, _run, _jumpHeld;

    /// <summary>Oyun sırasında Esc basıldı (panel kapatılır).</summary>
    public event Action? EscapePressed;

    private readonly GameKeyHook _hook;
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    private IntPtr _fg; // oyun başlarken öndeki pencere: değişirse kullanıcı başka yere geçmiştir

    /// <summary>Klavye odağını alacak öğe.</summary>
    public IInputElement Surface => _root;
    /// <summary>Oyun sürüyor (ya da duraklatılmış değil): panel fare dışarı çıksa da açık kalsın.</summary>
    public bool InPlay => _state is State.Playing or State.Dying or State.Clear;

    public PixelGame(Panel host)
    {
        _bmp = new WriteableBitmap(W, H, 96, 96, PixelFormats.Bgr32, null);
        var img = new Image { Source = _bmp, Width = W * 2, Height = H * 2, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);

        _root = new Grid
        {
            Width = W * 2, Height = H * 2, Background = Brushes.Transparent, Focusable = true,
            FocusVisualStyle = null, Cursor = Cursors.Hand, ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Clip = new RectangleGeometry(new Rect(0, 0, W * 2, H * 2), 12, 12),
        };
        _root.Children.Add(img);

        var hud = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
        hud.Inlines.Add(_hLevel);
        hud.Inlines.Add(new Run("   ●  ") { Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xD2, 0x3F)) });
        hud.Inlines.Add(_hCoins);
        hud.Inlines.Add(new Run("   ♥  ") { Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x6E)) });
        hud.Inlines.Add(_hLives);
        hud.Inlines.Add(new Run("   "));
        hud.Inlines.Add(_hScore);
        _root.Children.Add(new Border
        {
            Child = hud, Background = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)), CornerRadius = new CornerRadius(7),
            Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(8, 6, 0, 0), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        });

        _msg = new TextBlock { FontSize = 15, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center, Foreground = Brushes.White };
        _sub = new TextBlock
        {
            FontSize = 11, TextAlignment = TextAlignment.Center, Foreground = new SolidColorBrush(Color.FromArgb(0xD9, 0xFF, 0xFF, 0xFF)),
            Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 380,
        };
        var stack = new StackPanel();
        stack.Children.Add(_msg);
        stack.Children.Add(_sub);
        _msgBox = new Border
        {
            Child = stack, Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x10, 0x10, 0x1C)), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 8, 16, 9), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        _root.Children.Add(_msgBox);
        host.Children.Add(_root);

        _root.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            Press();
        };

        var r = new Random(7);
        _stars = Enumerable.Range(0, 40).Select(_ => (r.Next(W * 2), r.Next(44))).ToArray();
        for (int i = 0; i < 46; i++)
            _flakes.Add(new Flake
            {
                X = r.NextDouble() * W, Y = r.NextDouble() * H, Vy = 0.2 + r.NextDouble() * 0.35,
                Phase = r.NextDouble() * 200, Big = r.Next(4) == 0,
            });

        _hook = new GameKeyHook(OnKey);
        LoadLevel(0);
        SetState(State.Title);
        Draw();
    }

    /// <summary>Kanca yalnızca sekme açıkken ve oyun sürerken kurulu.</summary>
    private void UpdateHook()
    {
        if (_active && InPlay) _hook.Start(); else _hook.Stop();
    }

    /// <summary>Sekme görünür ve panel açıkken true: yalnızca o sırada kare çizilir.</summary>
    public bool Active
    {
        get => _active;
        set
        {
            if (_active == value) return;
            _active = value;
            if (value)
            {
                _last = _sw.Elapsed.TotalSeconds;
                _acc = 0;
                CompositionTarget.Rendering += OnRendering;
                Draw();
            }
            else
            {
                CompositionTarget.Rendering -= OnRendering;
                ClearKeys();
                if (_state == State.Playing) SetState(State.Paused);
            }
            UpdateHook();
        }
    }

    /// <summary>Yılbaşı: karlı gökyüzü, karla kaplı zemin, yağan kar ve tilkinin başında Noel Baba şapkası.</summary>
    public bool Snowy
    {
        get => _snowy;
        set
        {
            if (_snowy == value) return;
            _snowy = value;
            Draw();
        }
    }

    // ================================================================ girdi

    /// <summary>Pencere odağı kaybetti: tuşları bırak ve duraklat.</summary>
    public void Pause()
    {
        ClearKeys();
        if (_state == State.Playing) SetState(State.Paused);
    }

    /// <summary>Pencereden gelen tuş (pencere odaktaysa); oyunun kullandığı bir tuşsa işlenir (e.Handled).</summary>
    public void HandleKey(KeyEventArgs e, bool down)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (OnKey(key, down, e.IsRepeat)) e.Handled = true;
    }

    /// <summary>Bir tuş basıldı / bırakıldı; oyun kullandıysa true.</summary>
    private bool OnKey(Key key, bool down, bool repeat)
    {
        if (key == Key.Escape)
        {
            if (down && !repeat) EscapePressed?.Invoke();
            return true;
        }
        if (!down)
        {
            switch (key)
            {
                case Key.Left or Key.A: _left = false; return true;
                case Key.Right or Key.D: _right = false; return true;
                case Key.LeftShift or Key.RightShift or Key.X: _run = false; return true;
                case Key.Space or Key.Up or Key.W or Key.Z: _jumpHeld = false; return true;
                case Key.Enter or Key.P or Key.Down or Key.S: return true;
                default: return false;
            }
        }
        switch (key)
        {
            case Key.Left or Key.A: _left = true; break;
            case Key.Right or Key.D: _right = true; break;
            case Key.LeftShift or Key.RightShift or Key.X: _run = true; break;
            case Key.Space or Key.Up or Key.W or Key.Z:
                if (_state == State.Playing)
                {
                    if (!repeat) _jumpBuf = 7;
                    _jumpHeld = true;
                }
                else if (!repeat) Press();
                break;
            case Key.Enter or Key.P:
                if (repeat) break;
                if (_state == State.Playing) SetState(State.Paused);
                else Press();
                break;
            case Key.Down or Key.S: break;
            default: return false;
        }
        return true;
    }

    private void ClearKeys() => _left = _right = _run = _jumpHeld = false;

    /// <summary>Tıklama / Enter: başlat, devam et ya da yeniden başla.</summary>
    private void Press()
    {
        switch (_state)
        {
            case State.Title or State.GameOver or State.Won: NewGame(); break;
            case State.Paused: SetState(State.Playing); break;
        }
    }

    // ================================================================ akış

    private void NewGame()
    {
        _score = _coins = 0;
        _lives = 3;
        _level = 0;
        LoadLevel(0);
        SetState(State.Playing);
        Banner(L("Bölüm {0}", 1));
    }

    private void LoadLevel(int index)
    {
        var rows = Enumerable.Range(0, Rows).Select(_ => new StringBuilder()).ToArray();
        foreach (var chunk in Levels[index])
        {
            int w = chunk.Max(s => s.Length);
            for (int r = 0; r < Rows; r++) rows[r].Append(chunk[r].PadRight(w, '.'));
        }
        _cols = rows[0].Length;
        _map = new char[Rows, _cols];
        _mobs.Clear();
        _bits.Clear();
        _flagCol = _cols - 2;
        _flagRow = 2;
        for (int r = 0; r < Rows; r++)
            for (int c = 0; c < _cols; c++)
            {
                char ch = rows[r][c];
                switch (ch)
                {
                    case '@':
                        _px = c * T;
                        _py = (r + 1) * T - PH;
                        ch = '.';
                        break;
                    case 'g' or 'h':
                        _mobs.Add(new Mob
                        {
                            X = c * T, Y = (r + 1) * T - 8, Hopper = ch == 'h',
                            Vx = ch == 'g' ? -0.45 : 0, Timer = 30 + c % 40,
                        });
                        ch = '.';
                        break;
                    case 'F':
                        _flagCol = c;
                        _flagRow = r;
                        ch = '.';
                        break;
                }
                _map[r, c] = ch;
            }
        _theme = Themes[index];
        _pvx = _pvy = 0;
        _onGround = _jumping = false;
        _faceLeft = false;
        _coyote = _jumpBuf = 0;
        _bumpT = 0;
        _cam = _lastCam = 0;
    }

    private void SetState(State s)
    {
        if (s == State.Playing && !InPlay) _fg = GetForegroundWindow();
        _state = s;
        UpdateHook();
        switch (s)
        {
            case State.Title:
                ShowMsg(L("Tilki Koşusu"), L("Başlamak için tıkla") + "\n" + L("← → yürü · Boşluk zıpla · Shift koş · Esc kapat"));
                break;
            case State.Paused:
                ShowMsg(L("Duraklatıldı"), L("Devam etmek için tıkla"));
                break;
            case State.GameOver:
                ShowMsg(L("Oyun bitti"), L("Puan: {0} · Yeniden başlamak için tıkla", _score));
                break;
            case State.Won:
                ShowMsg(L("Tebrikler, 3 bölüm bitti!"), L("Puan: {0} · Yeniden oynamak için tıkla", _score));
                break;
            default:
                if (_bannerT <= 0) _msgBox.Visibility = Visibility.Collapsed;
                break;
        }
    }

    private void ShowMsg(string title, string sub)
    {
        _bannerT = 0;
        _msg.Text = title;
        _sub.Text = sub;
        _sub.Visibility = string.IsNullOrEmpty(sub) ? Visibility.Collapsed : Visibility.Visible;
        _msgBox.Visibility = Visibility.Visible;
    }

    private void Banner(string text, int frames = 80)
    {
        ShowMsg(text, "");
        _bannerT = frames;
    }

    private void Die()
    {
        if (_state != State.Playing) return;
        _lives--;
        _pvx = 0;
        _pvy = -3.8;
        _stateT = 100;
        SetState(State.Dying);
    }

    private void AddCoin()
    {
        _coins++;
        _score += 100;
        if (_coins % 50 == 0) _lives++;
    }

    // ================================================================ döngü

    private void OnRendering(object? sender, EventArgs e)
    {
        double now = _sw.Elapsed.TotalSeconds;
        _acc += Math.Min(0.1, now - _last);
        _last = now;
        int steps = 0;
        while (_acc >= Dt && steps < 5)
        {
            Step();
            _acc -= Dt;
            steps++;
        }
        if (steps == 5) _acc = 0;
        if (steps > 0) Draw();
    }

    private void Step()
    {
        _frame++;
        // Kullanıcı başka bir pencereye geçti: tuşları ona geri ver
        if (_frame % 15 == 0 && InPlay && GetForegroundWindow() != _fg) Pause();
        if (_bannerT > 0 && --_bannerT == 0
            && _state is State.Playing or State.Dying or State.Clear) _msgBox.Visibility = Visibility.Collapsed;

        switch (_state)
        {
            case State.Title:
                // Başlık ekranında bölüm yavaşça kayar
                _cam = (Math.Sin(_frame * 0.004 - Math.PI / 2) * 0.5 + 0.5) * Math.Max(0, _cols * T - W);
                break;
            case State.Playing:
                UpdatePlayer(false);
                UpdateMobs();
                UpdateBits();
                UpdateCamera();
                if (_bumpT > 0) _bumpT--;
                break;
            case State.Dying:
                _pvy = Math.Min(_pvy + 0.22, 4);
                _py += _pvy;
                UpdateBits();
                if (--_stateT <= 0)
                {
                    if (_lives > 0)
                    {
                        LoadLevel(_level);
                        SetState(State.Playing);
                        Banner(L("Bölüm {0}", _level + 1), 60);
                    }
                    else SetState(State.GameOver);
                }
                break;
            case State.Clear:
                UpdatePlayer(true);
                UpdateBits();
                UpdateCamera();
                if (--_stateT <= 0)
                {
                    if (_level < Levels.Length - 1)
                    {
                        _level++;
                        LoadLevel(_level);
                        SetState(State.Playing);
                        Banner(L("Bölüm {0}", _level + 1));
                    }
                    else SetState(State.Won);
                }
                break;
        }

        double camDelta = _cam - _lastCam;
        _lastCam = _cam;
        foreach (var f in _flakes)
        {
            f.Y += f.Vy;
            f.X += Math.Sin((_frame + f.Phase) * 0.05) * 0.2 - camDelta * 0.5;
            if (f.Y > H) { f.Y = -2; f.X = _rnd.NextDouble() * W; }
            if (f.X < 0) f.X += W; else if (f.X >= W) f.X -= W;
        }
    }

    private void UpdateCamera()
    {
        double target = _px + PW / 2.0 - W * 0.42;
        _cam = Math.Clamp(target, 0, Math.Max(0, _cols * T - W));
    }

    private void UpdatePlayer(bool auto)
    {
        bool left = !auto && _left, right = auto || _right;
        double max = auto ? 1.0 : _run ? 2.3 : 1.5;
        double accel = _onGround ? 0.16 : 0.1;
        if (left && !right) { _pvx -= accel; _faceLeft = true; }
        else if (right && !left) { _pvx += accel; _faceLeft = false; }
        else
        {
            _pvx *= _onGround ? 0.78 : 0.96;
            if (Math.Abs(_pvx) < 0.05) _pvx = 0;
        }
        if (_pvx > max) _pvx = Math.Max(max, _pvx - 0.1);
        if (_pvx < -max) _pvx = Math.Min(-max, _pvx + 0.1);

        if (_onGround) _coyote = 6; else if (_coyote > 0) _coyote--;
        if (_jumpBuf > 0) _jumpBuf--;
        if (!auto && _jumpBuf > 0 && _coyote > 0)
        {
            _pvy = -4.3 - Math.Abs(_pvx) * 0.18;
            _jumpBuf = _coyote = 0;
            _onGround = false;
            _jumping = true;
        }
        if (_pvy >= 0) _jumping = false;
        if (_jumping && !_jumpHeld && _pvy < -1.6) _pvy = -1.6; // kısa basış = alçak zıplama
        _pvy = Math.Min(_pvy + 0.28, 4.6);

        _px += _pvx;
        if (_px < 0) { _px = 0; _pvx = 0; }
        if (_px > _cols * T - PW) { _px = _cols * T - PW; _pvx = 0; }
        CollideX(ref _px, ref _pvx, _py, PW, PH);
        _py += _pvy;
        int hit = CollideY(ref _py, ref _pvy, _px, PW, PH, out int hc, out int hr);
        _onGround = hit == 1;
        if (hit == -1 && !auto) Bump(hc, hr);

        if (_onGround && Math.Abs(_pvx) > 0.1) _walkT += Math.Abs(_pvx);
        if (auto) return;

        if (_py > H + 4) { Die(); return; }

        // Altın ve dikenler
        int c0 = Floor(_px / T), c1 = Floor((_px + PW - 0.001) / T);
        int r0 = Floor(_py / T), r1 = Floor((_py + PH - 0.001) / T);
        for (int r = Math.Max(0, r0); r <= Math.Min(Rows - 1, r1); r++)
            for (int c = Math.Max(0, c0); c <= Math.Min(_cols - 1, c1); c++)
            {
                char ch = _map[r, c];
                if (ch == 'o' && Overlap(_px, _py, PW, PH, c * T + 1, r * T, 6, 8))
                {
                    _map[r, c] = '.';
                    AddCoin();
                }
                else if (ch == '^' && Overlap(_px, _py, PW, PH, c * T + 1, r * T + 4, 6, 4))
                {
                    Die();
                    return;
                }
            }

        if (_px + PW / 2.0 >= _flagCol * T + 3)
        {
            _score += 500 + Math.Max(0, (Rows - 1 - Floor(_py / T))) * 100;
            _stateT = 140;
            _state = State.Clear;
            Banner(L("Bölüm tamam!"), 120);
        }
    }

    private void UpdateMobs()
    {
        foreach (var m in _mobs)
        {
            if (m.Dead)
            {
                if (m.Flipped) { m.Vy = Math.Min(m.Vy + 0.25, 4); m.Y += m.Vy; m.X += m.Vx; }
                else m.Timer--;
                continue;
            }
            if (!m.Awake)
            {
                if (m.X < _cam + W + 8) m.Awake = true;
                else continue;
            }

            m.Vy = Math.Min(m.Vy + 0.25, 4.5);
            if (m.Hopper)
            {
                if (m.OnGround)
                {
                    m.Vx = 0;
                    if (--m.Timer <= 0)
                    {
                        m.Vy = -3.6;
                        m.Vx = _px < m.X ? -0.7 : 0.7;
                        m.Timer = 55 + _rnd.Next(40);
                    }
                }
            }
            else if (m.OnGround)
            {
                // Uçurumun kenarında geri döner
                int ahead = Floor((m.Vx > 0 ? m.X + 8.5 : m.X - 0.5) / T);
                if (!Solid(ahead, Floor((m.Y + 9) / T))) m.Vx = -m.Vx;
            }

            double vx = m.Vx;
            m.X += m.Vx;
            if (CollideX(ref m.X, ref m.Vx, m.Y, 8, 8)) m.Vx = -vx;
            m.Y += m.Vy;
            m.OnGround = CollideY(ref m.Y, ref m.Vy, m.X, 8, 8, out _, out _) == 1;
            if (m.Y > H + 8) { m.Dead = true; m.Timer = 0; continue; }

            if (_state == State.Playing && Overlap(_px, _py, PW, PH, m.X + 1, m.Y + 1, 6, 7))
            {
                if (_pvy > 0 && _py + PH - m.Y < 7)
                {
                    m.Dead = true;
                    m.Timer = 30;
                    _pvy = _jumpHeld ? -4.4 : -2.8;
                    _jumping = _jumpHeld;
                    _score += 200;
                }
                else Die();
            }
        }
        _mobs.RemoveAll(m => m.Dead && (m.Flipped ? m.Y > H + 16 : m.Timer <= 0));
    }

    private void UpdateBits()
    {
        foreach (var b in _bits)
        {
            b.X += b.Vx;
            b.Y += b.Vy;
            b.Vy += b.Coin ? 0.2 : 0.22;
            b.Life--;
        }
        _bits.RemoveAll(b => b.Life <= 0 || b.Y > H + 4);
    }

    /// <summary>Oyuncu kafasını bir kutuya çarptı.</summary>
    private void Bump(int c, int r)
    {
        if (c < 0 || c >= _cols || r < 0 || r >= Rows) return;
        char ch = _map[r, c];
        if (ch == '?')
        {
            _map[r, c] = 'U';
            AddCoin();
            _bits.Add(new Bit { Coin = true, X = c * T + 1, Y = r * T - 8, Vy = -2.6, Life = 24 });
            _bumpC = c; _bumpR = r; _bumpT = 8;
        }
        else if (ch == '=')
        {
            _map[r, c] = '.';
            _score += 50;
            for (int i = 0; i < 4; i++)
                _bits.Add(new Bit
                {
                    X = c * T + (i % 2) * 4 + 1, Y = r * T + (i / 2) * 4 + 1,
                    Vx = (i % 2 == 0 ? -1 : 1) * (0.6 + _rnd.NextDouble() * 0.5), Vy = -2.8 + (i / 2) * 1.1,
                    Color = 0xC8642C, Life = 60,
                });
        }
        else return;

        // Üstünde duran yaratık havaya fırlar
        foreach (var m in _mobs)
            if (!m.Dead && Math.Abs(m.Y + 8 - r * T) < 2 && m.X + 8 > c * T && m.X < c * T + T)
            {
                m.Dead = m.Flipped = true;
                m.Vy = -2.6;
                m.Vx = m.X < c * T ? -0.5 : 0.5;
                _score += 200;
            }
    }

    // ================================================================ çarpışma

    private static int Floor(double v) => (int)Math.Floor(v);

    private static bool Overlap(double ax, double ay, double aw, double ah, double bx, double by, double bw, double bh) =>
        ax < bx + bw && ax + aw > bx && ay < by + bh && ay + ah > by;

    private static bool IsSolid(char ch) => ch is '#' or '=' or '?' or 'U' or 'X';

    private bool Solid(int c, int r)
    {
        if (c < 0 || c >= _cols) return true;
        if (r < 0 || r >= Rows) return false;
        return IsSolid(_map[r, c]);
    }

    private bool CollideX(ref double x, ref double vx, double y, int w, int h)
    {
        int r0 = Floor(y / T), r1 = Floor((y + h - 0.001) / T);
        if (vx > 0)
        {
            int c = Floor((x + w - 0.001) / T);
            for (int r = r0; r <= r1; r++)
                if (Solid(c, r)) { x = c * T - w; vx = 0; return true; }
        }
        else if (vx < 0)
        {
            int c = Floor(x / T);
            for (int r = r0; r <= r1; r++)
                if (Solid(c, r)) { x = (c + 1) * T; vx = 0; return true; }
        }
        return false;
    }

    /// <summary>1: yere indi, -1: tavana çarptı (hc, hr çarpılan kutu), 0: serbest.</summary>
    private int CollideY(ref double y, ref double vy, double x, int w, int h, out int hc, out int hr)
    {
        hc = hr = -1;
        int c0 = Floor(x / T), c1 = Floor((x + w - 0.001) / T);
        if (vy > 0)
        {
            int r = Floor((y + h - 0.001) / T);
            for (int c = c0; c <= c1; c++)
                if (Solid(c, r)) { y = r * T - h; vy = 0; return 1; }
        }
        else if (vy < 0)
        {
            int r = Floor(y / T);
            double best = double.MaxValue;
            for (int c = c0; c <= c1; c++)
            {
                if (!Solid(c, r) || c < 0 || c >= _cols) continue;
                double d = Math.Abs((c + 0.5) * T - (x + w / 2.0));
                if (d < best) { best = d; hc = c; }
            }
            if (hc >= 0) { y = (r + 1) * T; vy = 0; hr = r; return -1; }
        }
        return 0;
    }

    // ================================================================ çizim

    private void Draw()
    {
        int cam = (int)Math.Round(_cam);
        var th = _theme;
        bool snow = _snowy;

        // Gökyüzü
        int top = snow ? th.SnowSkyTop : th.SkyTop, bottom = snow ? th.SnowSkyBottom : th.SkyBottom;
        for (int y = 0; y < H; y++)
            Array.Fill(_pix, Lerp(top, bottom, Math.Min(1, y / 64.0)), y * W, W);

        if (th.Night)
        {
            foreach (var (sx, sy) in _stars)
            {
                int x = Mod(sx - cam / 10, W);
                if ((_frame / 20 + sx) % 7 != 0) Put(x, sy, 0xE8E4FF);
            }
            FillCircle(196, 16, 7, 0xF4F0D8);
            FillCircle(193, 14, 2, 0xD8D2B4);
            FillCircle(199, 19, 1, 0xD8D2B4);
        }
        else
        {
            int cloud = snow ? 0xE8EEF6 : 0xFFFFFF;
            for (int i = 0; i < 4; i++)
            {
                int cx = Mod(i * 90 + 30 - cam / 4, W + 60) - 30, cy = 10 + i % 3 * 7;
                FillCircle(cx, cy, 5, cloud);
                FillCircle(cx + 6, cy - 2, 6, cloud);
                FillCircle(cx + 13, cy, 5, cloud);
                FillRect(cx, cy, 14, 5, cloud);
            }
        }

        // Tepeler (iki katman, farklı hızlarda kayar)
        for (int x = 0; x < W; x++)
        {
            double hx = x + cam * 0.25;
            int ht = (int)(20 + 7 * Math.Sin(hx * 0.03) + 4 * Math.Sin(hx * 0.071 + 2));
            DrawHillColumn(x, 64 - ht, th.HillFar, snow);
            double hx2 = x + cam * 0.5;
            int ht2 = (int)(9 + 5 * Math.Sin(hx2 * 0.05 + 1) + 3 * Math.Sin(hx2 * 0.13));
            DrawHillColumn(x, 64 - ht2, th.HillNear, snow);
        }

        // Kutular
        int cFrom = Math.Max(0, cam / T), cTo = Math.Min(_cols - 1, (cam + W) / T);
        for (int c = cFrom; c <= cTo; c++)
            for (int r = 0; r < Rows; r++)
            {
                char ch = _map[r, c];
                if (ch == '.') continue;
                int sx = c * T - cam, sy = r * T;
                if (c == _bumpC && r == _bumpR && _bumpT > 0) sy -= (int)Math.Round(Math.Sin(_bumpT / 8.0 * Math.PI) * 3);
                DrawTile(ch, c, r, sx, sy);
            }

        DrawFlag(cam);

        foreach (var m in _mobs)
        {
            int sx = (int)Math.Round(m.X) - cam, sy = (int)Math.Round(m.Y);
            if (sx < -10 || sx > W + 2) continue;
            if (m.Hopper)
            {
                var spr = m.Dead && !m.Flipped ? SlimeSquat : !m.OnGround ? SlimeTall : m.Timer < 10 ? SlimeSquat : Slime;
                DrawSprite(spr, SlimePal, sx, sy, m.Vx > 0, m.Flipped);
            }
            else if (m.Dead && !m.Flipped) DrawSprite(BugFlat, BugPal, sx, sy + 5, false, false);
            else
            {
                DrawSprite(Bug, BugPal, sx, sy, m.Vx > 0, m.Flipped);
                DrawSprite(BugLegs[_frame / 10 % 2], BugPal, sx, m.Flipped ? sy - 1 : sy + 7, false, false);
            }
        }

        if (_state != State.Title) DrawPlayer(cam);

        foreach (var b in _bits)
        {
            int bx = (int)Math.Round(b.X) - cam, by = (int)Math.Round(b.Y);
            if (b.Coin) DrawSprite(CoinFrames[_frame / 4 % 4], CoinPal, bx, by, false, false);
            else FillRect(bx, by, 3, 3, b.Color);
        }

        if (snow)
            foreach (var f in _flakes)
            {
                int x = (int)f.X, y = (int)f.Y;
                Put(x, y, Snow);
                if (f.Big) { Put(x + 1, y, Snow); Put(x, y + 1, Snow); Put(x + 1, y + 1, SnowShade); }
            }

        _bmp.WritePixels(new Int32Rect(0, 0, W, H), _pix, W * 4, 0);
        UpdateHud();
    }

    private void DrawHillColumn(int x, int topY, int color, bool snow)
    {
        for (int y = Math.Max(0, topY); y < H; y++)
            _pix[y * W + x] = snow && y < topY + 3 ? (y == topY + 2 && (x & 1) == 0 ? SnowShade : Snow) : color;
    }

    private void DrawTile(char ch, int c, int r, int sx, int sy)
    {
        bool open = r == 0 || !IsSolid(_map[r - 1, c]); // üstü açık: çimen ya da kar
        var th = _theme;
        switch (ch)
        {
            case '#':
                for (int y = 0; y < T; y++)
                    for (int x = 0; x < T; x++)
                    {
                        int n = Hash(c * T + x, r * T + y);
                        int col;
                        if (th.Stone)
                        {
                            bool mortar = y == 3 || y == 7 || x == ((y < 4 ? 0 : 4) + c % 2 * 2) % T;
                            col = mortar ? th.DirtDark : n % 9 == 0 ? Lerp(th.Dirt, th.Grass, 0.3) : th.Dirt;
                            if (open && y == 0) col = th.Grass;
                        }
                        else
                        {
                            col = n % 7 == 0 ? th.DirtDark : th.Dirt;
                            if (open && !_snowy)
                            {
                                if (y < 2) col = th.Grass;
                                else if (y == 2 && n % 2 == 0) col = th.GrassDark;
                            }
                        }
                        Put(sx + x, sy + y, col);
                    }
                if (open && _snowy) SnowCap(c, sx, sy);
                break;

            case '=':
                for (int y = 0; y < T; y++)
                    for (int x = 0; x < T; x++)
                    {
                        bool mortar = y == 3 || y == 7 || (y < 3 && x == 0) || (y > 3 && y < 7 && x == 4);
                        Put(sx + x, sy + y, mortar ? 0x5E2A10 : y == 0 || y == 4 ? 0xE08A50 : 0xC8642C);
                    }
                if (open && _snowy) SnowCap(c, sx, sy);
                break;

            case '?':
            {
                bool lit = _frame / 20 % 3 != 0;
                for (int y = 0; y < T; y++)
                    for (int x = 0; x < T; x++)
                    {
                        bool edge = x == 0 || x == 7 || y == 0 || y == 7;
                        bool rivet = (x == 1 || x == 6) && (y == 1 || y == 6);
                        bool star = (y == 2 && x is 3 or 4) || (y == 3 && x is >= 2 and <= 5) || (y == 4 && x is 3 or 4)
                                    || (y == 5 && x is 2 or 5);
                        int col = edge || rivet ? 0x7A4A0A : star ? (lit ? 0xFFF4C2 : 0xFFD866) : 0xF2B530;
                        Put(sx + x, sy + y, col);
                    }
                if (open && _snowy) SnowCap(c, sx, sy);
                break;
            }

            case 'U':
                for (int y = 0; y < T; y++)
                    for (int x = 0; x < T; x++)
                    {
                        bool edge = x == 0 || x == 7 || y == 0 || y == 7;
                        bool rivet = (x == 1 || x == 6) && (y == 1 || y == 6);
                        Put(sx + x, sy + y, edge || rivet ? 0x4A2E1A : 0x8A5A3A);
                    }
                if (open && _snowy) SnowCap(c, sx, sy);
                break;

            case 'X':
                for (int y = 0; y < T; y++)
                    for (int x = 0; x < T; x++)
                    {
                        int col = x == 0 || y == 0 ? 0xC4C4D6 : x == 7 || y == 7 ? 0x56566A : 0x8E8EA4;
                        if (x is 2 or 5 && y is 2 or 5) col = 0x76768C;
                        Put(sx + x, sy + y, col);
                    }
                if (open && _snowy) SnowCap(c, sx, sy);
                break;

            case '^':
                for (int y = 3; y < T; y++)
                {
                    int half = (y - 3 + 1) / 2;
                    for (int s = 0; s < 2; s++)
                    {
                        int cx = s * 4 + 1;
                        for (int x = cx - half; x <= cx + 1 + half - 1; x++)
                            Put(sx + x, sy + y, x <= cx ? 0xE0E4EE : 0x8A8E9C);
                    }
                }
                break;

            case 'o':
                DrawSprite(CoinFrames[(_frame / 8 + c) % 4], CoinPal, sx + 1, sy, false, false);
                break;
        }
    }

    /// <summary>Kutunun üstüne kar ve kenarından sarkan damlalar.</summary>
    private void SnowCap(int c, int sx, int sy)
    {
        for (int x = 0; x < T; x++)
        {
            int n = Hash(c * T + x, 7);
            int depth = 2 + (n % 3 == 0 ? 1 : 0);
            for (int y = 0; y < depth; y++) Put(sx + x, sy + y, y == depth - 1 ? SnowShade : Snow);
        }
        Put(sx, sy - 1, Snow);
        for (int x = 2; x < T - 1; x++) Put(sx + x, sy - 1, Snow); // hafif kabarık
    }

    private void DrawFlag(int cam)
    {
        int x = _flagCol * T + 3 - cam;
        if (x < -10 || x > W + 10) return;
        int top = _flagRow * T;
        int groundY = 64;
        for (int r = _flagRow; r < Rows; r++)
            if (Solid(_flagCol, r)) { groundY = r * T; break; }
        FillRect(x, top, 2, groundY - top, 0xDDE2EA);
        FillRect(x + 1, top, 1, groundY - top, 0x9AA2B0);
        FillRect(x - 1, top - 3, 4, 3, 0xF2C84B);
        int cloth = _snowy ? 0x2FA36B : _theme.Flag;
        for (int i = 0; i < 9; i++)
        {
            int len = 10 - Math.Abs(i - 4) * 2;
            int wave = (int)Math.Round(Math.Sin(_frame * 0.12 + i * 0.6));
            FillRect(x - len, top + 1 + i + 0, len, 1, cloth);
            if (_snowy && i == 4) FillRect(x - len + 1, top + 1 + i, 2, 1, Snow);
            if (wave > 0) Put(x - len, top + 1 + i, Lerp(cloth, 0x000000, 0.25));
        }
        FillRect(x - 2, groundY - 2, 6, 2, 0x56566A);
    }

    private void DrawPlayer(int cam)
    {
        int sx = (int)Math.Round(_px) - cam - 1, sy = (int)Math.Round(_py);
        int legs = !_onGround || _state == State.Dying ? 3
            : Math.Abs(_pvx) > 0.1 ? 1 + (int)(_walkT / 6) % 2 : 0;
        bool flipV = _state == State.Dying && _pvy > 0;
        if (flipV)
        {
            // Düşerken ters döner
            DrawSprite(FoxLegs[legs], FoxPal, sx, sy, _faceLeft, true);
            DrawSprite(FoxTop, FoxPal, sx, sy + 2, _faceLeft, true);
            return;
        }
        DrawSprite(FoxTop, FoxPal, sx, sy, _faceLeft, false);
        DrawSprite(FoxLegs[legs], FoxPal, sx, sy + 10, _faceLeft, false);
        if (_snowy) DrawSprite(SantaHat, FoxPal, sx, sy - 2, _faceLeft, false);
    }

    private void UpdateHud()
    {
        Set(_hLevel, L("Bölüm {0}", $"{_level + 1}/{Levels.Length}"));
        Set(_hCoins, _coins.ToString());
        Set(_hLives, Math.Max(0, _lives).ToString());
        Set(_hScore, _score.ToString("D5"));

        static void Set(Run run, string text)
        {
            if (run.Text != text) run.Text = text;
        }
    }

    // ================================================================ piksel yardımcıları

    private void Put(int x, int y, int color)
    {
        if ((uint)x < W && (uint)y < H) _pix[y * W + x] = color;
    }

    private void FillRect(int x, int y, int w, int h, int color)
    {
        int x0 = Math.Max(0, x), x1 = Math.Min(W, x + w), y0 = Math.Max(0, y), y1 = Math.Min(H, y + h);
        for (int yy = y0; yy < y1; yy++)
            for (int xx = x0; xx < x1; xx++) _pix[yy * W + xx] = color;
    }

    private void FillCircle(int cx, int cy, int rad, int color)
    {
        for (int y = -rad; y <= rad; y++)
            for (int x = -rad; x <= rad; x++)
                if (x * x + y * y <= rad * rad + rad / 2) Put(cx + x, cy + y, color);
    }

    private void DrawSprite(string[] rows, Dictionary<char, int> pal, int x, int y, bool flipH, bool flipV)
    {
        int h = rows.Length;
        for (int r = 0; r < h; r++)
        {
            string row = rows[flipV ? h - 1 - r : r];
            int w = row.Length;
            for (int c = 0; c < w; c++)
            {
                char ch = row[flipH ? w - 1 - c : c];
                if (ch != '.' && pal.TryGetValue(ch, out int col)) Put(x + c, y + r, col);
            }
        }
    }

    private static int Hash(int x, int y)
    {
        unchecked
        {
            int h = x * 73856093 ^ y * 19349663;
            h ^= h >> 13;
            h *= 0x5bd1e995;
            return (h ^ (h >> 15)) & 0x7fffffff;
        }
    }

    private static int Mod(int v, int m) => ((v % m) + m) % m;

    private static int Lerp(int a, int b, double t)
    {
        int ch(int shift) => (int)Math.Round(((a >> shift) & 0xFF) + ((((b >> shift) & 0xFF) - ((a >> shift) & 0xFF)) * t));
        return (ch(16) << 16) | (ch(8) << 8) | ch(0);
    }
}
