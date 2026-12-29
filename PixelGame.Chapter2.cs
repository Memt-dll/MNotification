namespace MNotification;

// Chapter 2: ateş mağarası. Çukurlarda lav, lavdan sıçrayan ateş topları ve yaklaşınca düşen sarkıtlar
public sealed partial class PixelGame
{
    /// <summary>Lavdan belirli aralıklarla sıçrayan ateş topu (haritada j).</summary>
    private sealed class Ember { public double X, Y, Vy; public int Wait; }

    /// <summary>Tavandan sarkan kaya (haritada V): altına yaklaşınca titrer ve düşer.</summary>
    private sealed class Stalactite { public double X, Y, Vy; public int Shake; }

    private readonly List<Ember> _embers = new();
    private readonly List<Stalactite> _stalactites = new();

    private const int LavaTop = H - 9;

    /// <summary>Karlı görünüm; ateş mağarasında kar yağmaz.</summary>
    private bool SnowHere => _snowy && !_theme.Lava;

    private void UpdateLavaHazards()
    {
        foreach (var e in _embers)
        {
            if (e.Wait > 0)
            {
                if (--e.Wait == 0) e.Vy = -4.4;
                continue;
            }
            e.Vy += 0.17;
            e.Y += e.Vy;
            if (e.Y > H) { e.Y = H; e.Wait = 70; continue; }
            if (Overlap(_px, _py, PW, PH, e.X + 1, e.Y + 1, 5, 5)) Hurt(fell: false);
        }

        foreach (var s in _stalactites)
        {
            if (s.Shake == 0)
            {
                if (Math.Abs(s.X - _px) < 44) s.Shake = 18;
            }
            else if (s.Shake > 1) s.Shake--;
            else
            {
                s.Vy = Math.Min(s.Vy + 0.2, 4.5);
                s.Y += s.Vy;
            }
            if (Overlap(_px, _py, PW, PH, s.X + 2, s.Y, 4, 7)) Hurt(fell: false);
            int r = Floor((s.Y + 8) / T);
            if (s.Vy > 0 && Solid(Floor((s.X + 4) / T), r))
            {
                Puff(s.X + 2, r * T - 4, 0x8E6A5A);
                s.Y = H * 2; // kırıldı
            }
        }
        _stalactites.RemoveAll(s => s.Y > H + 8);
    }

    private static readonly Dictionary<char, int> RockPal = new() { ['X'] = 0xA07868, ['x'] = 0x6E4A40, ['d'] = 0x4A2C28 };
    private static readonly string[] StalactiteSprite =
    {
        "XXXxxxdd", ".XXxxxd.", ".XXxxxd.", "..XxxdX.", "..Xxxd..", "..Xxd...", "...xd...", "...x....",
    };

    /// <summary>Tavandaki kayalar ve yukarı süzülen kıvılcımlar (yalnızca görüntü).</summary>
    private void DrawCave(int cam)
    {
        for (int x = 0; x < W; x++)
        {
            double hx = x + cam * 0.3;
            int depth = (int)(9 + 4 * Math.Sin(hx * 0.06) + 4 * Math.Abs(Math.Sin(hx * 0.19 + 1)));
            for (int y = 0; y < depth; y++) _pix[y * W + x] = y == depth - 1 ? _theme.HillFar : _theme.HillNear;
        }
        for (int i = 0; i < 26; i++)
        {
            int speed = 2 + i % 3;
            int x = Mod(i * 47 + (int)(4 * Math.Sin((_frame + i * 30) * 0.04)) - cam / 2, W);
            int y = H - Mod(_frame / speed + i * 29, H);
            Put(x, y, i % 3 == 0 ? 0xFFD23F : 0xFF7A2E);
        }
    }

