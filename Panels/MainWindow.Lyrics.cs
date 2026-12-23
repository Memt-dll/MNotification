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

// Şarkı sözleri
public partial class MainWindow
{
    // ---------------------------------------------------------------- şarkı sözleri

    private void LoadLyrics()
    {
        if (!_settings.LyricsEnabled) return;
        var p = _media.HasMedia ? _media.GetProgress() : null;
        _host.Lyrics.Load(_media.HasMedia ? _media.Title : "", _media.HasMedia ? _media.Artist : "", p?.Duration);
        UpdateLyricsUi();
    }

    private int _lyricIndex = -2;
    private string _lyricKey = "";
    private string _centerWas = "";

    /// <summary>Kompakt çentik görünürken ortada söz gösteriliyor mu.</summary>
    private bool CompactLyricsActive =>
        _mode == Mode.Compact && CompactLyricsMode && !_hiddenForFullscreen && !_slidUp && !_closed;

    /// <summary>Sözler yalnızca Sözler sekmesi açıkken ya da ortada söz gösterilirken istenir.</summary>
    private bool LyricsWanted =>
        _settings.LyricsEnabled && (CompactLyricsActive || (_mode == Mode.Expanded && TabLyrics.IsChecked == true));

    /// <summary>
    /// Söz zamanlayıcısını (300 ms) yalnızca gerektiğinde çalıştırır: Sözler sekmesi açıkken ya da
    /// kompakt çentikte söz modu seçili ve müzik gerçekten çalarken. Duraklatılınca / gizlenince durur.
    /// </summary>
    private void SyncLyricsTimer()
    {
        if (_closed || TabLyrics == null) return;
        bool tab = _mode == Mode.Expanded && TabLyrics.IsChecked == true;
        bool compact = CompactLyricsActive && _settings.LyricsEnabled && _media.IsPlaying;
        if (LyricsWanted) LoadLyrics(); // önbellekte / yüklüyse hemen döner
        else UpdateLyricsLine();        // ortadaki yazıyı güncelle ya da gizle
        if (tab || compact) { if (!_lyricsTimer.IsEnabled) _lyricsTimer.Start(); }
        else _lyricsTimer.Stop();
    }

    private int _lyricAnim;

    private void SetCompactLyric(string? text)
    {
        if (text == null)
        {
            CompactLyric.Visibility = Visibility.Collapsed;
            CompactLyricOld.Visibility = Visibility.Collapsed;
            return;
        }
        bool wasShown = CompactLyric.Visibility == Visibility.Visible && CompactLyric.Text.Length > 0;
        CompactLyric.Visibility = Visibility.Visible;
        if (text == CompactLyric.Text) return;

        // İlk gösterimde (ör. çentik yeni açıldı) kaydırma yok, yalnızca yumuşak beliriş
        if (!wasShown)
        {
            CompactLyric.Text = text;
            ((TranslateTransform)CompactLyric.RenderTransform).BeginAnimation(TranslateTransform.YProperty, null);
            CompactLyric.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
            return;
        }

        // Eski satır yukarı kayıp söner, yenisi aşağıdan yukarı akarak gelir (paneldeki söz listesi gibi)
        var dur = TimeSpan.FromMilliseconds(380);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        CompactLyricOld.Text = CompactLyric.Text;
        CompactLyricOld.MaxWidth = CompactLyric.MaxWidth;
        CompactLyricOld.Visibility = Visibility.Visible;
        var oldMove = new DoubleAnimation(0, -16, dur) { EasingFunction = ease };
        var oldFade = new DoubleAnimation(1, 0, dur) { EasingFunction = ease };
        int token = ++_lyricAnim;
        oldFade.Completed += (_, _) =>
        {
            // Bu arada yeni bir geçiş başladıysa onun eski satırını gizleme
            if (token == _lyricAnim) CompactLyricOld.Visibility = Visibility.Collapsed;
        };
        ((TranslateTransform)CompactLyricOld.RenderTransform).BeginAnimation(TranslateTransform.YProperty, oldMove);
        CompactLyricOld.BeginAnimation(OpacityProperty, oldFade);

        CompactLyric.Text = text;
        ((TranslateTransform)CompactLyric.RenderTransform).BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(16, 0, dur) { EasingFunction = ease });
        CompactLyric.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
    }

    private void UpdateLyricsUi()
    {
        if (_closed) return;
        var ly = _host.Lyrics;
        bool synced = ly.Lines is { Count: > 0 };
        bool plain = !synced && !string.IsNullOrEmpty(ly.Plain);
        LyricsSynced.Visibility = Vis(synced);
        LyricsPlainBox.Visibility = Vis(plain);
        LyricsEmpty.Visibility = Vis(!synced && !plain);
        LyricsStatus.Text = ly.Status;
        if (plain) LyricsPlain.Text = ly.Plain;
        _lyricIndex = -2;
        UpdateLyricsLine();
    }

    private void UpdateLyricsLine()
    {
        if (_closed) return;
        // Şarkı değiştiyse yeni sözleri iste
        string key = _media.HasMedia ? $"{_media.Artist}|{_media.Title}" : "";
        if (key != _lyricKey)
        {
            _lyricKey = key;
            if (LyricsWanted) { LoadLyrics(); return; } // LoadLyrics bu metodu yeniden çağırır
        }
        var ly = _host.Lyrics;
        var lines = ly.Key == key ? ly.Lines : null; // başka şarkının sözleri kalmış olabilir
        var p = lines is { Count: > 0 } ? _media.GetProgress() : null;
        int i = p != null ? ly.IndexAt(p.Value.Position) : -1;
        string At(int k) => lines != null && k >= 0 && k < lines.Count ? (lines[k].Text.Length > 0 ? lines[k].Text : "♪") : "";

        // Kompakt çentiğin ortası: söylenen satır; zamanlı söz yoksa şarkı adı
        SetCompactLyric(!CompactLyricsMode ? null : p != null ? (i < 0 ? "♪" : At(i)) : _media.Title);

        if (p == null || i == _lyricIndex) return;
        _lyricIndex = i;
        LyricPrev2.Text = At(i - 2);
        LyricPrev1.Text = At(i - 1);
        LyricNow.Text = i < 0 ? "♪" : At(i);
        LyricNext1.Text = At(i + 1);
        LyricNext2.Text = At(i + 2);
    }
}
