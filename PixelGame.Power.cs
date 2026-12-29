using MNotification.Services;

namespace MNotification;

// Mantarla büyüme, ateş, bıçak ve tilkinin (kıyafetleriyle) çizimi
public sealed partial class PixelGame
{
    // Büyükken de iki karelik (16 piksel) aralıklardan geçebilmeli; 1 piksel pay, zıplayarak girebilmek için
    private const int SmallH = 12, BigH = 15;

    /// <summary>Kutudan çıkan, yerde ilerleyen mantar.</summary>
    private sealed class Shroom { public double X, Y, Vx = 0.6, Vy = -2.2; }

    private sealed class Shot { public double X, Y, Vx, Vy; public int Life = 80; }

    private readonly List<Shroom> _shrooms = new();
    private readonly List<Shot> _shots = new();
    private bool _big;
    private int _cooldown, _slash;

    /// <summary>Tilkinin boyu: mantar yiyince uzar.</summary>
    private int PH => _big ? BigH : SmallH;

    // ================================================================ mantar

    private void EatMushroom()
    {
        _score += 500;
        if (_big) return;
        _big = true;
        _py -= BigH - SmallH; // ayaklar yerinde kalır
        // Havada, tavanın hemen altında büyürse kafası taşın içinde kalmasın
        int head = Floor(_py / T);
        if (Solid(Floor(_px / T), head) || Solid(Floor((_px + PW - 0.001) / T), head)) _py = (head + 1) * T;
        Puff(_px + 1, _py + 6, 0xFFE3A0);
    }

    /// <summary>
    /// Darbe: büyükse küçülür ve kısa süre dokunulmaz olur (çukurdaysa son sağlam zemine döner);
    /// küçükse bölüm baştan başlar.
    /// </summary>
    private void Hurt(bool fell)
    {
        if (_state != State.Playing || (_invuln > 0 && !fell)) return;
        if (!_big) { Die(); return; }
        _big = false;
        _py += BigH - SmallH;
        if (fell) { BackToSafeGround(); return; }
        _invuln = 120;
        _jumping = false;
        _pvx = _faceLeft ? 1.2 : -1.2;
        _pvy = -2.4;
        _stun = 14;
    }

    private void BackToSafeGround()
    {
        _px = _safeX;
        _py = _safeFeet - PH;
        _pvx = _pvy = 0;
        _coyote = _jumpBuf = 0;
        _jumping = false;
        _invuln = 120;
        _stun = 30; // yön tuşu basılıyken hemen yeniden düşmesin
    }

    private void UpdateShrooms()
    {
        foreach (var s in _shrooms)
        {
            s.Vy = Math.Min(s.Vy + 0.2, 4);
            double vx = s.Vx;
            s.X += s.Vx;
            if (CollideX(ref s.X, ref s.Vx, s.Y, 8, 8)) s.Vx = -vx;
            s.Y += s.Vy;
            CollideY(ref s.Y, ref s.Vy, s.X, 8, 8, out _, out _);
        }
        // Kutudan çıkarken (yükselirken) hemen yenmesin
        if (_shrooms.RemoveAll(s => s.Vy >= 0 && Overlap(_px, _py, PW, PH, s.X, s.Y, 8, 8)) > 0) EatMushroom();
        _shrooms.RemoveAll(s => s.Y > H + 8);
    }

    // ================================================================ saldırı

    /// <summary>Boşluk: büyükken ateş topu atar; bıçak takılıysa önündekini keser.</summary>
    private void Attack()
    {
        if (_stun > 0 || _cooldown > 0) return;
        bool knife = Save.Knife;
        if (knife) _slash = 12;
        if (_big && _shots.Count < 3)
            _shots.Add(new Shot { X = _faceLeft ? _px - 4 : _px + PW - 1, Y = _py + 6, Vx = _faceLeft ? -3 : 3, Vy = 0.5 });
        else if (!knife) return;
        _cooldown = 14;
    }