    private void DrawLava(int cam)
    {
        for (int x = 0; x < W; x++)
        {
            int mx = x + cam;
            if (Solid(mx / T, Rows - 1)) continue;
            int top = LavaTop + (int)Math.Round(Math.Sin(mx * 0.35 + _frame * 0.08));
            for (int y = top; y < H; y++)
                _pix[y * W + x] = y == top ? 0xFFF0A0 : y == top + 1 ? 0xFFB52E
                    : Hash(mx / 2, y / 2 + _frame / 24) % 6 == 0 ? 0xFF9A2E : 0xE8421E;
        }
    }

    private void DrawLavaHazards(int cam)
    {
        foreach (var e in _embers)
        {
            int x = (int)e.X - cam;
            if (e.Wait > 0)
            {
                // Sıçramadan önce kabarcıklarla haber verir
                if (e.Wait < 24 && _frame / 4 % 2 == 0) FillRect(x + 1 + _frame / 8 % 2 * 3, LavaTop - 3, 2, 2, 0xFFF0A0);
                continue;
            }
            int y = (int)Math.Round(e.Y);
            DrawSprite(FireSprite, FirePal, x + 1, y + 1, _frame / 3 % 2 == 0, false);
            Put(x + 3, y + (e.Vy < 0 ? 8 : -2), 0xFFB52E);
            Put(x + 2, y + (e.Vy < 0 ? 10 : -4), 0xF0441E);
        }
        foreach (var s in _stalactites)
        {
            int shake = s.Shake > 1 ? _frame / 2 % 2 * 2 - 1 : 0;
            DrawSprite(StalactiteSprite, RockPal, (int)s.X - cam + shake, (int)Math.Round(s.Y), false, false);
        }
    }

    // ================================================================ bölümler

    private static string[][][] Chapter2()
    {
        const string g20 = "####################", g24 = "########################";

        // Başlangıçlar
        string[] s1 = C("......M=?...........", "", "", ".@...........g......", g20);
        string[] s2 = C("......=M=...........", "", "", ".@........g..^^.....", g20);
        string[] s3 = C("......?M?...........", "", "", ".@.........h...g....", g20);
        // Lav çukurları
        string[] pit4 = C("....oo..............", "", "", "......j......g......", "####....############");
        string[] pit5 = C("....ooo.........", "", "", "......j......^^.", "####.....#######");
        string[] pit6 = C(".....oo...........", "", "", "......j...........", "####......########");
        // Sarkıtlar
        string[] drip = C("......XX......XX....", "......V.......V.....", "", "", "........oo..........", "", "", "..........g.........", g20);
        string[] drip2 = C("....XX..XX..XX..XX..", "....V...V....V...V..", "", "", "", "", "", ".......^^......^^...", g20);
        // Lav üstünde platformlar
        string[] isle = C("..........ooo.........", "", ".........XXXX.........", "", "......j.......j.......", "####...........#######");
        string[] isles2 = C(".......o......m......", "", "......XXX....XXX.....", "", "....j......j.....j...", "##.................##");
        string[] narrow = C("......o.....m.....o.....", "", "......XX....XX....XX....", "", "....j.....j.....j.......", "##....................##");
        string[] steps = C("..........omo...........", "", "..........XXX...........", "", "....XX..........XX......", "", "........j.....j.........", "##....................##");
        string[] hops = C("......h.......h.......", "......XXXXX...XXXXX.....", "", "....j.......j......j....", "##..................####");
        string[] dripIsle = C("......XX......XX......", "......V.......V.......", "", "......o........m......", "", ".....XXXX....XXXX.....", "", "...j......j......j....", "##..................##");
        string[] stair = C(".................om.....", "................XXX.....", "", "..........XX............", "", ".....XX.................", "........j.....j.....j...", "###..................###");
        string[] bridge = C(".......h.....h......", ".....XXXXXXXXX......", "", "", "###.............####");
        // Dikenler ve dar geçitler
        string[] pillars = C(".........h..........", "...XX^^^^XXX^^^^XX..", "...XXXXXXXXXXXXXXX..", g20);
        string[] tunnel = C("XXXXXXXXXXXXXXXXXXXXXX", "XXXXXXXXXXXXXXXXXXXXXX", "", "", "..........oo..........", "", "", "....^^...h...^^...g...", "######################");
        string[] gaunt = C("..^^...^^...^^...h....", "######################");
        string[] gaunt3 = C("...^^^....^^^....^^^....", g24);
        string[] coins = C("..=?=.......=?=.....", "", "", ".......^^....g...g..", g20);
        // Bitişler
        string[] f0 = C("...............F....", "", "", "......XX............", "....XXXX............", "..XXXXXX..g.........", g20);
        string[] f1 = C("................F...", "", "", "", "....XX..............", "....XX^^^...h.......", g20);
        string[] f2 = C("...................F....", "", "", ".............X..........", "...........XXX..........", ".....h...XXXXX....g.....", g24);
        string[] f3 = C("....XX....XX........", "....V.....V.........", "................F...", "", "", "", "", ".....g......h.......", g20);

        return new[]
        {
            new[] { s1, pit4, drip, isle, coins, f0 },
            new[] { s2, isles2, drip, pit5, pillars, f1 },
            new[] { s1, pit5, tunnel, isle, drip2, f3 },
            new[] { s3, bridge, narrow, gaunt, pit6, f0 },
            new[] { s2, dripIsle, coins, steps, drip2, f1 },
            new[] { s1, hops, gaunt3, pit6, pillars, drip, f2 },
            new[] { s3, stair, tunnel, narrow, gaunt, dripIsle, f3 },
            new[] { s2, pit6, isles2, pillars, drip2, hops, gaunt3, f1 },
            new[] { s3, narrow, drip2, stair, bridge, gaunt3, steps, tunnel, f3 },
            new[] { s2, dripIsle, gaunt3, hops, pillars, narrow, drip2, stair, pit6, f2 },
        };
    }

