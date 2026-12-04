using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MNotification.Services;

/// <summary>
/// Resimler › Ekran görüntüleri klasörüne yeni bir görüntü düşünce (Win + PrtScn, Ekran Alıntısı Aracı'nın
/// otomatik kaydı) haber verir. Klasör olayıyla çalışır, yoklama yoktur.
/// </summary>
public sealed class ScreenshotService : IDisposable
{
    private static readonly HashSet<string> ImageExt = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg" };

    private readonly Dispatcher _ui;
    private FileSystemWatcher? _watcher;
    private readonly HashSet<string> _reported = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Kaydedilen görüntü: (yol, küçük resim) — UI thread'inde.</summary>
    public event Action<string, ImageSource?>? Saved;

    public ScreenshotService(Dispatcher ui) => _ui = ui;

    public void SetEnabled(bool on)
    {
        if (on == (_watcher != null)) return;
        if (!on)
        {
            _watcher!.Dispose();
            _watcher = null;
            return;
        }
        string? dir = Folder();
        if (dir == null) return;
        try
        {
            Directory.CreateDirectory(dir);
            _watcher = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName, IncludeSubdirectories = false };
            _watcher.Created += (_, e) => { if (ImageExt.Contains(Path.GetExtension(e.FullPath))) _ui.InvokeAsync(() => ReportLater(e.FullPath)); };
            _watcher.Renamed += (_, e) => { if (ImageExt.Contains(Path.GetExtension(e.FullPath))) _ui.InvokeAsync(() => ReportLater(e.FullPath)); };
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            _watcher?.Dispose();
            _watcher = null;
        }
    }

    /// <summary>Dosya yazılırken açılmasın diye kısa bir süre bekler.</summary>
    private void ReportLater(string path)
    {
        // MNotification'ın kendi kaydettiği (panodan) görüntüler yeniden bildirilmez
        if (Path.GetFileName(path).StartsWith("MNotification ", StringComparison.OrdinalIgnoreCase)) return;
        if (!_reported.Add(path)) return;
        if (_reported.Count > 50) _reported.Clear();
        var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(800) };
        t.Tick += async (_, _) =>
        {
            t.Stop();
            if (_watcher == null || !File.Exists(path)) return;
            var thumb = await Task.Run(() => Thumb(path));
            Saved?.Invoke(path, thumb);
        };
        t.Start();
    }

    private static ImageSource? Thumb(string path)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                var img = new BitmapImage();
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                img.BeginInit();
                img.StreamSource = fs;
                img.DecodePixelHeight = 96;
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.EndInit();
                img.Freeze();
                return img;
            }
            catch (IOException) { Thread.Sleep(300); }
            catch { return null; }
        }
        return null;
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

    /// <summary>Kullanıcının Ekran görüntüleri klasörü (Resimler\Screenshots; OneDrive'a taşınmış olabilir).</summary>
    public static string? Folder()
    {
        try
        {
            var screenshots = new Guid("B7BEDE81-DF94-4682-A7D8-57A52620B86F");
            // KF_FLAG_CREATE: klasör henüz yoksa da yolunu ver
            if (SHGetKnownFolderPath(screenshots, 0x00008000, IntPtr.Zero, out var p) == 0)
            {
                string? s = Marshal.PtrToStringUni(p);
                Marshal.FreeCoTaskMem(p);
                if (!string.IsNullOrEmpty(s)) return s;
            }
        }
        catch { }
        string pics = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        return pics.Length > 0 ? Path.Combine(pics, "Screenshots") : null;
    }

    public void Dispose() => SetEnabled(false);
}