    private void UpdateAttacks()
    {
        if (_cooldown > 0) _cooldown--;
        if (_slash > 0)
        {
            _slash--;
            HitMob(_faceLeft ? _px - 11 : _px + PW, _py - 2, 11, PH + 2, _faceLeft);
        }
        foreach (var s in _shots)
        {
            s.Life--;
            s.X += s.Vx;
            if (Solid(Floor((s.X + 2) / T), Floor((s.Y + 2) / T))) { s.Life = 0; Puff(s.X, s.Y, 0xFF9A2E); continue; }
            s.Vy = Math.Min(s.Vy + 0.22, 3);
            s.Y += s.Vy;
            int feet = Floor((s.Y + 5) / T);
            if (s.Vy > 0 && Solid(Floor((s.X + 2) / T), feet)) { s.Y = feet * T - 5; s.Vy = -1.9; } // yerde seker
            if (HitMob(s.X, s.Y, 5, 5, s.Vx < 0)) { s.Life = 0; Puff(s.X, s.Y, 0xFF9A2E); }
        }
        _shots.RemoveAll(s => s.Life <= 0 || s.X < _cam - 8 || s.X > _cam + W + 8 || s.Y > H);
    }

    /// <summary>Alandaki ilk yaratığı devirir ya da canavarın canını azaltır.</summary>
    private bool HitMob(double x, double y, double w, double h, bool toLeft)
    {
        if (HitBoss(x, y, w, h)) return true;
        foreach (var m in _mobs)
        {
            if (m.Dead || !m.Awake || !Overlap(x, y, w, h, m.X, m.Y, 8, 8)) continue;
            m.Dead = m.Flipped = true;
            m.Vy = -2.4;
            m.Vx = toLeft ? -0.8 : 0.8;
            _score += 200;
            return true;
        }
        return false;
    }

    private void Puff(double x, double y, int color)
    {
        for (int i = 0; i < 4; i++)
            _bits.Add(new Bit { X = x, Y = y, Vx = i % 2 == 0 ? -0.8 : 0.8, Vy = i < 2 ? -1.6 : -0.6, Color = color, Life = 14 });
    }

    // ================================================================ çizimler

    private static readonly Dictionary<char, int> ShroomPal = new()
    {
        ['R'] = 0xE8323C, ['r'] = 0xA81C2C, ['W'] = 0xFFFFFF, ['f'] = 0xF6E2C0, ['d'] = 0xC8A878,
    };
    private static readonly string[] ShroomSprite =
    {
        "..RRRR..",
        ".RWWRRR.",
        "RRWWRRWR",
        "RRRRRRWR",
        "rrrrrrrr",
        "..ffff..",
        "..ffdf..",
        "..ffdf..",
    };

    private static readonly Dictionary<char, int> FirePal = new() { ['R'] = 0xF0441E, ['Y'] = 0xFFB52E, ['W'] = 0xFFF6C8 };
    private static readonly string[] FireSprite = { ".RYR.", "RYWYR", "YWWWY", "RYWYR", ".RYR." };

    private static readonly Dictionary<char, int> KnifePal = new()
    {
        ['M'] = 0xF2F6FA, ['m'] = 0x9AA8B8, ['H'] = 0x6A3C1C, ['G'] = 0xF2C84B, ['K'] = 0x1A1A22,
    };
    private static readonly string[] KnifeUp = { ".M.", "MmK", "MmK", "MmK", "GGG", ".H." };
    private static readonly string[] KnifeSlash = { "..KKKKKK.", "HGMMMMMMM", "HGmmmmmm." };

    private static readonly string[] BigFoxTop =
    {
        "..o......o..",
        ".oOo....oOo.",
        ".oOOOOOOOOo.",
        ".OOOOOOOKOO.",
        ".OOOOOOOKOO.",
        ".OOOOWWWWWWK",
        "..OOWWWWWWW.",
        "...OOWWWW...",
        "..SSSSSSSSs.",
        ".OOOWWWWOO..",
        "OOOOWWWWOOO.",
        "WOOOWWWWOOO.",
        "WW.OOOOOOO..",
    };
    private static readonly string[][] BigFoxLegs =
    {
        new[] { "...OO..OO...", "...OO..OO...", "...KKK.KKK.." },
        new[] { "..OO....OO..", "..OO....OO..", "..KKK...KKK." },
        new[] { "....OOOO....", "....OOOO....", "....KKKKK..." },
        new[] { "..OO...OO...", ".OO....OO...", ".KK....KKK.." },
    };

    // Kıyafetler gövdenin üstüne çizilir (C ana renk, c gölge)
    private static readonly string[] SmallShirt = { "..CCCCCC..", "..cCCCCc..", "..cCCCCC.." };
    private static readonly string[] BigShirt =
        { ".CCCCCCCCC..", ".CcCCCCCcC..", "..cCCCCCc...", "...CCCCCCC.." };
    private static readonly string[] SmallBand = { ".RRRRRRRR.", "rr........" };
    private static readonly string[] BigBand = { ".RRRRRRRRRR.", "rr.........." };

