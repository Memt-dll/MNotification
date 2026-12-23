using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MNotification.Services;
using static MNotification.Services.Loc;

namespace MNotification;

// Araçlar sekmesi ve yazı kutularının odağı
public partial class MainWindow
{
    // ---------------------------------------------------------------- yazı kutuları (odak)

    private IntPtr _prevForeground;

    /// <summary>Not ya da hesap kutusunda yazı yazılıyor mu (pencere geçici olarak odakta).</summary>
    // Yalnızca odak gerçekten bir yazı kutusundaysa: pencere etkinken odak bir düğmeye geçerse
    // (ör. not yazdıktan sonra bir düğmeye tıklanınca) panel fare çıksa da açık kalıyordu.
    // Oyun sekmesinde oynarken de (klavye oyunda) panel, fare dışarı çıksa da açık kalır.
    private bool IsTyping => IsActive && Keyboard.FocusedElement is TextBox tb && IsAncestorOf(tb) || GameKeys && _game.InPlay;

    /// <summary>Oyun sekmesi açık ve görünürken tuşlar oyuna gider (bir yazı kutusu odakta değilse).</summary>
    private bool GameKeys => _game.Active && TabGame.IsChecked == true && Keyboard.FocusedElement is not TextBox;

    private void HookTyping(TextBox box)
    {
        box.PreviewMouseLeftButtonDown += (_, _) => BeginTyping(box);
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            SetMode(Mode.Compact);
        };
    }

    /// <summary>Çentik normalde odak almaz; kutuya tıklanınca klavye girişi alabilsin diye geçici olarak etkinleşir.</summary>
    private void BeginTyping(IInputElement box)
    {
        if (IsActive) { Keyboard.Focus(box); return; }
        var fg = Native.GetForegroundWindow();
        _prevForeground = fg != _hwnd ? fg : IntPtr.Zero;
        Native.SetActivatable(_hwnd, true);
        Activate();
        if (!IsActive) Native.SetForegroundWindow(_hwnd);
        Dispatcher.BeginInvoke(() => { if (!_closed) Keyboard.Focus(box); }, DispatcherPriority.Input);
    }

    /// <summary>Yazma bitti: odağı önceki pencereye geri verir, çentik yeniden odak almaz hâle gelir.</summary>
    private void EndTyping()
    {
        if (_hwnd == IntPtr.Zero) return;
        _host.Note.Flush();
        bool wasActive = IsActive;
        Native.SetActivatable(_hwnd, false);
        if (!wasActive) return;
        Keyboard.ClearFocus();
        var prev = _prevForeground;
        _prevForeground = IntPtr.Zero;
        if (prev != IntPtr.Zero && Native.IsWindow(prev)) Native.SetForegroundWindow(prev);
    }

    /// <summary>Açık paneli kapatır (ör. renk seçmeye başlarken).</summary>
    public void CollapsePanel()
    {
        if (_mode == Mode.Expanded) SetMode(Mode.Compact);
    }

    // ---------------------------------------------------------------- araçlar

    private bool _noteLoaded, _syncingNote;
    private string _calcCopy = "";
    private static readonly System.Globalization.CultureInfo UiCulture =
        System.Globalization.CultureInfo.GetCultureInfo(English ? "en-US" : "tr-TR");

    private void OpenTools()
    {
        if (!_noteLoaded)
        {
            _noteLoaded = true; // not yalnızca sekme ilk açılınca dosyadan okunur
            SetNoteText(_host.Note.Text);
        }
        UpdateToolTiles();
        UpdateCalc();
    }

    private void SetNoteText(string text)
    {
        _syncingNote = true;
        NoteBox.Text = text;
        _syncingNote = false;
        NotePlaceholder.Visibility = Vis(text.Length == 0);
    }

    private void NoteBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        NotePlaceholder.Visibility = Vis(NoteBox.Text.Length == 0);
        if (_syncingNote || !_noteLoaded) return;
        _host.Note.Set(NoteBox.Text, this);
        NoteStatus.Text = L("Kaydedildi");
    }

    /// <summary>Başka bir ekrandaki panelde not değişti.</summary>
    private void OnNoteChanged(object? source)
    {
        if (source == this || !_noteLoaded || _closed) return;
        SetNoteText(_host.Note.Text);
    }

    private void CalcBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateCalc();

    private void UpdateCalc()
    {
        if (_closed || CalcBox == null) return;
        string text = CalcBox.Text;
        CalcPlaceholder.Visibility = Vis(text.Length == 0);
        CalcStatus.Text = "";
        var r = text.Trim().Length == 0 ? null : Calculator.Evaluate(text, _host.Currency, UiCulture);
        if (r?.NeedsRates == true)
        {
            _ = _host.Currency.EnsureAsync();
            CalcStatus.Text = _host.Currency.Problem ?? L("Kurlar yükleniyor…");
        }
        _calcCopy = r?.Copy ?? "";
        CalcResult.Text = r == null ? (text.Trim().Length == 0 ? "" : "–") : r.NeedsRates ? "…" : "= " + r.Text;
        CalcResult.Opacity = r == null ? 0.4 : 1;
    }

    private void OnCurrencyChanged()
    {
        if (_closed) return;
        if (CalcBox.Text.Length > 0) UpdateCalc();
        if (_mode == Mode.Expanded && TabDaily.IsChecked == true) UpdateDailyUi();
    }

    private void CalcResult_Click(object sender, MouseButtonEventArgs e) => CopyCalcResult();

    private void CopyCalcResult()
    {
        if (_calcCopy.Length == 0) return;
        try { Clipboard.SetText(_calcCopy); } catch { return; }
        CalcStatus.Text = L("Kopyalandı");
    }

    private void ColorTile_Click(object sender, RoutedEventArgs e) => _host.StartColorPick();

    private async void ThemeTile_Click(object sender, RoutedEventArgs e)
    {
        ThemeTile.IsEnabled = false;
        await SystemToggles.SetDarkAsync(!SystemToggles.IsDark());
        ThemeTile.IsEnabled = true;
        UpdateToolTiles();
    }

    private void NightTile_Click(object sender, RoutedEventArgs e)
    {
        // Bu Windows sürümünde değer tanınmazsa Gece Işığı ayarları açılır
        if (!SystemToggles.ToggleNightLight()) { OpenUri("ms-settings:nightlight"); return; }
        UpdateToolTiles();
    }

    private void UpdateToolTiles()
    {
        if (_closed) return;
        var last = _host.Picker.Last;
        ColorTileSwatch.Visibility = Vis(last != null);
        ColorTileGlyph.Visibility = Vis(last == null);
        if (last is { } c) ColorTileSwatch.Background = new SolidColorBrush(c);
        ColorTileState.Text = last is { } lc ? ColorPicker.Hex(lc) : _settings.ColorPickHotkey ? "Win+Shift+C" : L("Ekrandan");
        ColorTile.ToolTip = L("Ekrandaki bir rengin kodunu kopyalar") + (_settings.ColorPickHotkey ? " · Win+Shift+C" : "");

        bool dark = SystemToggles.IsDark();
        SetTile(ThemeTile, dark);
        ThemeTileState.Text = OnOff(dark);

        bool? night = SystemToggles.IsNightLightOn();
        SetTile(NightTile, night == true);
        NightTileState.Text = night == null ? L("Ayarlar") : OnOff(night.Value);
    }
}
