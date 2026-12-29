using static MNotification.Services.Loc;

namespace MNotification;

// Her Chapter'ın son bölümünün sonundaki canavar. Ateş, bıçak ya da üstüne zıplama can götürür; yenilince bayrak çıkar
public sealed partial class PixelGame
{
    private enum BossAct { Walk, Warn, Charge, Jump, Shoot, Rain }

    private sealed class Boss
    {
        public double X, Y, Vx, Vy;
        public int Kind, Hp, Timer, Flash, Dying, Turn;
        public bool Awake;
        public BossAct Act = BossAct.Walk, Next;
    }

    /// <summary>Canavarın Chapter'a göre zorluğu.</summary>
    /// <param name="Rest">İki saldırı arası yürüme süresi.</param>
    /// <param name="Warn">Saldırmadan önce titreyerek haber verme süresi.</param>
    /// <param name="ShroomWait">Küçük tilkiye yeni mantar düşene kadar geçen süre.</param>
    private sealed record BossKind(string Name, int Hp, double Walk, double Charge, int Rest, int Warn, int ShroomWait, BossAct[] Attacks);

    private static readonly BossKind[] BossKinds =
    {
        new("Dev Böcek", 8, 0.4, 1.3, 150, 50, 240, new[] { BossAct.Charge }),
        new("Lav Golemi", 12, 0.5, 1.5, 115, 40, 300, new[] { BossAct.Shoot, BossAct.Jump }),
        new("Gök Ejderhası", 16, 0.6, 1.8, 90, 32, 360, new[] { BossAct.Shoot, BossAct.Jump, BossAct.Rain, BossAct.Charge }),
    };

    private const int BossW = 24, BossH = 20, ArenaCols = W / T, FloorY = 64;
    /// <summary>Darbe yiyen canavar bu kadar kare yeni darbe almaz.</summary>
    private const int BossFlash = 40;

    private Boss? _boss;
    private int _bossAttack, _shroomT;
    private bool _arena;        // meydana girildi: kamera sabit, geri dönüş kapalı
    private bool _bossReached;  // yanınca bölüm başından değil canavardan sürer
    private int _bossCoins, _bossScore;
    private readonly List<Shot> _bossShots = new();

    private int ArenaCol => _cols - ArenaCols;

    /// <summary>Chapter'ın son bölümünde bitiş parçasının yerine canavarın meydanı gelir (tam bir ekran genişliğinde).</summary>
    private static string[][] WithBoss(string[][] chunks, int level) => (level + 1) % LevelsPerChapter != 0 ? chunks
        : chunks[..^1].Append(C("..........................F...", "", "", "", "", "......................B.......", new string('#', ArenaCols))).ToArray();

    private void ResetBoss()
    {
        _boss = null;
        _bossShots.Clear();
        _arena = false;
        _bossAttack = 0;
    }

    /// <summary>Canavara yenilince: toplananlar durur, dövüş baştan başlar.</summary>
    private void BackToBoss()
    {
        _px = (ArenaCol + 2) * T;
        _py = FloorY - PH;
        _safeX = _px;
        _safeFeet = FloorY;
        _coins = _bossCoins;
        _score = _bossScore;
        _cam = _lastCam = ArenaCol * T;
    }

    private void WakeBoss(Boss b)
    {
        b.Awake = _arena = _bossReached = true;
        b.Timer = BossKinds[b.Kind].Rest;
        b.Vx = -BossKinds[b.Kind].Walk;
        _bossCoins = _coins;
        _bossScore = _score;
        _shroomT = 60; // küçük geldiyse ilk mantar hemen düşer
        _mobs.Clear();
        for (int r = 0; r < FloorY / T; r++) _map[r, ArenaCol] = 'X';
        Banner(L(BossKinds[b.Kind].Name) + "!", 60);
    }

