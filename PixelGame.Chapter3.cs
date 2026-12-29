namespace MNotification;

// Chapter 3: gök kalesi. Basınca dökülen bulutlar, havada salınan yarasalar ve düşen sarkıtlar
public sealed partial class PixelGame
{
    /// <summary>Basılan bulut (haritada ~): titrer, dökülür, bir süre sonra yerine gelir.</summary>
    private sealed class Crumble { public int C, R, Time; }

    private const int CrumbleFall = 34, CrumbleBack = 190;
    private readonly List<Crumble> _crumbles = new();

    /// <summary>Yaratıkların hızını belirler: Chapter 2'nin başında durur, Chapter 3'te yeniden artar.</summary>
    private static double Toughness(int level) => Math.Min(level, 12) + Math.Max(0, level - 19) * 0.5;

    private void UpdateCrumbles()
    {
        if (_onGround)
        {
            int r = Floor((_py + PH + 0.5) / T);
            for (int c = Floor(_px / T); c <= Floor((_px + PW - 0.001) / T); c++)
                if (r is >= 0 and < Rows && c >= 0 && c < _cols && _map[r, c] == '~' && !_crumbles.Exists(k => k.C == c && k.R == r))
                    _crumbles.Add(new Crumble { C = c, R = r });
        }
        foreach (var k in _crumbles)
        {
            k.Time++;
            if (k.Time == CrumbleFall)
            {
                _map[k.R, k.C] = '.';
                Puff(k.C * T + 2, k.R * T + 2, 0xE8F2FF);
            }
            else if (k.Time >= CrumbleBack && !Overlap(_px, _py, PW, PH, k.C * T, k.R * T, T, T))
            {
                _map[k.R, k.C] = '~';
                k.Time = -1;
            }
        }
        _crumbles.RemoveAll(k => k.Time < 0);
    }

    private int CrumbleShake(int c, int r) =>
        _crumbles.Exists(k => k.C == c && k.R == r) ? _frame / 2 % 2 * 2 - 1 : 0;

    private void DrawCloudTile(int c, int sx, int sy)
    {
        for (int y = 0; y < T; y++)
            for (int x = 0; x < T; x++)
            {
                int bump = Hash(c * 4 + x / 2, 3) % 3;
                if (y > 7 - bump) continue; // altı dalgalı
                Put(sx + x, sy + y, y < 2 ? 0xFFFFFF : y > 4 ? 0x8FB4DC : (x + y) % 5 == 0 ? 0xB4D0EC : 0xDCEBFA);
            }
    }

    private static readonly Dictionary<char, int> BatPal = new()
    {
        ['V'] = 0x5A3A8E, ['v'] = 0x34205A, ['R'] = 0xFF5040, ['W'] = 0xFFFFFF,
    };
    private static readonly string[][] BatFrames =
    {
        new[] { "V......V", "VV.VV.VV", "VVVVVVVV", ".VRVVRV.", "..VVVV..", "..WvvW..", "...vv..." },
        new[] { "........", "..V..V..", "..VVVV..", ".VRVVRV.", "VVVVVVVV", "VvWvvWvV", "v..vv..v" },
    };

    // ================================================================ bölümler

