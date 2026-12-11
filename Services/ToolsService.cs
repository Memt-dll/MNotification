using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MNotification.Services;

/// <summary>
/// Araçlar sekmesindeki hızlı not: %AppData%\MNotification\note.txt dosyasında saklanır.
/// Metin ilk istendiğinde okunur, yazarken 1 sn bekleyip kaydedilir. Birden çok ekrandaki paneller aynı notu paylaşır.
/// </summary>
public sealed class NoteService
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MNotification", "note.txt");
    public const int MaxLength = 20000;

    private readonly DispatcherTimer _saveTimer;
    private string? _text;
    private bool _dirty;

    /// <summary>Not değişti; argüman değişikliği yapan kaynak (kendi kutusunu yeniden yazmasın diye).</summary>
    public event Action<object?>? Changed;

    public NoteService()
    {
        _saveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); Flush(); };
    }

    public string Text => _text ??= Load();

    public void Set(string text, object? source)
    {
        if (text.Length > MaxLength) text = text[..MaxLength];
        if (text == Text) return;
        _text = text;
        _dirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
        Changed?.Invoke(source);
    }

    public void Flush()
    {
        if (!_dirty) return;
        _dirty = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, _text ?? "");
        }
        catch (Exception ex) { App.LogError(ex); }
    }

    private static string Load()
    {
        try { return File.Exists(FilePath) ? File.ReadAllText(FilePath) : ""; }
        catch { return ""; }
    }
}

/// <summary>
/// Hesap makinesi ve birim çevirici: "12*1,2", "(3+4)^2", "%18 * 200" gibi işlemler,
/// "5 km mi", "100 f c", "2 gb mb" gibi birim ve "100 usd tl" gibi döviz çevirileri.
/// Ondalık ayırıcı olarak hem virgül hem nokta kabul edilir.
/// </summary>
public static class Calculator
{
    private sealed record Unit(string Cat, double Factor, string Label);

    private static readonly Dictionary<string, Unit> Units = BuildUnits();

    private static Dictionary<string, Unit> BuildUnits()
    {
        var d = new Dictionary<string, Unit>(StringComparer.OrdinalIgnoreCase);
        void Add(string cat, double f, string label, params string[] names)
        {
            foreach (var n in names) d[n] = new Unit(cat, f, label);
        }
        // Uzunluk (metre)
        Add("len", 0.001, "mm", "mm");
        Add("len", 0.01, "cm", "cm");
        Add("len", 1, "m", "m", "metre", "meter");
        Add("len", 1000, "km", "km");
        Add("len", 0.0254, "in", "in", "inch", "inç", "\"");
        Add("len", 0.3048, "ft", "ft", "feet", "foot");
        Add("len", 0.9144, "yd", "yd", "yard");
        Add("len", 1609.344, "mi", "mi", "mil", "mile", "miles");
        Add("len", 1852, "nmi", "nmi", "deniz-mili");
        // Ağırlık (kilogram)
        Add("mass", 1e-6, "mg", "mg");
        Add("mass", 0.001, "g", "g", "gr", "gram");
        Add("mass", 1, "kg", "kg", "kilo");
        Add("mass", 1000, "t", "t", "ton");
        Add("mass", 0.45359237, "lb", "lb", "lbs", "pound");
        Add("mass", 0.028349523125, "oz", "oz", "ons");
        // Hacim (litre)
        Add("vol", 0.001, "ml", "ml");
        Add("vol", 0.01, "cl", "cl");
        Add("vol", 1, "l", "l", "lt", "litre", "liter");
        Add("vol", 1000, "m³", "m3", "m³");
        Add("vol", 3.785411784, "gal", "gal", "galon", "gallon");
        Add("vol", 0.0295735295625, "fl oz", "floz");
        Add("vol", 0.2365882365, "cup", "cup", "su-bardağı");
        // Alan (metrekare)
        Add("area", 1, "m²", "m2", "m²");
        Add("area", 1e6, "km²", "km2", "km²");
        Add("area", 1e4, "ha", "ha", "hektar", "hectare");
        Add("area", 1000, "dönüm", "dönüm", "donum", "dekar", "da");
        Add("area", 4046.8564224, "acre", "acre", "akre");
        Add("area", 0.09290304, "ft²", "ft2", "ft²");
        // Veri (bayt, 1024 tabanlı)
        Add("data", 1, "B", "bayt", "byte", "bytes");
        Add("data", 1024, "KB", "kb");
        Add("data", 1024d * 1024, "MB", "mb");
        Add("data", 1024d * 1024 * 1024, "GB", "gb");
        Add("data", 1024d * 1024 * 1024 * 1024, "TB", "tb");
        // Süre (saniye)
        Add("time", 0.001, "ms", "ms");
        Add("time", 1, "sn", "s", "sn", "sec", "saniye", "second", "seconds");
        Add("time", 60, "dk", "dk", "min", "dakika", "minute", "minutes");
        Add("time", 3600, "sa", "sa", "h", "hr", "saat", "hour", "hours");
        Add("time", 86400, "gün", "gün", "gun", "day", "days");
        Add("time", 604800, "hafta", "hafta", "week", "weeks", "wk");
        Add("time", 31557600, "yıl", "yıl", "yil", "year", "years", "yr");
        // Hız (m/s)
        Add("speed", 1 / 3.6, "km/s", "kmh", "kph", "kmsa");
        Add("speed", 0.44704, "mph", "mph");
        Add("speed", 0.514444, "knot", "knot", "kn", "knots", "deniz-mili/sa");
        // Sıcaklık: çarpan yerine özel dönüşüm
        Add("temp", 0, "°C", "c", "°c", "celsius", "santigrat");
        Add("temp", 1, "°F", "f", "°f", "fahrenheit");
        Add("temp", 2, "K", "k", "kelvin");
        return d;
    }