    private void UpdateBoss()
    {
        if (_boss is not { } b) return;
        if (!b.Awake)
        {
            if (_px < (ArenaCol + 2) * T) return;
            WakeBoss(b);
        }
        if (b.Dying > 0) { UpdateBossDeath(b); return; }

        var kind = BossKinds[b.Kind];
        if (b.Flash > 0) b.Flash--;
        DropMushroom(b, kind);
        bool angry = b.Kind > 0 && b.Hp * 2 <= kind.Hp; // canı yarıya inince hızlanır
        double toPlayer = _px + PW / 2.0 - (b.X + BossW / 2.0);
        double left = (ArenaCol + 1) * T, right = _cols * T - BossW;

        switch (b.Act)
        {
            case BossAct.Walk:
                // İlk canavar duvardan duvara gidip gelir; diğerleri arada bir oyuncuya döner
                if (b.Kind > 0 && --b.Turn <= 0) { b.Turn = 50; b.Vx = toPlayer < 0 ? -kind.Walk : kind.Walk; }
                if (--b.Timer <= 0)
                {
                    b.Act = BossAct.Warn;
                    b.Next = kind.Attacks[_bossAttack++ % kind.Attacks.Length];
                    b.Timer = kind.Warn;
                    b.Vx = 0;
                }
                break;
            case BossAct.Warn:
                if (--b.Timer <= 0) StartAttack(b, kind, toPlayer);
                break;
            case BossAct.Charge:
                if (--b.Timer <= 0 || b.X <= left && b.Vx < 0 || b.X >= right && b.Vx > 0) Rest();
                break;
            case BossAct.Jump:
                b.Vy = Math.Min(b.Vy + 0.2, 4.5);
                break;
            case BossAct.Shoot or BossAct.Rain:
                if (--b.Timer <= 0) Rest();
                break;
        }

        b.X += b.Vx;
        if (b.X < left) { b.X = left; b.Vx = Math.Abs(b.Vx); }
        if (b.X > right) { b.X = right; b.Vx = -Math.Abs(b.Vx); }
        b.Y += b.Vy;
        if (b.Y >= FloorY - BossH)
        {
            b.Y = FloorY - BossH;
            if (b.Act == BossAct.Jump && b.Vy > 0)
            {
                Puff(b.X + 2, FloorY - 4, 0xD8CCB8);
                Puff(b.X + BossW - 4, FloorY - 4, 0xD8CCB8);
                if (b.Kind == 2) // yere inince iki yana dalga
                {
                    BossShoot(b.X - 2, FloorY - 6, -1.5, 0);
                    BossShoot(b.X + BossW - 3, FloorY - 6, 1.5, 0);
                }
                Rest();
            }
            b.Vy = 0;
        }

        TouchBoss(b);
        UpdateBossShots();

        void Rest()
        {
            b.Act = BossAct.Walk;
            b.Timer = angry ? kind.Rest * 2 / 3 : kind.Rest;
            b.Turn = 50;
            b.Vx = toPlayer < 0 ? -kind.Walk : kind.Walk;
        }
    }

    private void StartAttack(Boss b, BossKind kind, double toPlayer)
    {
        int dir = toPlayer < 0 ? -1 : 1;
        b.Act = b.Next;
        switch (b.Act)
        {
            case BossAct.Charge:
                b.Vx = dir * kind.Charge;
                b.Timer = 120;
                break;
            case BossAct.Jump:
                b.Vy = -4;
                b.Vx = Math.Clamp(toPlayer / 40, -1.8, 1.8);
                break;
            case BossAct.Shoot:
                double x = dir < 0 ? b.X : b.X + BossW - 5;
                BossShoot(x, FloorY - 10, dir * 1.5, 0);
                if (b.Kind == 2) BossShoot(x, FloorY - 18, dir * 1.2, -0.9); // yukarı giden: yakından atlamayı zorlaştırır
                b.Timer = 30;
                break;
            case BossAct.Rain:
                foreach (int off in new[] { -44, 0, 44 })
                {
                    double at = Math.Clamp(_px + off, (ArenaCol + 1) * T, (_cols - 1) * T);
                    _stalactites.Add(new Stalactite { X = at, Y = 0, Shake = 40 });
                }
                b.Timer = 50;
                break;
        }
    }

    private void BossShoot(double x, double y, double vx, double vy) => _bossShots.Add(new Shot { X = x, Y = y, Vx = vx, Vy = vy });

