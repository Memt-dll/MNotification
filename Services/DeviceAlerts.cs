using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace MNotification.Services;

/// <summary>
/// USB bellek / harici disk takıldı ya da çıkarıldı. Windows bu olayı (WM_DEVICECHANGE) zaten tüm
/// pencerelere yayınlar; tepsi ikonunun görünmez penceresi onu buraya iletir. Arka plan işi ya da yoklama yoktur.
/// </summary>
public sealed class UsbService
{
    private const int DBT_DEVICEARRIVAL = 0x8000, DBT_DEVICEREMOVECOMPLETE = 0x8004;
    private const int DBT_DEVTYP_VOLUME = 2;
    private const ushort DBTF_MEDIA = 1, DBTF_NET = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct DEV_BROADCAST_VOLUME
    {
        public int dbcv_size, dbcv_devicetype, dbcv_reserved;
        public uint dbcv_unitmask;
        public ushort dbcv_flags;
    }

    /// <summary>Takılan sürücü: (kök yol "E:\", etiket, boş alan baytı; okunamadıysa -1).</summary>
    public event Action<string, string, long>? Arrived;
    /// <summary>Çıkarılan sürücünün kök yolu.</summary>
    public event Action<string>? Removed;

    public bool Enabled { get; set; }

    /// <summary>Tepsi penceresinden gelen WM_DEVICECHANGE mesajı.</summary>
    internal void Handle(IntPtr wParam, IntPtr lParam)
    {
        if (!Enabled || lParam == IntPtr.Zero) return;
        int ev = (int)wParam.ToInt64();
        if (ev != DBT_DEVICEARRIVAL && ev != DBT_DEVICEREMOVECOMPLETE) return;
        try
        {
            if (Marshal.ReadInt32(lParam, 4) != DBT_DEVTYP_VOLUME) return;
            var vol = Marshal.PtrToStructure<DEV_BROADCAST_VOLUME>(lParam);
            // CD/DVD ortamı ve ağ sürücüleri değil, yalnızca takılan diskler
            if ((vol.dbcv_flags & (DBTF_MEDIA | DBTF_NET)) != 0) return;

            for (int i = 0; i < 26; i++)
            {
                if ((vol.dbcv_unitmask & (1u << i)) == 0) continue;
                string root = $"{(char)('A' + i)}:\\";
                if (ev == DBT_DEVICEARRIVAL) OnArrived(root);
                else Removed?.Invoke(root);
            }
        }
        catch (Exception ex) { App.LogError(ex); }
    }

    private void OnArrived(string root)
    {
        string label = "";
        long free = -1;
        try
        {
            var d = new DriveInfo(root);
            if (d.DriveType is DriveType.Network or DriveType.CDRom) return;
            if (d.IsReady)
            {
                label = d.VolumeLabel;
                free = d.AvailableFreeSpace;
            }
        }
        catch { }
        Arrived?.Invoke(root, label, free);
    }

    /// <summary>"14,2 GB" gibi kısa boyut metni.</summary>
    public static string Size(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return $"{v.ToString(u >= 3 ? "0.#" : "0", System.Globalization.CultureInfo.CurrentCulture)} {units[u]}";
    }
}