    private static readonly Dictionary<string, string> CurrencyAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tl"] = "TRY", ["₺"] = "TRY", ["lira"] = "TRY",
        ["$"] = "USD", ["dolar"] = "USD", ["dollar"] = "USD",
        ["€"] = "EUR", ["euro"] = "EUR", ["avro"] = "EUR",
        ["£"] = "GBP", ["sterlin"] = "GBP", ["pound-sterling"] = "GBP",
        ["¥"] = "JPY", ["yen"] = "JPY", ["frank"] = "CHF",
    };

    // "<ifade> <birim> [to|in|->|=] <birim>": birim harfle (ya da $ € £ ₺ ° " ¥) başlar
    private static readonly Regex ConvRx = new(
        @"^\s*(?<expr>.*?[\d)])\s*(?<from>[^\d\s()+\-*/^%.,=>]+[23²³]?)\s*(?:\s(?:to|in|into|->|=>|=|>)\s|->|=>|=|>|\s)\s*(?<to>[^\d\s()+\-*/^%.,=>]+[23²³]?)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Sonuç türü: metin, döviz kuru bekleniyor mu ve panoya kopyalanacak sayı.</summary>
    public sealed record Result(string Text, string Copy, bool NeedsRates = false);

    public static Result? Evaluate(string input, CurrencyService fx, CultureInfo culture)
    {
        input = input.Trim();
        if (input.Length == 0) return null;

        var m = ConvRx.Match(input);
        if (m.Success && Parse(m.Groups["expr"].Value) is { } amount)
        {
            string from = m.Groups["from"].Value, to = m.Groups["to"].Value;
            if (Units.TryGetValue(from, out var uf) && Units.TryGetValue(to, out var ut) && uf.Cat == ut.Cat)
            {
                double v = uf.Cat == "temp" ? ConvertTemp(amount, (int)uf.Factor, (int)ut.Factor)
                    : amount * uf.Factor / ut.Factor;
                return new Result($"{Format(v, culture)} {ut.Label}", Format(v, culture, grouping: false));
            }
            string? cf = CurrencyCode(from, fx), ct = CurrencyCode(to, fx);
            if (cf != null && ct != null)
            {
                if (!fx.HasRates) return new Result("…", "", NeedsRates: true);
                if (fx.Convert(amount, cf, ct) is { } c)
                    return new Result($"{Format(Math.Round(c, 4), culture)} {ct}", Format(Math.Round(c, 4), culture, grouping: false));
            }
        }

        if (Parse(input) is { } r && !double.IsNaN(r) && !double.IsInfinity(r))
            return new Result(Format(r, culture), Format(r, culture, grouping: false));
        return null;
    }

    private static string? CurrencyCode(string s, CurrencyService fx)
    {
        if (CurrencyAliases.TryGetValue(s, out var code)) return code;
        if (s.Length == 3 && s.All(char.IsAsciiLetter))
        {
            string up = s.ToUpperInvariant();
            // Kurlar henüz yoksa bilinen kodları kabul et (sonra yüklenince hesaplanır)
            if (fx.IsKnown(up) || (!fx.HasRates && CurrencyService.Common.Contains(up))) return up;
        }
        return null;
    }

    private static double ConvertTemp(double v, int from, int to)
    {
        double c = from switch { 1 => (v - 32) * 5 / 9, 2 => v - 273.15, _ => v };
        return to switch { 1 => c * 9 / 5 + 32, 2 => c + 273.15, _ => c };
    }

    public static string Format(double v, CultureInfo culture, bool grouping = true)
    {
        if (v == 0) return "0";
        double abs = Math.Abs(v);
        if (abs >= 1e15 || abs < 1e-9) return v.ToString("G10", culture);
        // 12 anlamlı basamağa yuvarla: 0,1 + 0,2 = 0,3 görünsün
        int digits = Math.Clamp(11 - (int)Math.Floor(Math.Log10(abs)), 0, 12);
        v = Math.Round(v, digits);
        return v.ToString((grouping ? "#,0." : "0.") + new string('#', Math.Max(1, digits)), culture);
    }

    // ------------------------------------------------------------ ifade çözümleyici

    /// <summary>Dört işlem, üs (^), yüzde (%), parantez ve sqrt / √ destekler. Geçersizse null.</summary>
    public static double? Parse(string s)
    {
        try
        {
            var p = new Parser(s);
            double v = p.Expr();
            p.SkipSpace();
            return p.Done ? v : null;
        }
        catch { return null; }
    }

    private sealed class Parser
    {
        private readonly string _s;
        private int _i;
        public Parser(string s) => _s = s;
        public bool Done => _i >= _s.Length;

        public void SkipSpace() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }

        private bool Eat(params char[] cs)
        {
            SkipSpace();
            if (_i < _s.Length && cs.Contains(_s[_i])) { _i++; return true; }
            return false;
        }

        private char Peek() { SkipSpace(); return _i < _s.Length ? _s[_i] : '\0'; }

        public double Expr()
        {
            double v = Term();
            while (true)
            {
                if (Eat('+')) v += Term();
                else if (Eat('-', '−')) v -= Term();
                else return v;
            }
        }

        private double Term()
        {
            double v = Power();
            while (true)
            {
                if (Eat('*', '×', 'x', 'X')) v *= Power();
                else if (Eat('/', '÷', ':')) v /= Power();
                else if (Peek() is '(' or '√') v *= Power(); // 2(3+4) gibi örtük çarpma
                else return v;
            }
        }

        private double Power()
        {
            double b = Unary();
            if (Eat('^')) return Math.Pow(b, Power()); // sağdan birleşir
            return b;
        }

        private double Unary()
        {
            if (Eat('-', '−')) return -Unary();
            if (Eat('+')) return Unary();
            if (Eat('%')) return Postfix(Primary()) / 100; // %18 → 0,18
            return Postfix(Primary());
        }

        private double Postfix(double v)
        {
            while (Eat('%')) v /= 100;
            return v;
        }

        private double Primary()
        {
            SkipSpace();
            if (Eat('(')) { double v = Expr(); if (!Eat(')')) throw new FormatException(); return v; }
            if (Eat('√')) return Math.Sqrt(Unary());
            if (Match("sqrt") || Match("kök")) return Math.Sqrt(Primary());
            if (Match("pi") || Match("π")) return Math.PI;

            int start = _i;
            while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] is '.' or ',')) _i++;
            if (_i == start) throw new FormatException();
            string num = _s[start.._i];
            // "1.234,5" gibi binlik ayırıcılı yazım: son ayırıcı ondalık sayılır
            int last = Math.Max(num.LastIndexOf('.'), num.LastIndexOf(','));
            if (last >= 0)
            {
                string intPart = num[..last].Replace(".", "").Replace(",", "");
                num = intPart + "." + num[(last + 1)..];
            }
            return double.Parse(num, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        private bool Match(string word)
        {
            SkipSpace();
            if (string.Compare(_s, _i, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) != 0) return false;
            _i += word.Length;
            return true;
        }
    }
}

