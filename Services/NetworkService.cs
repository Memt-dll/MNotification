using System.Windows.Threading;
using Windows.Networking.Connectivity;

namespace MNotification.Services;

/// <summary>
/// İnternet bağlantısı koptu / geldi ya da başka bir Wi-Fi ağına geçildi.
/// Windows'un ağ durumu olayıyla çalışır (yoklama yok). Bağlantı kurulurken olay art arda
/// birkaç kez geldiği için durum 2 saniye oturduktan sonra yalnızca gerçekten değiştiyse bildirilir.
/// </summary>
public sealed class NetworkService : IDisposable
{
    public sealed record State(bool Online, bool Wifi, string Name, byte? Bars);

    private readonly Dispatcher _ui;
    private readonly DispatcherTimer _settle;
    private State? _last;
    private bool _enabled;

    /// <summary>(önceki durum, yeni durum) — UI thread'inde.</summary>
    public event Action<State, State>? Changed;

    public NetworkService(Dispatcher ui)
    {
        _ui = ui;
        _settle = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _settle.Tick += (_, _) => { _settle.Stop(); Check(); };
    }

    public void SetEnabled(bool on)
    {
        if (on == _enabled) return;
        _enabled = on;
        try
        {
            if (on)
            {
                _last = Read();
                NetworkInformation.NetworkStatusChanged += OnStatusChanged;
            }
            else
            {
                NetworkInformation.NetworkStatusChanged -= OnStatusChanged;
                _settle.Stop();
            }
        }
        catch (Exception ex) { App.LogError(ex); }
    }

    private void OnStatusChanged(object sender) => _ui.InvokeAsync(() =>
    {
        _settle.Stop();
        _settle.Start();
    });

    private void Check()
    {
        if (!_enabled) return;
        var now = Read();
        var before = _last;
        _last = now;
        if (before == null || (before.Online == now.Online && before.Name == now.Name)) return;
        Changed?.Invoke(before, now);
    }

    private static State Read()
    {
        try
        {
            var p = NetworkInformation.GetInternetConnectionProfile();
            if (p == null) return new State(false, false, "", null);
            var level = p.GetNetworkConnectivityLevel();
            bool online = level == NetworkConnectivityLevel.InternetAccess;
            bool wifi = p.IsWlanConnectionProfile;
            string name = "";
            try { name = wifi ? p.WlanConnectionProfileDetails.GetConnectedSsid() : p.ProfileName; } catch { }
            if (string.IsNullOrEmpty(name)) name = p.ProfileName ?? "";
            byte? bars = null;
            try { bars = p.GetSignalBars(); } catch { }
            return new State(online, wifi, name, bars);
        }
        catch { return new State(false, false, "", null); }
    }

    /// <summary>Wi-Fi sinyal çubuğuna göre Segoe Fluent simgesi.</summary>
    public static string Glyph(State s) =>
        !s.Online ? "" /* bağlantı yok */
        : !s.Wifi ? "" /* ethernet */
        : s.Bars switch { >= 4 => "", 3 => "", 2 => "", _ => "" };

    public void Dispose() => SetEnabled(false);
}
