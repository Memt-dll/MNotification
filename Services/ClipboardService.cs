using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MNotification.Services;

public sealed class ClipItem
{
    public string Text { get; init; } = "";
    public string Time { get; init; } = "";
    /// <summary>Resim kopyalandıysa PNG olarak sıkıştırılmış hâli (bellekte; büyük bit eşlem tutulmaz).</summary>
    public byte[]? Png { get; init; }
    /// <summary>Listede gösterilen küçük resim.</summary>
    public ImageSource? Thumb { get; init; }
    public bool IsImage => Png != null;
    public Visibility ThumbVisibility => IsImage ? Visibility.Visible : Visibility.Collapsed;
    /// <summary>Tek satıra sığdırılmış önizleme.</summary>
    public string Preview => IsImage ? Text
        : Text.Length > 140 ? Text[..140].ReplaceLineEndings(" ") + "…" : Text.ReplaceLineEndings(" ");
}

/// <summary>
/// Son kopyalanan metinler ve resimler. Yalnızca bellekte tutulur, diske yazılmaz.
/// Parola yöneticilerinin "geçmişe ekleme" işaretli kopyaları alınmaz.
/// Pano değişikliği Windows'tan olayla gelir (yoklama yok).
/// </summary>
public sealed class ClipboardService : IDisposable
{
    private const int WM_CLIPBOARDUPDATE = 0x031D, Max = 12, MaxImages = 4;
    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    private readonly AppSettings _settings;
    private HwndSource? _source;
    private string? _ignoreNext;
    private bool _ignoreNextImage;
    private bool _history, _images;

    public ObservableCollection<ClipItem> Items { get; } = new();

    /// <summary>Panoya resim geldi (ör. Win+Shift+S): (küçük resim, PNG baytları) — UI thread'inde.</summary>
    public event Action<ImageSource, byte[], int, int>? ImageCopied;

    public ClipboardService(AppSettings settings) => _settings = settings;

    /// <param name="history">Kopyalananlar listesini tut.</param>
    /// <param name="images">Panoya gelen resimleri bildir (ekran görüntüsü uyarısı).</param>
    public void SetEnabled(bool history, bool images)
    {
        _history = history;
        _images = images;
        if (!history) Items.Clear();
        SetEnabled(history || images);
    }

    private void SetEnabled(bool on)
    {
        if (on && _source == null)
        {
            // Görünmez, yalnızca mesaj alan pencere
            _source = new HwndSource(new HwndSourceParameters("MNotification.Clipboard") { ParentWindow = new IntPtr(-3) });
            _source.AddHook(WndProc);
            AddClipboardFormatListener(_source.Handle);
        }
        else if (!on && _source != null)
        {
            RemoveClipboardFormatListener(_source.Handle);
            _source.Dispose();
            _source = null;
            Items.Clear();
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE) Application.Current?.Dispatcher.InvokeAsync(Capture);
        return IntPtr.Zero;
    }

