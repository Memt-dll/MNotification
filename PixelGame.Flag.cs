namespace MNotification;

// Bölüm sonu: tilki direğe tutunur, tepesine çekilir, sallanarak iner ve yürüyüp gider
public sealed partial class PixelGame
{
    private enum Pole { None, Climb, Slide }

    private Pole _pole;
    private int _poleT;
    /// <summary>Tilkinin ayaklarının yana savrulması (piksel); çizimde tutunduğu yerden aşağı doğru artar.</summary>
    private double _sway;
    private int _swayY;

    /// <summary>Tutunan elin, tilkinin tepesinden uzaklığı.</summary>
    private const int Grip = 5;

    private int PoleX => _flagCol * T + 3;

    private int PoleBottom
    {
        get
        {
            for (int r = _flagRow; r < Rows; r++)
                if (Solid(_flagCol, r)) return r * T;
            return 64;
        }
    }

    private void GrabPole()
    {
        _pole = Pole.Climb;
        _poleT = 0;
        _slash = 0;
        _pvx = _pvy = 0;
        _onGround = _jumping = false;
        _faceLeft = true; // direğin sağında, yüzü direğe dönük: bayrağı örtmez
    }

    /// <summary>Tırmanış ve iniş birlikte en çok 80 kare sürer; bölüm sonu ekranı (_stateT) bundan uzundur.</summary>
    private void UpdatePole()
    {
        double x = PoleX + 2, top = _flagRow * T;
        _px += Math.Clamp(x - _px, -1.5, 1.5);
        if (_pole == Pole.Climb)
        {
            _py += Math.Clamp(top - _py, -3, 3);
            if (_px == x && _py == top) _pole = Pole.Slide;
            return;
        }
        _poleT++;
        _py += 0.8;
        _sway = 5 * Math.Sin(_poleT * 0.21) * Math.Min(1, _poleT / 8.0);
        double feet = PoleBottom;
        if (_py + PH < feet) return;
        _py = feet - PH;
        _pole = Pole.None;
        _sway = 0;
        _pvy = -1.8; // küçük bir sıçrayışla direği bırakır
        _faceLeft = false;
    }

    private void DrawPoleFox(int x, int y)
    {
        _swayY = y + Grip;
        DrawFox(x, y, _big, 3, true, Save.Outfit, Save.Hat, Save.Knife, 0);
        _swayY = 0;
        // Direği kavrayan kol
        FillRect(x - 1, y + Grip + 1, 4, 2, FoxPal['O']);
        FillRect(x - 3, y + Grip, 3, 3, FoxPal['W']);
    }

    /// <summary>Sallanırken y satırının yana kayması; tutunduğu yerin üstü çok az, ters yöne kayar.</summary>
    private int SwayAt(int y)
    {
        double d = (double)(y - _swayY) / (PH - Grip);
        return (int)Math.Round(_sway * (d < 0 ? d * 0.4 : d));
    }
}
