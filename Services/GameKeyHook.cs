using System.Runtime.InteropServices;
using System.Windows.Input;

namespace MNotification.Services;

/// <summary>
/// Oyun oynanırken oyun tuşlarını (oklar, WASD, Boşluk, Enter, P, Esc, Shift, X, Z) düşük seviyeli klavye kancasıyla
/// yakalar. Çentik penceresi odak almadığından (ve Windows öne çıkmasına her zaman izin vermediğinden) tuşlar
/// normalde arkadaki uygulamaya gider; kanca açıkken bu tuşlar oyuna verilir ve o uygulamaya ulaşmaz (Shift hariç).
/// Ctrl / Alt / Win ile basılan kısayollara dokunulmaz. Yalnızca oyun sürerken kurulur.
/// </summary>
internal sealed class GameKeyHook : IDisposable
{
    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);

    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
    private const int LLKHF_INJECTED_ALT = 0x20; // flags: Alt basılı

    private readonly HookProc _proc;
    private readonly Func<Key, bool, bool, bool> _handler;
    private readonly HashSet<int> _down = new();
    private IntPtr _hook;

    /// <param name="handler">(tuş, basıldı mı, tekrar mı) → oyun kullandıysa true.</param>
    public GameKeyHook(Func<Key, bool, bool, bool> handler)
    {
        _handler = handler;
        _proc = Callback;
    }

    public bool IsRunning => _hook != IntPtr.Zero;

    public void Start()
    {
        if (_hook != IntPtr.Zero) return;
        _down.Clear();
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
    }

    public void Stop()
    {
        if (_hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _down.Clear();
    }

    private static bool IsGameKey(int vk) => vk is 0x25 or 0x26 or 0x27 or 0x28 // oklar
        or 0x20 or 0x0D or 0x1B                                               // Boşluk, Enter, Esc
        or 0x41 or 0x44 or 0x57 or 0x53 or 0x5A or 0x58 or 0x50                // A D W S Z X P
        or 0x10 or 0xA0 or 0xA1;                                              // Shift

    private static bool Pressed(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            int vk = Marshal.ReadInt32(lParam);
            int flags = Marshal.ReadInt32(lParam, 8);
            bool down = (int)wParam is WM_KEYDOWN or WM_SYSKEYDOWN;
            bool modifier = (flags & LLKHF_INJECTED_ALT) != 0 || Pressed(0x11) || Pressed(0x5B) || Pressed(0x5C);
            if (IsGameKey(vk) && (!modifier || !down))
            {
                bool repeat = down && !_down.Add(vk);
                if (!down) _down.Remove(vk);
                bool shift = vk is 0x10 or 0xA0 or 0xA1;
                bool used = false;
                try { used = _handler(KeyInterop.KeyFromVirtualKey(shift ? 0xA0 : vk), down, repeat); }
                catch (Exception ex) { App.LogError(ex); }
                // Shift diğer uygulamalarda takılı kalmasın diye hep geçer; diğer oyun tuşları yutulur
                if (used && !shift) return 1;
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    public void Dispose() => Stop();
}