    private void Capture()
    {
        try
        {
            // Parola yöneticileri bu biçimlerle "geçmişe kaydetme" der
            if (Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing") ||
                Clipboard.ContainsData("Clipboard Viewer Ignore")) return;
            if (Clipboard.GetData("CanIncludeInClipboardHistory") is MemoryStream ms && ms.Length >= 4 &&
                BitConverter.ToInt32(ms.ToArray(), 0) == 0) return;

            if (!Clipboard.ContainsText())
            {
                if (Clipboard.ContainsImage()) CaptureImage();
                return;
            }
            if (!_history) return;

            string text = Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(text) || text.Length > 20_000) return;
            if (text == _ignoreNext) { _ignoreNext = null; MoveToTop(text); return; }
            MoveToTop(text);
        }
        catch { /* pano başka uygulamada kilitli olabilir */ }
    }

    /// <summary>
    /// Panodaki resmi PNG'ye sıkıştırıp (arka planda) listeye ekler. Ekran Alıntısı Aracı doğrudan PNG koyar;
    /// koymayan uygulamalarda bit eşlem saydamlık sorunu olmasın diye opak (Bgr32) olarak okunur.
    /// </summary>
    private async void CaptureImage()
    {
        if (_ignoreNextImage) { _ignoreNextImage = false; return; }
        if (!_history && !_images) return;
        byte[]? png = null;
        BitmapSource? bmp = null;
        if (Clipboard.GetData("PNG") is MemoryStream pngStream) png = pngStream.ToArray();
        else if (Clipboard.GetImage() is { } src)
        {
            var conv = new FormatConvertedBitmap(src, PixelFormats.Bgr32, null, 0);
            int stride = conv.PixelWidth * 4;
            var pixels = new byte[stride * conv.PixelHeight];
            conv.CopyPixels(pixels, stride, 0);
            bmp = BitmapSource.Create(conv.PixelWidth, conv.PixelHeight, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
            bmp.Freeze();
        }
        if (png == null && bmp == null) return;

        var result = await Task.Run(() =>
        {
            try
            {
                byte[] data = png ?? Encode(bmp!);
                var thumb = new BitmapImage();
                thumb.BeginInit();
                thumb.StreamSource = new MemoryStream(data);
                thumb.DecodePixelHeight = 96;
                thumb.CacheOption = BitmapCacheOption.OnLoad;
                thumb.EndInit();
                thumb.Freeze();
                var size = BitmapDecoder.Create(new MemoryStream(data), BitmapCreateOptions.DelayCreation,
                    BitmapCacheOption.None).Frames[0];
                return (data, (ImageSource)thumb, size.PixelWidth, size.PixelHeight);
            }
            catch (Exception ex) { App.LogError(ex); return default; }
        });
        if (result.data == null || _source == null) return;

        if (_history)
        {
            Items.Insert(0, new ClipItem
            {
                Png = result.data, Thumb = result.Item2,
                Text = $"{Loc.L("Resim")} · {result.PixelWidth}×{result.PixelHeight}",
                Time = DateTime.Now.ToString("HH:mm")
            });
            // Resimler yer kaplar: en eski resimler önce çıkar
            while (Items.Count(i => i.IsImage) > MaxImages) Items.Remove(Items.Last(i => i.IsImage));
            while (Items.Count > Max) Items.RemoveAt(Items.Count - 1);
        }
        if (_images) ImageCopied?.Invoke(result.Item2, result.data, result.PixelWidth, result.PixelHeight);
    }

    private static byte[] Encode(BitmapSource bmp)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>PNG baytlarını bir dosyaya kaydeder (Resimler › Ekran görüntüleri), yolu döner.</summary>
    public static string? SavePng(byte[] png)
    {
        try
        {
            string dir = ScreenshotService.Folder()
                         ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, $"MNotification {DateTime.Now:yyyy-MM-dd HHmmss}.png");
            File.WriteAllBytes(path, png);
            return path;
        }
        catch (Exception ex) { App.LogError(ex); return null; }
    }

    private void MoveToTop(string text)
    {
        var existing = Items.FirstOrDefault(i => i.Text == text);
        if (existing != null) Items.Remove(existing);
        Items.Insert(0, new ClipItem { Text = text, Time = DateTime.Now.ToString("HH:mm") });
        while (Items.Count > Max) Items.RemoveAt(Items.Count - 1);
    }

    /// <summary>Listedeki metni yeniden panoya kopyalar.</summary>
    public void Copy(ClipItem item)
    {
        try
        {
            if (item.Png is { } png)
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.StreamSource = new MemoryStream(png);
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.EndInit();
                img.Freeze();
                var data = new DataObject();
                data.SetImage(img);
                data.SetData("PNG", new MemoryStream(png)); // saydamlığı koruyan biçim (Office, tarayıcılar)
                _ignoreNextImage = true;
                Clipboard.SetDataObject(data, true);
                MoveToTop(item);
                return;
            }
            _ignoreNext = item.Text;
            Clipboard.SetText(item.Text);
        }
        catch { }
    }

    private void MoveToTop(ClipItem item)
    {
        Items.Remove(item);
        Items.Insert(0, item);
    }

    public void Clear() => Items.Clear();

    public void Dispose() => SetEnabled(false);
}

public sealed class ShelfItem
{
    public string Path { get; init; } = "";
    public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\')) is { Length: > 0 } n ? n : Path;
    public ImageSource? Icon { get; init; }
}

/// <summary>Çentiğe sürüklenen dosyaların geçici rafı (yalnızca bellekte; dosyaların kendisine dokunulmaz).</summary>
public sealed class ShelfService
{
    public ObservableCollection<ShelfItem> Items { get; } = new();

    public void Add(IEnumerable<string> paths)
    {
        foreach (var p in paths)
        {
            if (Items.Any(i => string.Equals(i.Path, p, StringComparison.OrdinalIgnoreCase))) continue;
            if (!File.Exists(p) && !Directory.Exists(p)) continue;
            Items.Add(new ShelfItem { Path = p, Icon = FileIcon(p) });
        }
        while (Items.Count > 24) Items.RemoveAt(0);
    }

    public void Remove(ShelfItem item) => Items.Remove(item);
    public void Clear() => Items.Clear();

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon; public int iIcon; public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attr, ref SHFILEINFO info, uint size, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);

    internal static ImageSource? FileIcon(string path)
    {
        try
        {
            var info = new SHFILEINFO();
            // SHGFI_ICON | SHGFI_LARGEICON
            if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), 0x100) == IntPtr.Zero || info.hIcon == IntPtr.Zero)
                return null;
            var src = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            DestroyIcon(info.hIcon);
            src.Freeze();
            return src;
        }
        catch { return null; }
    }
}
