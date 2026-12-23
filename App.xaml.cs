using System.Windows;

namespace MNotification;

public partial class App : Application
{
    // Demo kopyası, açık olan normal kopyanın yanında çalışabilir
    private static readonly string Suffix = Services.Demo.On ? ".Demo" : "";
    private static readonly string MutexName = "MNotification.SingleInstance" + Suffix;
    private static readonly string ShowEventName = "MNotification.ShowSettings" + Suffix;
    /// <summary>Uygulama kendini yeniden başlatırken yeni kopyaya verilen argüman.</summary>
    public const string RestartArg = "--restarting";

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _wait;

    protected override void OnStartup(StartupEventArgs e)
    {
        _mutex = new Mutex(true, MutexName, out bool created);
        // Yeniden başlatma: eski kopya kapanıp kilidi bırakana kadar bekle (en fazla ~10 sn)
        for (int i = 0; !created && e.Args.Contains(RestartArg) && i < 40; i++)
        {
            _mutex.Dispose();
            Thread.Sleep(250);
            _mutex = new Mutex(true, MutexName, out created);
        }
        if (!created)
        {
            // Zaten çalışıyor: açık olan kopyaya "ayarları göster" sinyali gönder ve çık
            try
            {
                // Kullanıcı bizi başlattığı için öne gelme hakkı bizde; bunu açık olan kopyaya devret
                AllowSetForegroundWindow(-1);
                using var ev = EventWaitHandle.OpenExisting(ShowEventName);
                ev.Set();
            }
            catch { }
            Shutdown();
            return;
        }

        // Beklenmeyen bir hata uygulamayı kapatmasın
        DispatcherUnhandledException += (_, ex) =>
        {
            ex.Handled = true;
            LogError(ex.Exception);
        };

        MigrateOldName();

        base.OnStartup(e);
        _host = new AppHost(Dispatcher);
        _ = StartHostAsync(_host);

        // İkinci kopyadan gelen sinyali bekle (ayrı thread açmadan, thread havuzunda)
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _wait = ThreadPool.RegisterWaitForSingleObject(_showEvent,
            (_, _) => Dispatcher.InvokeAsync(() => _host?.OpenSettings()), null, Timeout.Infinite, false);
    }

    private static async Task StartHostAsync(AppHost host)
    {
        try { await host.StartAsync(); }
        catch (Exception ex) { LogError(ex); }
    }

    private AppHost? _host;

    /// <summary>
    /// Uygulamanın eski adı M#Pro (MSharpPro) idi: ayar klasörünü ve başlangıç kaydını yeni ada taşır,
    /// böylece güncelleyen kullanıcıların ayarları kaybolmaz.
    /// </summary>
    private static void MigrateOldName()
    {
        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string oldDir = System.IO.Path.Combine(appData, "MSharpPro");
            string newDir = System.IO.Path.Combine(appData, "MNotification");
            if (System.IO.Directory.Exists(oldDir) && !System.IO.Directory.Exists(newDir))
                System.IO.Directory.Move(oldDir, newDir);
        }
        catch (Exception ex) { LogError(ex); }
        Services.Startup.MigrateOldName();
    }

    /// <summary>Hataları %AppData%\MNotification\error.log dosyasına yazar (en fazla ~100 KB).</summary>
    public static void LogError(Exception ex)
    {
        try
        {
            var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MNotification");
            System.IO.Directory.CreateDirectory(dir);
            var file = System.IO.Path.Combine(dir, "error.log");
            if (System.IO.File.Exists(file) && new System.IO.FileInfo(file).Length > 100_000) System.IO.File.Delete(file);
            System.IO.File.AppendAllText(file, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\r\n\r\n");
        }
        catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Shutdown();
        _wait?.Unregister(null);
        _showEvent?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