/// <summary>
/// Ekrandaki bir pikselin rengini alır. Etkinken düşük seviyeli fare kancası tek bir tıklamayı yakalar
/// (tıklama alttaki uygulamaya geçmez); sağ tık ya da 20 sn hareketsizlik iptal eder. Diğer zamanlarda kanca yoktur.
/// </summary>
public sealed class ColorPicker : IDisposable
{
    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr hdc, int x, int y);

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    private const int WH_MOUSE_LL = 14;
    private const int WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205;

    private readonly HookProc _proc;
    private readonly DispatcherTimer _sample, _timeout;
    private IntPtr _hook;
    private bool _swallowLeftUp, _swallowRightUp;
    private Color _current;
    private POINT _lastPos;

    /// <summary>Fare gezinirken imlecin altındaki renk (önizleme için).</summary>
    public event Action<Color>? Hover;
    /// <summary>Tıklanan rengin değeri ya da iptal edildiyse null.</summary>
    public event Action<Color?>? Finished;

    public bool Active => _hook != IntPtr.Zero;
    public Color? Last { get; private set; }

    public ColorPicker()
    {
        _proc = Callback;
        _sample = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(60) };
        _sample.Tick += (_, _) => Sample();
        _timeout = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };
        _timeout.Tick += (_, _) => End(null);
    }

    public void Start()
    {
        if (Active) return;
        _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) { Finished?.Invoke(null); return; }
        _lastPos = new POINT { X = int.MinValue };
        _sample.Start();
        _timeout.Start();
        Sample();
    }

    public void Cancel() => End(null);

    private void Sample()
    {
        if (!GetCursorPos(out var p)) return;
        if (p.X == _lastPos.X && p.Y == _lastPos.Y) return;
        _lastPos = p;
        _timeout.Stop(); _timeout.Start(); // hareket ettikçe süre uzar
        _current = ReadPixel(p.X, p.Y);
        Hover?.Invoke(_current);
    }

    private static Color ReadPixel(int x, int y)
    {
        IntPtr dc = GetDC(IntPtr.Zero);
        try
        {
            uint c = GetPixel(dc, x, y); // 0x00BBGGRR
            return Color.FromRgb((byte)c, (byte)(c >> 8), (byte)(c >> 16));
        }
        finally { ReleaseDC(IntPtr.Zero, dc); }
    }

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            int msg = (int)wParam;
            switch (msg)
            {
                case WM_LBUTTONDOWN:
                    _swallowLeftUp = true;
                    var pt = Marshal.PtrToStructure<POINT>(lParam);
                    // Kancanın içinde uzun iş yapılmaz: renk sıraya alınarak okunur
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => End(ReadPixel(pt.X, pt.Y)));
                    return new IntPtr(1);
                case WM_RBUTTONDOWN:
                    _swallowRightUp = true;
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => End(null));
                    return new IntPtr(1);
                case WM_LBUTTONUP when _swallowLeftUp:
                    _swallowLeftUp = false;
                    return new IntPtr(1);
                case WM_RBUTTONUP when _swallowRightUp:
                    _swallowRightUp = false;
                    return new IntPtr(1);
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    private void End(Color? picked)
    {
        if (!Active) return;
        _sample.Stop();
        _timeout.Stop();
        // Bırakma olayını da yutabilmek için kanca biraz sonra kaldırılır
        var hook = _hook;
        _hook = IntPtr.Zero;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        t.Tick += (_, _) => { t.Stop(); UnhookWindowsHookEx(hook); _swallowLeftUp = _swallowRightUp = false; };
        t.Start();
        if (picked != null) Last = picked;
        Finished?.Invoke(picked);
    }

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Önizleme için küçük renk karesi (dondurulmuş, çizimle; bit eşlem yok).</summary>
    public static ImageSource Swatch(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 1);
        pen.Freeze();
        var img = new DrawingImage(new GeometryDrawing(brush, pen,
            new RectangleGeometry(new System.Windows.Rect(0, 0, 40, 40), 9, 9)));
        img.Freeze();
        return img;
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _sample.Stop();
        _timeout.Stop();
    }
}