    private void UpdateBossShots()
    {
        foreach (var s in _bossShots)
        {
            s.X += s.Vx;
            s.Y += s.Vy;
            if (Solid(Floor((s.X + 2) / T), Floor((s.Y + 2) / T))) { s.Life = 0; Puff(s.X, s.Y, 0xFF9A2E); }
            else if (s.Y < -8) s.Life = 0;
            else if (Overlap(_px, _py, PW, PH, s.X + 1, s.Y + 1, 3, 3)) { s.Life = 0; Hurt(fell: false); }
        }
        _bossShots.RemoveAll(s => s.Life <= 0);
    }

    private void TouchBoss(Boss b)
    {
        if (_state != State.Playing || !Overlap(_px, _py, PW, PH, b.X + 3, b.Y + 2, BossW - 6, BossH - 2)) return;
        if (_pvy > 0 && _pvy > b.Vy && _py + PH - b.Y < 10)
        {
            DamageBoss(2);
            _pvy = _jumpHeld ? -4.4 : -3.2;
            _jumping = _jumpHeld;
            _pvx = _px + PW / 2.0 < b.X + BossW / 2.0 ? -1.7 : 1.7;
        }
        else Hurt(fell: false);
    }

    /// <summary>Ateş ya da bıçak canavara değdi mi.</summary>
    private bool HitBoss(double x, double y, double w, double h)
    {
        if (_boss is not { Awake: true, Dying: 0 } b || !Overlap(x, y, w, h, b.X + 2, b.Y + 1, BossW - 4, BossH - 1)) return false;
        DamageBoss(1);
        return true;
    }

    private void DamageBoss(int by)
    {
        if (_boss is not { Dying: 0, Flash: 0 } b) return;
        b.Hp -= by;
        b.Flash = BossFlash;
        _score += 100 * by;
        if (b.Hp > 0) return;
        b.Hp = 0;
        b.Dying = 90;
        _bossShots.Clear();
        _stalactites.Clear();
        _score += 2000 * (b.Kind + 1);
        Banner(L("Canavar yenildi!"), 80);
    }

    private void UpdateBossDeath(Boss b)
    {
        b.Y = Math.Min(b.Y + 2, FloorY - BossH);
        if (b.Dying % 8 == 0)
            Puff(b.X + _rnd.Next(BossW - 4), b.Y + _rnd.Next(BossH - 4), b.Dying % 16 == 0 ? 0xFFD23F : 0xFF7A2E);
        if (--b.Dying > 0) return;
        _boss = null; // bayrak ortaya çıkar
        Puff(PoleX, _flagRow * T + 4, 0xFFE3A0);
    }

    /// <summary>Tilki küçükse ara ara yukarıdan mantar düşer: büyüyüp canavara ateş edebilsin.</summary>
    private void DropMushroom(Boss b, BossKind kind)
    {
        if (_big || _shrooms.Count > 0 || --_shroomT > 0) return;
        _shroomT = kind.ShroomWait;
        // Canavarın uzağına, oyuncunun yakınına
        int away = _px < b.X + BossW / 2.0 ? -1 : 1;
        double x = Math.Clamp(_px + away * 24, (ArenaCol + 2) * T, (_cols - 3) * T);
        _shrooms.Add(new Shroom { X = x, Y = 0, Vx = -away * 0.4, Vy = 0 });
    }

    // ================================================================ çizimler