    private static string[][][] Chapter3()
    {
        const string g20 = "####################", g24 = "########################";

        // Başlangıçlar
        string[] s1 = C("......M=?...........", "", "", ".@.........g....g...", g20);
        string[] s2 = C(".......=M=..........", "", "", ".@.......^^....h....", g20);
        string[] s3 = C("......?M?......k....", "", "", ".@.........^^^...g..", g20);
        // Bulutlar
        string[] cloud = C("......oo...oo.......", "", "......~~~..~~~......", "", "####.............###");
        string[] cloud2 = C("..........k.....k..........", "............oo.............", "", "......~~....~~....~~.......", "", "###....................####");
        string[] cloudUp = C(".................ooo....", "................~~~.....", "", "..........~~............", "", ".....~~.................", "", "###..................###");
        string[] cloud3 = C("..................oo......", "", ".........k........~~......", "............~~.....k......", "......~~..................", "", "###...................####");
        string[] cloudMix = C("..........k.........", "..........oo........", "", "..........~~........", "", "..h...............g.", "#####..........#####");
        // Yarasalar
        string[] bats = C("......k.......k.....", "", "", "....^^......^^...g..", g20);
        string[] bats3 = C("....k.....k.....k.......", "", "", "...^^^...^^^...^^^...h..", g24);
        string[] pit = C("....oo..k...........", "", "", "..............g..g..", "####.....###########");
        string[] pit6 = C(".....ooo..k.........", "", "", "..............^^....", "####......##########");
        string[] isles = C(".........k.....k........", "......o...........o.....", "", "......XX....XX....XX....", "", "", "##....................##");
        string[] isles3 = C("...............k..........", "..........oo..............", "..........XX........o.....", "................~~........", ".....~~..............XX...", "", "##......................##");
        // Sarkıtlar
        string[] drip = C("......XX......XX....", "......V.......V.....", "", "", "", "", "", "....^^.....^^....g..", g20);
        string[] drip2 = C("...XX..XX...XX..XX..", "...V....V...V....V..", "", "", "", "", "", ".......^^^.....^^...", g20);
        string[] dripCloud = C(".....XX.....XX......", ".....V.......V......", "", "", "........oo..........", "", "......~~~..~~~......", "", "####.............###");
        // Dikenler ve dar geçitler
        string[] pillars = C(".........h..........", "...XX^^^^XXX^^^^XX..", "...XXXXXXXXXXXXXXX..", g20);
        string[] pillars2 = C(".........k.............", "", "...XX.....XX.....XX....", "...XX^^^^^XX^^^^^XX....", "#######################");
        string[] tunnel = C("XXXXXXXXXXXXXXXXXXXXXX", "XXXXXXXXXXXXXXXXXXXXXX", "XXXXXXXXXXXXXXXXXXXXXX", "", ".........oo...........", "", "", "....^^...g...^^..g....", "######################");
        string[] gaunt = C("..^^^...^^^...^^^...h...", g24);
        // Bitişler
        string[] f0 = C("...............F....", "", "", "......XX............", "....XXXX............", "..XXXXXX..g...g.....", g20);
        string[] f1 = C("................F...", "", ".........k..........", "", "....XX..............", "....XX^^^^..h.......", g20);
        string[] f2 = C("....XX....XX........", "....V.....V.........", "................F...", "", "", "", "", "......^^....h.......", g20);

        return new[]
        {
            new[] { s1, cloud, bats, pit, drip, f0 },
            new[] { s2, pit, cloud, drip, isles, bats, f1 },
            new[] { s1, cloud2, bats, tunnel, pit6, pillars, f0 },
            new[] { s3, isles, drip2, cloudMix, gaunt, cloud, f2 },
            new[] { s2, cloudUp, pillars2, pit6, dripCloud, bats3, f1 },
            new[] { s3, cloud3, tunnel, isles, drip2, cloudMix, gaunt, f2 },
            new[] { s2, isles3, bats3, cloud2, pillars, dripCloud, pit6, f1 },
            new[] { s3, cloudUp, gaunt, cloud3, drip2, pillars2, isles, tunnel, f2 },
            new[] { s3, isles3, bats3, dripCloud, cloud2, pillars2, pit6, cloudUp, gaunt, f2 },
            new[] { s3, cloud3, pillars2, isles3, drip2, bats3, cloudUp, tunnel, dripCloud, gaunt, f2 },
        };
    }

    /// <summary>Şafaktan fırtınaya, sonda yıldızlı geceye dönen gök.</summary>
    private static Theme[] Chapter3Themes()
    {
        static Theme Sky(int top, int bottom, int far, int near, int edge, int stone, int dark, bool night, int flag) =>
            new(top, bottom, top, Lerp(bottom, 0xFFFFFF, 0.2), far, near, edge, dark, stone, dark, night, true, flag);
        return new[]
        {
            Sky(0x6A8EE0, 0xFFD8C0, 0xC8B8E0, 0xA898CC, 0xF0E0B0, 0xB0A0A8, 0x807080, false, 0xE84855),
            Sky(0x4A9AE8, 0xD8F4FF, 0xB8D4F0, 0x90B4DC, 0xE8F0FF, 0x98A8C0, 0x68789A, false, 0xF28C28),
            Sky(0x3080C8, 0xA8E8E0, 0x88C0D0, 0x60A0B8, 0xC8F0E0, 0x78A0A0, 0x507478, false, 0x8E44C8),
            Sky(0xD06080, 0xFFC890, 0xC88098, 0xA06080, 0xFFD890, 0xA07880, 0x704E5C, false, 0x3C7DE8),
            Sky(0x8048A0, 0xF0A0A8, 0x9868A8, 0x704888, 0xE8B0D0, 0x806890, 0x584468, false, 0xFFD23F),
            Sky(0x485870, 0x98A8B8, 0x687890, 0x4C5C74, 0xB0C0D0, 0x68788C, 0x485468, false, 0xE84855),
            Sky(0x303C58, 0x707C98, 0x4C5874, 0x38425C, 0x90A0C0, 0x545F7C, 0x38405A, false, 0xFFD23F),
            Sky(0x101840, 0x404890, 0x303870, 0x202850, 0x90A0F0, 0x4C5488, 0x343A64, true, 0x2BB3A3),
            Sky(0x180C38, 0x602C78, 0x3C2060, 0x281444, 0xD090F0, 0x5C4078, 0x3E2A56, true, 0xF28C28),
            Sky(0x04040C, 0x281C48, 0x181230, 0x0E0A20, 0xF0D070, 0x3C3854, 0x26223A, true, 0xFFFFFF),
        };
    }
}
