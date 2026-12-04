using System.Windows;
using System.Windows.Media;

namespace MNotification.Services;

/// <summary>
/// Çentiğin vurgu rengi (ekolayzer, okunmamış noktası, ilerleme çubuğu, simgeler).
/// Uygulama kaynaklarındaki AccentBrush / AccentGradient / AccentGradientV fırçalarını değiştirir;
/// çentik bunlara DynamicResource ile bağlı olduğu için tüm ekranlar anında güncellenir.
/// </summary>
public static class Accents
{
    /// <summary>Ad → (açık ton, koyu ton). İlki varsayılan krem tonudur (logodaki renkler).</summary>
    private static readonly (string Name, string Label, Color Light, Color Dark)[] Palette =
    {
        (AppSettings.AccentDefault, "Krem", C(0xF2F1EB), C(0xC4C7BE)),
        ("Blue", "Mavi", C(0x8EC9FF), C(0x4C8DFF)),
        ("Violet", "Mor", C(0xC9A8FF), C(0x8B6CF6)),
        ("Pink", "Pembe", C(0xFFB0D0), C(0xF2558F)),
        ("Orange", "Turuncu", C(0xFFD08A), C(0xFF8A3D)),
        ("Green", "Yeşil", C(0xA8F0B8), C(0x34C77B)),
        ("Teal", "Turkuaz", C(0x9EF0E6), C(0x1FB5A8)),
    };

    public static IEnumerable<string> Names => Palette.Select(p => p.Name);

    /// <summary>Ayarlar penceresinde gösterilecek seçenekler: (değer, Türkçe ad, örnek renk).</summary>
    public static IEnumerable<(string Value, string Label, Color Swatch)> Choices =>
        Palette.Select(p => (p.Name, p.Label, p.Dark == C(0xC4C7BE) ? p.Light : p.Dark))
            .Append(("Windows", "Windows vurgu rengi", WindowsAccent() ?? C(0x4C8DFF)));

    private static string _applied = "";

    public static void Apply(string accent)
    {
        var (light, dark) = Resolve(accent);
        string key = $"{light}{dark}";
        if (key == _applied || Application.Current == null) return;
        _applied = key;

        var res = Application.Current.Resources;
        var solid = new SolidColorBrush(Mix(light, dark, 0.3));
        solid.Freeze();
        res["AccentBrush"] = solid;
        res["AccentGradient"] = Gradient(light, dark, new Point(0, 0), new Point(1, 1));
        res["AccentGradientV"] = Gradient(light, dark, new Point(0, 1), new Point(0, 0));
    }

    private static (Color Light, Color Dark) Resolve(string accent)
    {
        if (accent == "Windows" && WindowsAccent() is { } w) return (Mix(w, Colors.White, 0.35), w);
        foreach (var p in Palette)
            if (p.Name == accent) return (p.Light, p.Dark);
        return (Palette[0].Light, Palette[0].Dark);
    }

    /// <summary>Windows'un vurgu rengi (Ayarlar › Kişiselleştirme › Renkler); okunamazsa null.</summary>
    private static Color? WindowsAccent()
    {
        try
        {
            var c = new global::Windows.UI.ViewManagement.UISettings()
                .GetColorValue(global::Windows.UI.ViewManagement.UIColorType.AccentLight1);
            return Color.FromRgb(c.R, c.G, c.B);
        }
        catch { return null; }
    }

    private static LinearGradientBrush Gradient(Color a, Color b, Point start, Point end)
    {
        var g = new LinearGradientBrush(new GradientStopCollection { new(a, 0), new(b, 1) }, start, end);
        g.Freeze();
        return g;
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static Color C(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