    /// <summary>Kızıldan mora, sonda kor rengine dönen mağara renkleri.</summary>
    private static Theme[] Chapter2Themes()
    {
        static Theme Cave(int top, int bottom, int far, int near, int edge, int stone, int dark, bool bricks, int flag) =>
            new(top, bottom, top, bottom, far, near, edge, dark, stone, dark, false, bricks, flag, Lava: true);
        return new[]
        {
            Cave(0x1C0C10, 0x7A2A18, 0x4A2020, 0x301418, 0xD08050, 0x6A4038, 0x482A26, false, 0xFFD23F),
            Cave(0x1A0E08, 0x8A3C12, 0x55301A, 0x381E10, 0xE0A050, 0x70482E, 0x4C301E, false, 0x2BB3A3),
            Cave(0x140A18, 0x6A2038, 0x40203C, 0x2A1428, 0xC07090, 0x5E3E54, 0x402838, true, 0xFFD23F),
            Cave(0x1E0A06, 0x9A3010, 0x5A2414, 0x3A160E, 0xF08040, 0x5E3428, 0x40221A, false, 0x8E44C8),
            Cave(0x100C1C, 0x50284A, 0x34244A, 0x221832, 0xA080D0, 0x4E4468, 0x342C48, true, 0xF28C28),
            Cave(0x180806, 0xA84810, 0x603010, 0x3E1E0A, 0xFFB050, 0x6A3E22, 0x482814, false, 0x3C7DE8),
            Cave(0x0C1014, 0x5A2E22, 0x2E3840, 0x1E262C, 0x90A8B0, 0x4C5860, 0x323C42, true, 0xE84855),
            Cave(0x20060A, 0x8A1820, 0x54141E, 0x380C14, 0xE86060, 0x5C2A30, 0x3E1A20, false, 0xFFD23F),
            Cave(0x0E0812, 0x74301A, 0x3A2030, 0x26141E, 0xC89068, 0x4A3840, 0x30242A, true, 0x2BB3A3),
            Cave(0x080406, 0xB03008, 0x40100C, 0x280808, 0xFF9040, 0x3A2A2C, 0x241A1C, true, 0xFFFFFF),
        };
    }
}