    // Canavarlar önden görünür: yalnızca sol yarıları yazılıdır, sağ yarı aynadır
    private static readonly (Dictionary<char, int> Pal, string[] Half)[] BossSprites =
    {
        (new() { ['P'] = 0x8E44C8, ['p'] = 0x5E2A8A, ['L'] = 0xC08AEE, ['W'] = 0xFFFFFF, ['K'] = 0x15101C, ['Y'] = 0xFFD23F }, new[]
        {
            "...Y........",
            "....K.......",
            ".....K..PPPP",
            "......PPPPPP",
            "....PPPLLPPP",
            "...PPLLPPPPp",
            "..PPLPPPPPPp",
            "..PPPPPPPPPp",
            ".PPPPPPPPPPp",
            ".PKKKPPPPPPP",
            ".PPWKKKPPPPP",
            ".PPWWWKPPPPP",
            ".PPWWKKPPPPP",
            ".pPPWWWPPPPP",
            "..pPPPPPKKKK",
            "..ppPPPKWKWK",
            "...pppPPKKKK",
            "....ppppPPPP",
            "...KK..KK.pp",
            "..KKK.KKK...",
        }),
        (new() { ['X'] = 0xB08878, ['x'] = 0x7E5648, ['d'] = 0x3E221E, ['K'] = 0x1A0C0A, ['O'] = 0xFF7A2E, ['Y'] = 0xFFE070 }, new[]
        {
            "......dXXXXX",
            ".....dXXxxxx",
            ".....dXxxxxx",
            ".....dxKKxxx",
            ".....dxYYKxx",
            ".....dxOYYxx",
            "......dxxxxx",
            "..ddd.dxKYKY",
            ".dXXXddxxKKK",
            ".dXxxxddxxxx",
            "dXxxxxxdXxOx",
            "dXxxOxxdxxOO",
            "dxxOYxxdxxOY",
            "dxxxOxddxxxO",
            ".dxxxd.dxxxx",
            ".dXXxd.ddxxx",
            "dXXxxd.dXxdd",
            "dxxxxd.dxxd.",
            ".dddd.dXxxd.",
            "......ddddd.",
        }),
        (new()
        {
            ['G'] = 0x2FB08C, ['g'] = 0x17644F, ['L'] = 0x8EE8C4, ['Y'] = 0xFFD23F, ['y'] = 0xC8901A, ['K'] = 0x10141C,
            ['R'] = 0xFF4A3D, ['W'] = 0xFFFFFF, ['B'] = 0xF6E2A8, ['b'] = 0xD0B070,
        }, new[]
        {
            "........Y...",
            "G......YY...",
            "GG.....Yy..G",
            "GgG....yGGGG",
            "GgGG...GGGGG",
            "GgLGG.GGGGGG",
            "GgLLGGGKKGGG",
            "GgLLgGGRWKGG",
            "GgLLgGGGRRGG",
            ".GgLLgGGGGGG",
            ".GgLLggGGWgg",
            "..GgLLgGKKKK",
            "..GgL.ggWKWK",
            "...G...gKKKK",
            "....G..gBBBB",
            "......gGbbbb",
            "......GGBBBB",
            ".....GGGbbbb",
            ".....GGggBBB",
            "....YYY.gggg",
        }),
    };

    private static readonly Dictionary<char, int> BoltPal = new() { ['R'] = 0x2A6AE8, ['Y'] = 0x7EC8FF, ['W'] = 0xFFFFFF };

    private void DrawBoss(int cam)
    {
        foreach (var s in _bossShots)
            DrawSprite(FireSprite, _theme.Lava ? FirePal : BoltPal, (int)Math.Round(s.X) - cam, (int)Math.Round(s.Y), _frame / 3 % 2 == 0, false);
        if (_boss is not { } b) return;

        int x = (int)Math.Round(b.X) - cam, y = (int)Math.Round(b.Y);
        if (b.Act == BossAct.Warn || b.Dying > 0) x += _frame / 2 % 2 * 2 - 1;
        else if (b.Awake && b.Act is BossAct.Walk or BossAct.Charge) y -= _frame / 8 % 2; // yürürken sallanır
        bool white = (b.Flash > BossFlash - 12 || b.Dying > 0) && _frame / 3 % 2 == 0;
        bool red = b.Act == BossAct.Warn && _frame / 4 % 2 == 0;
        var (pal, half) = BossSprites[b.Kind];
        for (int r = 0; r < half.Length; r++)
            for (int c = 0; c < BossW / 2; c++)
            {
                if (!pal.TryGetValue(half[r][c], out int col)) continue;
                if (white) col = 0xFFFFFF;
                else if (red) col = Lerp(col, 0xFF3020, 0.35);
                Put(x + c, y + r, col);
                Put(x + BossW - 1 - c, y + r, col);
            }

        if (!b.Awake) return;
        // Can çubuğu zeminin içinde: oyunu ve göstergeleri örtmez
        const int bw = 100, bx = (W - bw) / 2, by = 70;
        FillRect(bx - 1, by - 1, bw + 2, 6, 0x101018);
        FillRect(bx, by, bw, 4, 0x4A2028);
        FillRect(bx, by, bw * b.Hp / BossKinds[b.Kind].Hp, 4, 0xE84855);
        FillRect(bx, by, bw * b.Hp / BossKinds[b.Kind].Hp, 1, 0xFF9A9A);
    }
}