    private static readonly Dictionary<char, int> HatPal = new()
    {
        ['B'] = 0x9A5A2A, ['b'] = 0x5E3214, ['Y'] = 0xFFD23F, ['y'] = 0xC8901A, ['R'] = 0xE8323C,
    };
    private static readonly string[] CowboyHat = { "...BB.BB..", "...BBBBB..", "...bbbbb..", "BBBBBBBBBB" };
    private static readonly string[] CrownHat = { ".Y..Y..Y..", ".YY.Y.YY..", ".YYRYRYY..", ".yyyyyyy.." };

    /// <summary>Tilkiyi verilen eşyalarla çizer; (x, y) çarpışma kutusunun sol üstüdür
    /// (büyük tilkinin resmi kutudan 1 piksel uzundur).</summary>
    private void DrawFox(int x, int y, bool big, int legs, bool left, string outfit, string hat, bool knife, int slash)
    {
        int sx = big ? x - 2 : x - 1;
        if (big) y--;
        var pal = FoxPal;
        int shirt = 0, shade = 0;
        switch (outfit)
        {
            case "sweater": shirt = 0x3C7DE8; shade = 0x2450A0; break;
            case "ninja": shirt = 0x2A2A36; shade = 0x14141C; break;
            case "armor": shirt = 0xFFD23F; shade = 0xC8901A; break;
        }
        DrawSprite(big ? BigFoxTop : FoxTop, pal, sx, y, left, false);
        DrawSprite((big ? BigFoxLegs : FoxLegs)[legs], pal, sx, y + (big ? 13 : 10), left, false);
        if (outfit.Length > 0)
        {
            var cloth = new Dictionary<char, int> { ['C'] = shirt, ['c'] = shade, ['R'] = 0xD7263D, ['r'] = 0x9E1A2C };
            DrawSprite(big ? BigShirt : SmallShirt, cloth, sx, y + (big ? 9 : 7), left, false);
            if (outfit == "ninja") DrawSprite(big ? BigBand : SmallBand, cloth, sx, y + 2, left, false);
        }

        int hx = big ? sx + 1 : sx, hy = big ? y + 1 : y;
        if (hat == "cowboy") DrawSprite(CowboyHat, HatPal, hx, hy - 3, left, false);
        else if (hat == "crown") DrawSprite(CrownHat, HatPal, hx, hy - 3, left, false);
        else if (_snowy) DrawSprite(SantaHat, FoxPal, hx, hy - 2, left, false);

        if (!knife) return;
        int hand = y + (big ? 11 : 8);
        if (slash > 0) DrawSprite(KnifeSlash, KnifePal, left ? x - 9 : x + PW, hand - 1, left, false);
        else DrawSprite(KnifeUp, KnifePal, left ? x - 2 : x + PW - 1, hand - 4, left, false);
    }

    private void DrawPlayer(int cam)
    {
        int x = (int)Math.Round(_px) - cam, y = (int)Math.Round(_py);
        if (_pole != Pole.None) { DrawPoleFox(x, y); return; }
        int legs = !_onGround || _state == State.Dying ? 3
            : Math.Abs(_pvx) > 0.1 ? 1 + (int)(_walkT / 6) % 2 : 0;
        if (_state == State.Dying && _pvy > 0)
        {
            // Düşerken ters döner
            DrawSprite(FoxLegs[legs], FoxPal, x - 1, y, _faceLeft, true);
            DrawSprite(FoxTop, FoxPal, x - 1, y + 2, _faceLeft, true);
            return;
        }
        DrawFox(x, y, _big, legs, _faceLeft, Save.Outfit, Save.Hat, Save.Knife, _slash);
    }

    private void DrawPowers(int cam)
    {
        foreach (var s in _shrooms) DrawSprite(ShroomSprite, ShroomPal, (int)Math.Round(s.X) - cam, (int)Math.Round(s.Y), false, false);
        foreach (var s in _shots) DrawSprite(FireSprite, FirePal, (int)Math.Round(s.X) - cam, (int)Math.Round(s.Y), _frame / 3 % 2 == 0, false);
    }
}
