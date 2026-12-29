using System.Reflection;
using System.Windows.Controls;
using System.Windows.Input;
using Xunit.Abstractions;

namespace MNotification.Tests;

/// <summary>Oyun kuralları: mantar, ateş, dükkân, zıplama ve bölümlerin bitirilebilirliği. Ekrana pencere açılmaz.</summary>
public sealed class GamePlayTests(ITestOutputHelper output)
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic;

    private sealed class Game
    {
        private readonly PixelGame _g;
        public GameSave Save => Get<Func<GameSave>>("_getSave")();

        public Game(GameSave? save = null, Action? saved = null)
        {
            _g = save == null ? new(new Grid()) : new(new Grid(), () => save, saved);
            Set("_rnd", new Random(1)); // yaratıkların zamanlaması her çalıştırmada aynı olsun
            Call("Press");
        }

        private static FieldInfo Field(string name) => typeof(PixelGame).GetField(name, Any)!;
        public T Get<T>(string name) => (T)Field(name).GetValue(_g)!;
        public void Set(string name, object value) => Field(name).SetValue(_g, value);
        public void Call(string name, params object[] args) => typeof(PixelGame).GetMethod(name, Any)!.Invoke(_g, args);
        public void Key(Key key, bool down) => Call("OnKey", key, down, false);
        public string State => Field("_state").GetValue(_g)!.ToString()!;
        public bool Big => Get<bool>("_big");
        public void SetState(string s) => Set("_state", Enum.Parse(Field("_state").FieldType, s));
        public void Tap(Key key) { Key(key, true); Key(key, false); }
        public double X => Get<double>("_px");
        public double Y => Get<double>("_py");
        public bool OnGround => Get<bool>("_onGround");
        public void NoMobs() => ((System.Collections.IList)Field("_mobs").GetValue(_g)!).Clear();
        private static readonly MethodInfo Foreground = typeof(PixelGame).GetMethod("GetForegroundWindow", BindingFlags.Static | BindingFlags.NonPublic)!;
        public void Steps(int n)
        {
            for (int i = 0; i < n; i++)
            {
                Set("_fg", Foreground.Invoke(null, null)!); // test sürerken pencere değişirse oyun duraklamasın
                Call("Step");
            }
        }
    }

    /// <summary>WPF öğeleri STA iş parçacığı ister.</summary>
    private static void Sta(Action action)
    {
        Exception? error = null;
        var t = new Thread(() => { try { action(); } catch (Exception ex) { error = ex; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) throw new Exception(error.ToString());
    }

    [Fact]
    public void Buyukken_carpinca_kuculur_ve_oldugu_yerden_surer() => Sta(() =>
    {
        var g = new Game();
        g.NoMobs();
        g.Set("_px", 100.0);
        g.Steps(5);
        double feet = g.Y + 12;
        g.Call("EatMushroom");
        Assert.True(g.Big);
        Assert.Equal(feet, g.Y + 15); // ayaklar yerinde kalır
        g.Call("Hurt", false);
        Assert.False(g.Big);
        g.Call("Hurt", false); // dokunulmazken yanmaz
        g.Steps(60);
        Assert.Equal("Playing", g.State);
        Assert.InRange(g.X, 80, 110);
    });

    /// <summary>İki karelik aralık: yerde yürüyerek, yüksekteyse zıplayarak girilir.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Iki_karelik_araliktan_gecilir(bool big, bool raised) => Sta(() =>
    {
        var g = new Game();
        g.NoMobs();
        var map = new char[10, 60];
        int floor = raised ? 6 : 8; // aralığın zemini
        for (int r = 0; r < 10; r++)
            for (int c = 0; c < 60; c++)
                map[r, c] = r >= 8 || (c is >= 20 and < 30 && (r >= floor || r == floor - 3)) ? 'X' : '.';
        g.Set("_map", map);
        g.Set("_cols", 60);
        g.Set("_flagCol", 58);
        if (big) g.Call("EatMushroom");
        g.Key(Key.Right, true);
        for (int i = 0; i < 600 && g.X < 31 * 8; i++)
        {
            if (raised && g.OnGround) g.Key(Key.Up, g.X is > 130 and < 160);
            g.Steps(1);
        }
        Assert.True(g.X >= 31 * 8, $"x = {g.X}");
        Assert.Equal(big, g.Big);
    });

    [Fact]
    public void Tavanin_altinda_buyuyunce_tasa_gomulmez() => Sta(() =>
    {
        var g = new Game();
        g.NoMobs();
        var map = new char[10, 60];
        for (int r = 0; r < 10; r++) for (int c = 0; c < 60; c++) map[r, c] = r >= 8 || r == 4 ? 'X' : '.';
        g.Set("_map", map);
        g.Set("_cols", 60);
        g.Set("_flagCol", 58);
        g.Set("_px", 100.0);
        g.Set("_py", 40.0); // kafa tavana değiyor
        g.Call("EatMushroom");
        Assert.Equal(40.0, g.Y);
    });

    [Fact]
    public void Kucukken_carpinca_bolum_bastan_baslar() => Sta(() =>
    {
        var g = new Game();
        g.NoMobs();
        g.Set("_level", 4);
        g.Call("LoadLevel", 4);
        g.Set("_px", 100.0);
        g.Call("AddCoin");
        g.Call("Hurt", false);
        Assert.Equal("Dying", g.State);
        g.Steps(101);
        Assert.Equal("Playing", g.State);
        Assert.Equal((4, 8.0), (g.Get<int>("_level"), g.X));
        Assert.Equal((0, 0), (g.Get<int>("_coins"), g.Get<int>("_score"))); // bölümde toplanan gider
    });

    [Fact]
    public void Buyukken_cukura_dusunce_son_saglam_zemine_doner() => Sta(() =>
    {
        var g = new Game();
        g.NoMobs();
        g.Call("EatMushroom");
        g.Set("_px", 130.0);
        g.Steps(5);
        g.Key(Key.Right, true); // çukur 160. pikselde
        for (int i = 0; i < 200 && g.Big; i++) g.Steps(1);
        Assert.False(g.Big);
        Assert.Equal("Playing", g.State);
        Assert.InRange(g.X, 130, 152);
        double x = g.X;
        g.Steps(20); // yön tuşu basılıyken hemen yeniden düşmez
        Assert.Equal(x, g.X);
    });

    [Fact]
    public void Mantar_kutusundan_cikan_mantar_buyutur() => Sta(() =>
    {
        var g = new Game();
        g.NoMobs();
        g.Set("_px", 46.0); // 1. bölümde mantar kutusunun altı
        g.Steps(5);
        g.Key(Key.Up, true);
        g.Steps(40);
        g.Key(Key.Up, false);
        g.Key(Key.Right, true); // mantarın ardından
        for (int i = 0; i < 200 && !g.Big; i++) { g.Steps(1); if (g.X > 140) g.Key(Key.Right, false); }
        Assert.True(g.Big);
    });

    [Theory]
    [InlineData(true, false, true)]   // büyük: ateş uzaktan vurur
    [InlineData(false, false, false)] // küçük ve bıçaksız: bir şey olmaz
    [InlineData(false, true, false)]  // küçük ve bıçaklı: uzağa yetişmez
    public void Bosluk_uzaktaki_yaratiga(bool big, bool knife, bool dies) => Sta(() =>
    {
        var g = new Game();
        g.Save.Knife = knife;
        if (big) g.Call("EatMushroom");
        g.Set("_px", 30.0); // ilk yaratık 96. pikselde
        g.Steps(2);
        int score = g.Get<int>("_score");
        g.Tap(Key.Space);
        g.Steps(22);
        Assert.Equal(dies, g.Get<int>("_score") > score);
        Assert.Equal("Playing", g.State);
    });

    [Fact]
    public void Bicak_yakindaki_yaratigi_keser() => Sta(() =>
    {
        var g = new Game();
        g.Save.Knife = true;
        g.Set("_px", 80.0);
        g.Steps(3);
        g.Tap(Key.Space);
        g.Steps(4);
        Assert.Equal(200, g.Get<int>("_score"));
        Assert.Equal("Playing", g.State);
    });

    [Fact]
    public void Dukkandan_altinla_esya_alinir_giyilir_cikarilir() => Sta(() =>
    {
        var g = new Game();
        g.NoMobs();
        int price = PixelGame.ShopItems[0].Price;
        for (int i = 0; i < price + 2; i++) g.Call("AddCoin");
        g.Set("_px", g.Get<int>("_flagCol") * 8.0);
        g.Steps(1);
        Assert.Equal(price + 2, g.Save.Coins); // bölüm bitince cüzdana geçer
        g.Steps(140);
        Assert.Equal("Shop", g.State);
        g.Set("_shopIdle", false);

        g.Tap(Key.Right); // "Devam"dan ilk karta: kazak
        g.Tap(Key.Space);
        Assert.Equal((2, "sweater"), (g.Save.Coins, g.Save.Outfit));
        g.Tap(Key.Space);
        Assert.Equal("", g.Save.Outfit);
        g.Tap(Key.Right); // şapkaya para yetmez
        g.Tap(Key.Space);
        Assert.Equal((2, ""), (g.Save.Coins, g.Save.Hat));
        g.Tap(Key.Left);
        g.Tap(Key.Left);
        g.Tap(Key.Enter);
        Assert.Equal(("Playing", 1), (g.State, g.Get<int>("_level")));
    });

    [Theory]
    [InlineData(false, 7)]
    [InlineData(true, 9)]
    public void Ziplama_menzili(bool run, int minTiles) => Sta(() =>
    {
        var g = new Game();
        g.NoMobs();
        var map = new char[10, 200]; // düz zemin
        for (int r = 0; r < 10; r++) for (int c = 0; c < 200; c++) map[r, c] = r >= 8 ? '#' : '.';
        g.Set("_map", map);
        g.Set("_cols", 200);
        g.Set("_flagCol", 198);
        g.Key(Key.Right, true);
        if (run) g.Key(Key.LeftShift, true);
        g.Steps(300);
        Assert.Equal(run ? 2.3 : 1.7, g.Get<double>("_pvx"), 3); // tuş basılı kaldıkça hız artmaz
        double x = g.X, y = g.Y, top = y;
        g.Key(Key.Up, true);
        g.Steps(1);
        while (!g.OnGround) { g.Steps(1); top = Math.Min(top, g.Y); }
        output.WriteLine($"koşu {run}: {(g.X - x) / 8:0.0} kare uzağa, {(y - top) / 8:0.0} kare yükseğe");
        Assert.True((g.X - x) / 8 >= minTiles);
        Assert.InRange((y - top) / 8, 4, 5);
    });

    public static TheoryData<int> AllLevels => new(Enumerable.Range(0, PixelGame.Levels.Length));

    [Theory, MemberData(nameof(AllLevels))]
    public void Bolum_cizimi_gecerli(int level)
    {
        var chunks = PixelGame.Levels[level];
        foreach (var chunk in chunks)
        {
            Assert.Equal(10, chunk.Length);
            Assert.All(chunk, row => Assert.True(row.Length <= chunk[8].Length)); // zemin satırı eksik kalmasın
        }
        string all = string.Concat(chunks.SelectMany(c => c));
        Assert.Equal(1, all.Count(c => c == '@'));
        Assert.Equal(1, all.Count(c => c == 'F'));
        Assert.Equal(level % 10 == 9 ? 1 : 0, all.Count(c => c == 'B')); // canavar yalnızca Chapter sonunda
        Assert.Equal(1, all.Count(c => c is 'm' or 'M')); // bölüm başına tek mantar
    }

    public static TheoryData<int, bool> LevelsAndSizes
    {
        get
        {
            var d = new TheoryData<int, bool>();
            for (int i = 0; i < PixelGame.Levels.Length; i++) { d.Add(i, false); d.Add(i, true); }
            return d;
        }
    }

    /// <summary>Basit bir oyuncu (koşmaz, engelin önünde zıplar, inerken yavaşlar) her bölümü hem küçük hem büyük bitirebilmeli.
    /// Yanınca bölüm baştan değil son sağlam zeminden sürer: burada zorluk değil, geçilebilirlik sınanır.</summary>
    [Theory, MemberData(nameof(LevelsAndSizes))]
    public void Bolum_kosmadan_bitirilebilir(int level, bool big) => Sta(() =>
    {
        var g = new Game();
        g.Set("_level", level);
        g.Call("LoadLevel", level);
        int frames = 0;
        var lost = new List<int>();
        for (; frames < 60 * 240 && g.State == "Playing" && !g.Get<bool>("_arena"); frames++) // canavar ayrı sınanır
        {
            var map = g.Get<char[,]>("_map");
            if (big && !g.Big) g.Call("EatMushroom");
            if (!big && g.Big) { g.Set("_big", false); g.Set("_py", g.Y + 3); }
            int h = big ? 15 : 12;
            int cols = map.GetLength(1), body = (int)(g.Y + h - 1) / 8;
            char At(int c, int r) => c >= 0 && c < cols && r is >= 0 and < 10 ? map[r, c] : '.';
            bool Solid(int c, int r) => At(c, r) is '#' or '=' or '?' or 'M' or 'U' or 'X' or '~';
            int c1 = (int)(g.X + 7) / 8;
            bool jump = Solid(c1 + 1, body) || !Solid(c1 + 1, body + 1) || At(c1 + 1, body) == '^';
            foreach (var m in g.Get<System.Collections.IEnumerable>("_mobs"))
            {
                double mx = (double)m.GetType().GetField("X")!.GetValue(m)!, my = (double)m.GetType().GetField("Y")!.GetValue(m)!;
                if (mx > g.X && mx - g.X < 26 && Math.Abs(my + 8 - g.Y - h) < 16) jump = true;
            }
            if (g.OnGround) g.Key(Key.Up, jump);
            // Düşerken altında dikensiz zemin varsa yavaşlar (dar platformu aşmasın)
            int feet = (int)Math.Max(0, (g.Y + h) / 8), mid = (int)(g.X + 4) / 8;
            int land = Enumerable.Range(feet, Math.Max(0, 10 - feet)).FirstOrDefault(r => Solid(mid, r), -1);
            bool landing = !g.OnGround && g.Get<double>("_pvy") > 0 && land > 0
                           && At(mid, land - 1) != '^' && At(mid + 1, land - 1) != '^';
            g.Key(Key.Right, !landing);
            g.Key(Key.Left, landing && g.Get<double>("_pvx") > 0.4);
            g.Steps(1);
            bool hurt = big && !g.Big && g.State == "Playing";
            if (g.State == "Dying")
            {
                hurt = true;
                g.SetState("Playing");
                g.Call("BackToSafeGround");
            }
            if (hurt) lost.Add((int)g.X / 8);
            if (lost.Count > 30) break;
        }
        output.WriteLine($"bölüm {level + 1} {(big ? "büyük" : "küçük")}: {frames / 60} sn, darbe {lost.Count} [{string.Join(",", lost.Take(12))}], altın {g.Get<int>("_coins")}, sütun {(int)g.X / 8}/{g.Get<int>("_cols")}");
        Assert.Equal(level % 10 == 9 ? "Playing" : "Clear", g.State);
        Assert.Equal(level % 10 == 9, g.Get<bool>("_arena"));
    });

    /// <summary>Yerden de değse direğin tepesinden iner, sonra yürüyüp gider; dükkân açılmadan biter.</summary>
    [Theory, MemberData(nameof(LevelsAndSizes))]
    public void Bolum_sonunda_bayraktan_sallanarak_iner(int level, bool big) => Sta(() =>
    {
        var g = new Game();
        g.Set("_level", level);
        g.Call("LoadLevel", level);
        g.NoMobs();
        g.Set("_boss", null!); // canavar yenilmiş sayılır
        if (big) g.Call("EatMushroom");
        int h = big ? 15 : 12, pole = g.Get<int>("_flagCol") * 8 + 3;
        g.Set("_px", pole - 4.0);
        g.Set("_py", 64.0 - h);
        g.Steps(1);
        Assert.Equal("Clear", g.State);

        double top = g.Y, left = 0, right = 0;
        int frames = 0;
        while (g.Get<object>("_pole").ToString() != "None")
        {
            g.Steps(1);
            top = Math.Min(top, g.Y);
            left = Math.Min(left, g.Get<double>("_sway"));
            right = Math.Max(right, g.Get<double>("_sway"));
            Assert.True(++frames <= 85);
        }
        Assert.Equal(g.Get<int>("_flagRow") * 8.0, top);
        Assert.True(left < -4 && right > 4); // iki yana da sallanır
        Assert.Equal(64.0 - h, g.Y);
        g.Steps(40);
        Assert.True(g.OnGround && g.X > pole + 8);
        g.Steps(100);
        Assert.Equal("Shop", g.State);
    });

    [Fact]
    public void Yeni_bolume_kucuk_baslanir() => Sta(() =>
    {
        var g = new Game();
        g.Call("EatMushroom");
        FinishLevel(g, 0);
        Assert.True(g.Big); // bölüm sonunda hâlâ büyük
        g.Call("LeaveShop");
        Assert.Equal(("Playing", 1, false), (g.State, g.Get<int>("_level"), g.Big));
        g.Steps(10);
        Assert.True(g.OnGround);
        Assert.Equal(64.0, g.Y + 12);
    });

    private static Game AtBoss(int chapter)
    {
        var g = new Game();
        int level = chapter * 10 + 9;
        g.Set("_level", level);
        g.Call("LoadLevel", level);
        g.Set("_px", (g.Get<int>("_cols") - 28) * 8.0);
        g.Set("_py", 52.0);
        g.Steps(1);
        Assert.True(g.Get<bool>("_arena"));
        return g;
    }

    private static double BossGet(Game g, string name)
    {
        object b = g.Get<object>("_boss");
        return Convert.ToDouble(b.GetType().GetField(name)!.GetValue(b));
    }

    [Fact]
    public void Canavarda_kucuk_tilkiye_ara_ara_mantar_duser() => Sta(() =>
    {
        var g = AtBoss(0);
        int Shrooms() => g.Get<System.Collections.ICollection>("_shrooms").Count;
        g.Set("_invuln", 100000); // yalnızca mantarın zamanlaması sınanır
        void Wait(int max) { for (int i = 0; i < max && !g.Big; i++) { g.Set("_px", g.Get<int>("_cols") * 8.0 - 200); g.Steps(1); foreach (var s in g.Get<System.Collections.IEnumerable>("_shrooms")) if ((double)s.GetType().GetField("Y")!.GetValue(s)! > 50) g.Set("_px", s.GetType().GetField("X")!.GetValue(s)!); } }
        Wait(200);
        Assert.True(g.Big); // küçük geldi: ilk mantar hemen
        g.Steps(600);
        Assert.Equal(0, Shrooms()); // büyükken düşmez
        g.Set("_invuln", 0);
        g.Call("Hurt", false);
        Assert.False(g.Big);
        g.Set("_invuln", 100000);
        g.Steps(200);
        Assert.Equal(0, Shrooms()); // hemen değil, bir süre sonra
        Wait(300);
        Assert.True(g.Big);
    });

    [Fact]
    public void Canavar_yenilmeden_bayrak_cikmaz_yaninca_canavardan_surer() => Sta(() =>
    {
        var g = AtBoss(1);
        g.Set("_invuln", 100000);
        g.Set("_px", g.Get<int>("_flagCol") * 8.0 + 4);
        g.Steps(1);
        Assert.Equal("Playing", g.State);
        g.Set("_invuln", 0);
        g.Call("Hurt", false);
        Assert.Equal("Dying", g.State);
        g.Steps(103);
        Assert.Equal("Playing", g.State);
        Assert.True(g.Get<bool>("_arena"));
        Assert.Equal(12, BossGet(g, "Hp"));

        g.Set("_invuln", 100000);
        for (int i = 0; i < 12; i++) { g.Call("DamageBoss", 1); g.Steps(41); }
        g.Steps(100);
        Assert.Null(g.Get<object?>("_boss"));
        g.Set("_px", g.Get<int>("_flagCol") * 8.0);
        g.Steps(1);
        Assert.Equal("Clear", g.State);
    });

    /// <summary>Basit bir oyuncu: mantarı alır, uzaktan ateş eder, yaklaşan canavarın ve atışların üstünden atlar.
    /// Küçük ve bıçaksız başlayıp her canavarı yenebilmeli; canavarlar Chapter'la zorlaşmalı.</summary>
    [Fact]
    public void Canavarlar_yenilebilir_ve_giderek_zorlasir() => Sta(() =>
    {
        var hits = new double[3];
        var time = new double[3];
        for (int ch = 0; ch < 3; ch++)
        {
            const int runs = 12;
            for (int seed = 0; seed < runs; seed++)
            {
                var g = AtBoss(ch);
                g.Steps(seed * 7); // farklı başlangıçlar
                int frames = 0, hurt = 0, over = 0;
                bool wasBig = g.Big;
                for (; frames < 60 * 240 && g.Get<object?>("_boss") != null; frames++)
                {
                    if (g.State == "Dying") { hurt++; g.Steps(101); wasBig = false; continue; }
                    double left = (g.Get<int>("_cols") - 29) * 8, right = g.Get<int>("_cols") * 8 - 8;
                    double d = BossGet(g, "X") + 12 - (g.X + 4), goal = d > 0 ? g.X + d - 90 : g.X + d + 90;
                    bool jump = Math.Abs(d) < 40 && g.OnGround;
                    if (goal < left || goal > right) goal = g.X;
                    if (g.OnGround) over = jump ? Math.Sign(d) : 0;
                    foreach (var s in g.Get<System.Collections.IEnumerable>("_shrooms"))
                        if (Math.Abs(d) > 50) goal = (double)s.GetType().GetField("X")!.GetValue(s)!;
                    foreach (var s in g.Get<System.Collections.IEnumerable>("_bossShots"))
                    {
                        double sx = (double)s.GetType().GetField("X")!.GetValue(s)! - g.X, vx = (double)s.GetType().GetField("Vx")!.GetValue(s)!;
                        if (sx * vx < 0 && Math.Abs(sx) < 26) jump = true;
                    }
                    foreach (var s in g.Get<System.Collections.IEnumerable>("_stalactites"))
                    {
                        double sx = (double)s.GetType().GetField("X")!.GetValue(s)! - g.X;
                        if (Math.Abs(sx) < 12) goal = g.X + (g.X - 30 < left || sx < 0 && g.X + 30 < right ? 20 : -20); // sarkıtın altından çekilir
                    }
                    if (over != 0) goal = g.X + over * 60; // üstünden öbür yana: havadayken dönmez
                    g.Key(Key.LeftShift, true);
                    g.Key(Key.Right, goal > g.X + 3);
                    g.Key(Key.Left, goal < g.X - 3);
                    g.Key(Key.Up, jump || !g.OnGround && g.Get<double>("_pvy") < 0);
                    if (Math.Abs(goal - g.X) <= 3) g.Set("_faceLeft", d < 0);
                    if (frames % 15 == 0) g.Tap(Key.Space);
                    g.Steps(1);
                    if (wasBig && !g.Big && g.State == "Playing") hurt++;
                    wasBig = g.Big;
                }
                Assert.True(g.Get<object?>("_boss") == null, $"canavar {ch + 1}, deneme {seed}: darbe {hurt}, can {(g.Get<object?>("_boss") == null ? 0 : BossGet(g, "Hp"))}");
                hits[ch] += hurt / (double)runs;
                time[ch] += frames / 60.0 / runs;
            }
            output.WriteLine($"canavar {ch + 1}: ortalama {time[ch]:0} sn, {hits[ch]:0.0} darbe");
        }
        Assert.True(hits[0] < hits[1] && hits[1] < hits[2], string.Join(" / ", hits));
    });

    [Fact]
    public void Basilan_bulut_dokulur_ve_geri_gelir() => Sta(() =>
    {
        var g = new Game();
        g.NoMobs();
        var map = new char[10, 60];
        for (int r = 0; r < 10; r++) for (int c = 0; c < 60; c++) map[r, c] = r >= 8 ? '#' : '.';
        map[5, 10] = map[5, 11] = '~';
        g.Set("_map", map);
        g.Set("_cols", 60);
        g.Set("_flagCol", 58);
        g.Set("_px", 84.0);
        g.Set("_py", 28.0);
        g.Steps(10);
        Assert.Equal(28.0, g.Y);
        g.Steps(60);
        Assert.Equal(('.', 52.0), (map[5, 10], g.Y));
        g.Steps(200);
        Assert.Equal('~', map[5, 10]);
    });

    [Fact]
    public void Chapter_3_bitince_bilgi_ekrani_gelir_ve_bastan_baslanir() => Sta(() =>
    {
        Assert.Equal(30, PixelGame.Levels.Length);
        var g = new Game();
        g.Save.Coins = 7;
        g.Set("_level", 9);
        g.Call("OpenShop");
        g.Call("LeaveShop"); // Chapter 1 bitti: Chapter 2 başlar
        Assert.Equal(("Playing", 10), (g.State, g.Get<int>("_level")));

        g.Set("_level", 19);
        g.Call("OpenShop");
        g.Call("LeaveShop"); // Chapter 2 bitti: Chapter 3 başlar
        Assert.Equal(("Playing", 20), (g.State, g.Get<int>("_level")));

        g.Set("_level", 29);
        g.Call("OpenShop");
        g.Call("LeaveShop");
        Assert.Equal("Won", g.State);
        g.Call("Press"); // "En baştan başla" düğmesi
        Assert.Equal(("Playing", 0, 0), (g.State, g.Get<int>("_level"), g.Get<int>("_score")));
        Assert.Equal(7, g.Save.Coins); // altın ve eşyalar kalır
    });

    [Fact]
    public void Ilk_bolumun_altini_hicbir_esyaya_yetmez() => Assert.All(PixelGame.ShopItems, item =>
        Assert.True(item.Price > PixelGame.Levels[0].SelectMany(c => c).Sum(row => row.Count(ch => ch is 'o' or '?'))));

    private static void FinishLevel(Game g, int coins)
    {
        g.NoMobs();
        for (int i = 0; i < coins; i++) g.Call("AddCoin");
        g.Set("_px", g.Get<int>("_flagCol") * 8.0);
        g.Steps(1);
        Assert.Equal("Clear", g.State);
        g.Steps(140);
        Assert.Equal("Shop", g.State);
    }

    [Fact]
    public void Kalinan_bolum_saklanir_ve_devam_et_oradan_surer() => Sta(() =>
    {
        var save = new GameSave();
        int written = 0;
        var g = new Game(save, () => written++);
        FinishLevel(g, 3);
        Assert.Equal((1, 1, 3), (save.Level, save.Unlocked, save.Coins)); // dükkândayken kapansa da sıradaki bölüm
        Assert.True(written > 0);

        var json = System.Text.Json.JsonSerializer.Serialize(save);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<GameSave>(json)!;
        loaded.Normalize();
        var again = new Game(loaded); // uygulama yeniden açıldı, "Devam et"
        Assert.Equal(("Playing", 1), (again.State, again.Get<int>("_level")));
    });

    [Fact]
    public void Yalnizca_acilan_bolumler_secilir() => Sta(() =>
    {
        var g = new Game(new GameSave { Unlocked = 12, Level = 12 });
        Assert.Equal(12, g.Get<int>("_level"));
        g.Call("EatMushroom");
        g.Tap(Key.P);
        g.Call("OpenSelect");
        Assert.Equal(("Select", 12), (g.State, g.Get<int>("_selectSel")));
        g.Tap(Key.Right); // 13 kilitli: "Geri"
        Assert.Equal(30, g.Get<int>("_selectSel"));
        g.Tap(Key.Enter);
        Assert.Equal(("Paused", 12), (g.State, g.Get<int>("_level"))); // geri: oyun olduğu gibi
        Assert.True(g.Big);

        g.Call("OpenSelect");
        g.Set("_selectSel", 13);
        g.Call("UseLevelSelection");
        Assert.Equal("Select", g.State); // kilitli bölüm açılmaz
        g.Set("_selectSel", 12);
        g.Tap(Key.Up);
        g.Tap(Key.Space);
        Assert.Equal(("Playing", 2, false), (g.State, g.Get<int>("_level"), g.Big));
        Assert.Equal((2, 12), (g.Save.Level, g.Save.Unlocked)); // açılanlar açık kalır
    });

    [Fact]
    public void Ayni_bolumun_altini_bir_turda_iki_kez_kazanilmaz()
    {
        var s = new GameSave();
        s.Finish(0, 10);
        s.Finish(0, 10);
        Assert.Equal(10, s.Coins);
        s.Finish(0, 16); // kaçırdıkları için dönülebilir
        Assert.Equal(16, s.Coins);
        for (int i = 1; i < PixelGame.Levels.Length; i++) s.Finish(i, 0);
        Assert.Equal((0, 29), (s.Level, s.Unlocked));
        s.Finish(0, 16); // yeni tur
        Assert.Equal(32, s.Coins);
    }

    [Fact]
    public void Bozuk_ilerleme_duzeltilir()
    {
        var s = new GameSave { Level = 50, Unlocked = 99, Taken = null! };
        s.Normalize();
        Assert.Equal((29, 29, 0), (s.Level, s.Unlocked, s.Taken.Count));
    }
}