/// <summary>Windows'un koyu / açık modu ve Gece Işığı.</summary>
public static class SystemToggles
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, string lParam, uint flags,
        uint timeout, out IntPtr result);

    /// <summary>Uygulamalar koyu modda mı.</summary>
    public static bool IsDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    /// <summary>Uygulamaları ve Windows'u koyu / açık moda geçirir.</summary>
    public static async Task<bool> SetDarkAsync(bool dark)
    {
        try
        {
            using (var k = Registry.CurrentUser.CreateSubKey(PersonalizeKey))
            {
                k.SetValue("AppsUseLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
                k.SetValue("SystemUsesLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
            }
            // Açık pencereler temayı yeniden okusun (yanıt vermeyen pencere UI'yi bekletmesin diye arka planda)
            await Task.Run(() => SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, IntPtr.Zero, "ImmersiveColorSet",
                0x0002 /* SMTO_ABORTIFHUNG */, 200, out _));
            return true;
        }
        catch (Exception ex) { App.LogError(ex); return false; }
    }

    // Gece Işığı durumu belgelenmemiş bir kayıt defteri değerinde tutulur (Windows 10 / 11).
    private const string NightKey =
        @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\" +
        @"default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";

    private static byte[]? ReadNight()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(NightKey);
            return k?.GetValue("Data") as byte[];
        }
        catch { return null; }
    }

    /// <summary>Gece Işığı açık mı; değer okunamıyorsa null.</summary>
    public static bool? IsNightLightOn()
    {
        var d = ReadNight();
        if (d == null || d.Length < 24) return null;
        return d[18] == 0x15;
    }

    /// <summary>
    /// Gece Işığını açar / kapatır. Değerin biçimi beklenen gibi değilse (farklı Windows sürümü) dokunmaz ve false döner;
    /// bu durumda çağıran ayarlar sayfasını açar.
    /// </summary>
    public static bool ToggleNightLight()
    {
        var data = ReadNight();
        if (data == null || data.Length < 25) return false;
        bool on = data[18] == 0x15;
        if (!on && data[18] != 0x13) return false;
        // Açıkken 18. bayttan sonra 2 baytlık bir alan (0x10 0x00) fazladan bulunur
        if (on && (data[23] != 0x10 || data[24] != 0x00)) return false;

        byte[] next;
        if (on)
        {
            next = new byte[data.Length - 2];
            Array.Copy(data, 0, next, 0, 23);
            Array.Copy(data, 25, next, 23, data.Length - 25);
            next[18] = 0x13;
        }
        else
        {
            next = new byte[data.Length + 2];
            Array.Copy(data, 0, next, 0, 23);
            Array.Copy(data, 23, next, 25, data.Length - 23);
            next[18] = 0x15;
            next[23] = 0x10;
            next[24] = 0x00;
        }
        // 10–14. baytlar değişiklik zamanı (7 bitlik parçalarla kodlanmış Unix saniyesi): güncellenir ki Windows uygulasın
        if (!StampNow(next)) return false;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(NightKey, writable: true);
            if (k == null) return false;
            k.SetValue("Data", next, RegistryValueKind.Binary);
            return true;
        }
        catch (Exception ex) { App.LogError(ex); return false; }
    }

    private static bool StampNow(byte[] d)
    {
        const int at = 10, len = 5;
        if (d.Length < at + len + 1 || d[at - 2] != 0x2A || d[at - 1] != 0x06) return false;
        ulong old = 0;
        for (int i = 0; i < len; i++)
        {
            bool last = i == len - 1;
            if (((d[at + i] & 0x80) == 0) != last) return false; // tam 5 bayt olmalı
            old |= (ulong)(d[at + i] & 0x7F) << (7 * i);
        }
        ulong now = Math.Max(old + 1, (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        if (now >= 1UL << 35) return false;
        for (int i = 0; i < len; i++)
            d[at + i] = (byte)(((now >> (7 * i)) & 0x7F) | (i < len - 1 ? 0x80u : 0u));
        return true;
    }
}