/// <summary>
/// İndirilenler klasörüne ya da masaüstüne yeni bir dosya inince (tarayıcı ya da e-posta eki) haber verir. Klasör başına bir FileSystemWatcher kullanır
/// (yalnızca dosya adı değişikliklerini, alt klasörsüz); kapalıyken hiç oluşturulmaz.
/// </summary>
public sealed class DownloadService : IDisposable
{
    /// <summary>Tarayıcıların indirme sürerken kullandığı geçici uzantılar.</summary>
    private static readonly HashSet<string> TempExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".crdownload", ".part", ".partial", ".tmp", ".download", ".opdownload", ".!ut", ".aria2"
    };

    private readonly Dispatcher _ui;
    private readonly Dictionary<string, DateTime> _recent = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FileSystemWatcher> _watchers = new();
    private bool _enabled;

    /// <summary>Tamamlanan indirmenin tam yolu (UI thread'inde).</summary>
    public event Action<string>? Completed;

    public DownloadService(Dispatcher ui) => _ui = ui;

    public void SetEnabled(bool on)
    {
        if (on == _enabled) return;
        _enabled = on;
        if (!on)
        {
            foreach (var w in _watchers) w.Dispose();
            _watchers.Clear();
            _recent.Clear();
            return;
        }
        string? downloads = DownloadsFolder();
        Watch(downloads, desktop: false);

        // Masaüstü: tarayıcıda "masaüstüne kaydet" seçilen indirmeler ve e-posta uygulamasından (Outlook vb.) masaüstüne
        // kaydedilen ekler. Outlook eki geçici dosya kullanmadan doğrudan yazar; bu yüzden yeni oluşan dosyalar da sayılır.
        // Masaüstüne başka şeyler de sık geldiği için oradaki yeni dosyalar daha sıkı süzülür (bkz. LooksDownloaded).
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (!string.Equals(Path.TrimEndingDirectorySeparator(desktop), Path.TrimEndingDirectorySeparator(downloads ?? ""),
                StringComparison.OrdinalIgnoreCase))
            Watch(desktop, desktop: true);
    }

    private void Watch(string? dir, bool desktop)
    {
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(dir)
            {
                NotifyFilter = NotifyFilters.FileName,
                IncludeSubdirectories = false
            };
            // Chrome / Edge: "x.crdownload" → "x", Firefox: "x.part" → "x" olarak yeniden adlandırır
            watcher.Renamed += (_, e) =>
            {
                if (IsTemp(e.OldFullPath) && !IsTemp(e.FullPath)) _ui.InvokeAsync(() => Report(e.FullPath));
            };
            // Diğerleri (ve e-posta uygulamaları) doğrudan oluşturur (Firefox önce boş bir dosya açar: dolunca bildirilir)
            watcher.Created += (_, e) =>
            {
                if (!IsTemp(e.FullPath)) _ui.InvokeAsync(() => ReportLater(e.FullPath, desktop));
            };
            watcher.EnableRaisingEvents = true;
            _watchers.Add(watcher);
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            watcher?.Dispose();
        }
    }

    private static bool IsTemp(string path)
    {
        string name = Path.GetFileName(path);
        return name.StartsWith('.') || name.StartsWith("~$") || TempExt.Contains(Path.GetExtension(path))
               || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Masaüstünde yeni görünen dosya gerçekten yeni kaydedilmiş bir dosya mı: kısayol / simge değil ve içeriği az önce
    /// yazılmış. Gezginle kopyalanan ya da taşınan dosyalar eski değiştirilme tarihini koruduğu için sayılmaz.
    /// </summary>
    private static bool LooksDownloaded(FileInfo info)
    {
        if (ShortcutExt.Contains(info.Extension)) return false;
        return DateTime.UtcNow - info.LastWriteTimeUtc < TimeSpan.FromMinutes(2);
    }

    private static readonly HashSet<string> ShortcutExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".lnk", ".url", ".ini", ".appref-ms", ".website"
    };

    private void ReportLater(string path, bool desktop)
    {
        var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length > 0 && (!desktop || LooksDownloaded(info))) Report(path);
            }
            catch { }
        };
        t.Start();
    }

    private void Report(string path)
    {
        if (!_enabled || !File.Exists(path)) return;
        var now = DateTime.UtcNow;
        // Aynı dosya için gelen ikinci olayı (ör. Firefox'un boş dosyası + yeniden adlandırma) yut
        foreach (var old in _recent.Where(kv => now - kv.Value > TimeSpan.FromSeconds(30)).Select(kv => kv.Key).ToList())
            _recent.Remove(old);
        if (_recent.ContainsKey(path)) return;
        _recent[path] = now;
        Completed?.Invoke(path);
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

    /// <summary>Kullanıcının İndirilenler klasörü (başka bir sürücüye taşınmış olsa bile).</summary>
    private static string? DownloadsFolder()
    {
        try
        {
            var downloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            if (SHGetKnownFolderPath(downloads, 0, IntPtr.Zero, out var p) == 0)
            {
                string? s = Marshal.PtrToStringUni(p);
                Marshal.FreeCoTaskMem(p);
                return s;
            }
        }
        catch { }
        return null;
    }

    public void Dispose() => SetEnabled(false);
}
