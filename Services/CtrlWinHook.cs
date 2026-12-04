using System.Runtime.InteropServices;

namespace MNotification.Services;

/// <summary>
/// Ctrl + Win tuş ikilisini algılar. Windows'ta yalnızca değiştirici tuşlardan oluşan bir kısayol
/// RegisterHotKey ile kaydedilemediği için düşük seviyeli klavye kancası kullanılır.
/// İkisi birlikte basılıp başka bir tuşa basılmadan bırakılınca tetiklenir
/// (böylece Ctrl+Win+Sağ ok gibi sanal masaüstü kısayolları etkilenmez). Tuşlar engellenmez.
/// Aynı kanca Caps Lock / Num Lock basışlarını da bildirir (ikinci bir kanca gerekmez).
/// </summary>
internal sealed class CtrlWinHook : IDisposable
{
    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] private static extern short GetKeyState(int vk);

    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
    public const int VK_CAPITAL = 0x14, VK_NUMLOCK = 0x90;

    private readonly HookProc _proc;
    private IntPtr _hook;
    private bool _ctrl, _win, _armed, _spoiled;
    private bool _capsDown, _numDown, _capsOn, _numOn;

    public event Action? Triggered;
    /// <summary>Caps Lock / Num Lock basıldı: (tuş kodu, yeni durumu açık mı).</summary>
    public event Action<int, bool>? LockKeyToggled;

    /// <summary>Ctrl + Win kısayolu dinlensin mi.</summary>
    public bool CtrlWinEnabled { get; set; }
    /// <summary>Caps Lock / Num Lock basışları bildirilsin mi.</summary>
    public bool LockKeysEnabled { get; set; }

    public CtrlWinHook() => _proc = Callback;

    public bool IsRunning => _hook != IntPtr.Zero;

    /// <summary>Ayarlara göre kancayı kurar ya da kaldırır (ikisi de kapalıysa kanca hiç çalışmaz).</summary>
    public void Apply()
    {
        if (CtrlWinEnabled || LockKeysEnabled) Start(); else Stop();
    }

    public void Start()
    {
        if (_hook != IntPtr.Zero) return;
        // Başlangıç durumu Windows'tan okunur, sonrası basışlardan izlenir
        // (arka plandaki bir uygulamada GetKeyState her zaman güncel olmayabilir)
        _capsOn = (GetKeyState(VK_CAPITAL) & 1) != 0;
        _numOn = (GetKeyState(VK_NUMLOCK) & 1) != 0;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
    }

    public void Stop()
    {
        if (_hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _ctrl = _win = _armed = _spoiled = false;
        _capsDown = _numDown = false;
    }

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            int vk = Marshal.ReadInt32(lParam);
            int msg = (int)wParam;
            bool down = msg is WM_KEYDOWN or WM_SYSKEYDOWN;

            if (vk is VK_CAPITAL or VK_NUMLOCK) OnLockKey(vk, down);
            if (CtrlWinEnabled) OnCtrlWin(vk, msg);
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    private void OnCtrlWin(int vk, int msg)
    {
        bool isCtrl = vk is 0x11 or 0xA2 or 0xA3;
        bool isWin = vk is 0x5B or 0x5C;

        if (msg is WM_KEYDOWN or WM_SYSKEYDOWN)
        {
            if (isCtrl) _ctrl = true;
            else if (isWin) _win = true;
            else if (_ctrl || _win) _spoiled = true;
            if (_ctrl && _win) _armed = true;
        }
        else if (msg is WM_KEYUP or WM_SYSKEYUP)
        {
            if (isCtrl) _ctrl = false;
            else if (isWin) _win = false;

            if (!_ctrl && !_win)
            {
                if (_armed && !_spoiled) Triggered?.Invoke();
                _armed = _spoiled = false;
            }
        }
    }

    private void OnLockKey(int vk, bool down)
    {
        bool caps = vk == VK_CAPITAL;
        if (!down)
        {
            if (caps) _capsDown = false; else _numDown = false;
            return;
        }
        // Basılı tutunca gelen tekrarlar durumu değiştirmez
        if (caps ? _capsDown : _numDown) return;
        if (caps) { _capsDown = true; _capsOn = !_capsOn; }
        else { _numDown = true; _numOn = !_numOn; }
        if (LockKeysEnabled) LockKeyToggled?.Invoke(vk, caps ? _capsOn : _numOn);
    }

    public void Dispose() => Stop();
}
