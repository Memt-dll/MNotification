using System.IO;
using System.Windows.Media;

namespace MNotification.Services;

/// <summary>Kısayollar sekmesinde gösterilen düğme: ayardaki <see cref="Shortcut"/> + simgesi.</summary>
public sealed class LaunchItem
{
    public required Shortcut Source { get; init; }
    public string Name => Source.Name;
    public string Target => Source.Target;
    /// <summary>Dosya / uygulama / klasör simgesi (web adreslerinde null: yerine <see cref="Glyph"/> çizilir).</summary>
    public ImageSource? Icon { get; init; }
    public string Glyph { get; init; } = "";

    public static LaunchItem From(Shortcut s)
    {
        string t = Environment.ExpandEnvironmentVariables(s.Target.Trim());
        ImageSource? icon = null;
        if (File.Exists(t) || Directory.Exists(t)) icon = ShelfService.FileIcon(t);
        return new LaunchItem
        {
            Source = s,
            Icon = icon,
            Glyph = icon != null ? "" : t.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) ? "" : ""
        };
    }

    private static readonly HashSet<string> RunnableExt = new(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".lnk", ".bat", ".cmd", ".msc", ".cpl", ".url", ".appref-ms" };

    /// <summary>"github.com" gibi şemasız yazılmış bir web adresi mi (çalıştırılabilir dosya ya da yol değil).</summary>
    public static bool LooksLikeWebAddress(string t) =>
        !t.Contains("://") && !t.Contains(':') && !t.Contains('\\') && t.Contains('.')
        && !RunnableExt.Contains(Path.GetExtension(t.Split('/')[0]))
        && !File.Exists(t) && !Directory.Exists(t);

    /// <summary>Hedeften kısa bir ad üretir: dosya adı (uzantısız) ya da sitenin adı.</summary>
    public static string NameFor(string target)
    {
        string t = target.Trim().TrimEnd('\\', '/');
        bool web = t.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                   || t.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || LooksLikeWebAddress(t);
        if (web && Uri.TryCreate(t.Contains("://") ? t : "https://" + t, UriKind.Absolute, out var uri)
            && uri.Host.Contains('.'))
        {
            string host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
            int dot = host.IndexOf('.');
            string name = dot > 0 ? host[..dot] : host;
            return name.Length > 0 ? char.ToUpper(name[0]) + name[1..] : host;
        }
        string file = Path.GetFileNameWithoutExtension(t);
        return file.Length > 0 ? file : t;
    }
}
