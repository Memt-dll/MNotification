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

// Müzik sekmesi, ekolayzer ve ileri / geri sarma
public partial class MainWindow
{
    // ---------------------------------------------------------------- medya

    private void UpdateMedia()
    {
        if (_closed) return;
        bool has = _media.HasMedia;
        MediaTitle.Text = has ? _media.Title : L("Şu anda çalan bir şey yok");
        MediaArtist.Text = has ? _media.Artist : "";
        MediaApp.Text = has ? _media.AppName : "";
        MediaArtBrush.ImageSource = _media.Art;
        MediaArtGlyph.Visibility = Vis(_media.Art == null);
        PlayBtn.Content = _media.IsPlaying ? "" : "";
        PrevBtn.IsEnabled = PlayBtn.IsEnabled = NextBtn.IsEnabled = has;
        ProgressTrack.Cursor = _media.CanSeek ? Cursors.Hand : null;

        CompactArtBox.Visibility = Vis(has);
        CompactArtBrush.ImageSource = _media.Art;
        CompactArtGlyph.Visibility = Vis(_media.Art == null);
        MediaAppGlyph.Visibility = Vis(has);
        UpdateRetroMedia();

        if (_mode == Mode.Compact) SetMode(Mode.Compact); // genişliği ayarla
        else { UpdateAmbient(); UpdateEqualizer(); UpdateProgress(); }
    }

    /// <summary>Kapak resminden bulanık arka plan, yalnızca panel açıkken.</summary>
    private void UpdateAmbient()
    {
        bool show = _mode == Mode.Expanded && _media.AmbientArt != null;
        AmbientBrush.ImageSource = _media.AmbientArt;
        // Kapak arka planı yokken (müzik çalmıyor) panelin üstünde hafif parıltı
        GlowLayer.Visibility = Vis(_mode == Mode.Expanded && !show);
        if (show == (AmbientLayer.Visibility == Visibility.Visible)) return;

        if (show)
        {
            AmbientLayer.Visibility = Visibility.Visible;
            AmbientLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(400)));
        }
        else
        {
            AmbientLayer.BeginAnimation(OpacityProperty, null);
            AmbientLayer.Opacity = 0;
            AmbientLayer.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>Ekolayzer yalnızca çentik görünür ve müzik çalıyorken animasyon yapar (CPU tasarrufu).</summary>
    private void UpdateEqualizer()
    {
        bool run = _mode == Mode.Compact && _media.HasMedia && _media.IsPlaying && !_hiddenForFullscreen && !_slidUp;
        bool eq = _media.HasMedia && _media.IsPlaying;
        _pet.Dancing = eq;
        EqPanel.Visibility = Vis(eq);
        CompactRight.Visibility = Vis(!eq);
        CompactDot.Visibility = Vis(_host.Unread > 0);
        SyncLyricsTimer();
        SyncRetroAnimations();
        if (run == _eqRunning || _eq == null) return;
        _eqRunning = run;
        if (run) _eq.Begin(this, true);
        else _eq.Stop(this);
    }

    private void UpdateProgress()
    {
        if (_closed || _seeking || _mode != Mode.Expanded) return;
        var p = _media.HasMedia ? _media.GetProgress() : null;
        ProgressRow.Visibility = Vis(p != null);
        if (p == null) { ShowRetroPosition(null, null); return; }
        var (pos, dur) = p.Value;

        // Sarmadan hemen sonra kaynak uygulama yeni konumu bildirene kadar çubuk geri zıplamasın
        if (DateTime.Now < _pendingSeekUntil)
            pos = _pendingSeek + (_media.IsPlaying ? DateTime.Now - (_pendingSeekUntil - TimeSpan.FromSeconds(1.5)) : TimeSpan.Zero);

        _media.NoteDuration(dur);
        if (IsRetro) UpdateRetroListInfo();
        ShowPosition(pos, dur);
    }

    private void ShowPosition(TimeSpan pos, TimeSpan dur)
    {
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
        if (pos > dur) pos = dur;
        PosText.Text = Fmt(pos);
        DurText.Text = Fmt(dur);
        double w = ProgressTrack.ActualWidth;
        double fill = w > 0 && dur.TotalSeconds > 0 ? w * pos.TotalSeconds / dur.TotalSeconds : 0;
        ProgressFill.Width = Math.Max(4, fill);
        SeekKnob.Margin = new Thickness(Math.Clamp(fill - 6, 0, Math.Max(0, w - 12)), 0, 0, 0);
        ShowRetroPosition(pos, dur);
    }

    private static string Fmt(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    // ---------------------------------------------------------------- ileri / geri sarma

    private void HookSeekBar()
    {
        ProgressTrack.SizeChanged += (_, _) => UpdateProgress();

        ProgressTrack.MouseEnter += (_, _) => SetSeekHover(true);
        ProgressTrack.MouseLeave += (_, _) => { if (!_seeking) SetSeekHover(false); };

        ProgressTrack.MouseLeftButtonDown += (_, e) =>
        {
            var p = _media.CanSeek ? _media.GetProgress() : null;
            if (p == null) return;
            _seekDuration = p.Value.Duration;
            _seeking = true;
            ProgressTrack.CaptureMouse();
            PreviewSeek(e.GetPosition(ProgressTrack).X);
            e.Handled = true;
        };
        ProgressTrack.MouseMove += (_, e) =>
        {
            if (_seeking) PreviewSeek(e.GetPosition(ProgressTrack).X);
        };
        ProgressTrack.MouseLeftButtonUp += async (_, e) =>
        {
            if (!_seeking) return;
            var target = PreviewSeek(e.GetPosition(ProgressTrack).X);
            _seeking = false;
            ProgressTrack.ReleaseMouseCapture();
            if (!ProgressTrack.IsMouseOver) SetSeekHover(false);
            await SeekTo(target);
        };
        ProgressTrack.LostMouseCapture += (_, _) =>
        {
            if (!_seeking) return;
            _seeking = false;
            SetSeekHover(false);
        };

        // Fare tekerleği: ileri / geri 10 saniye
        ProgressRow.MouseWheel += async (_, e) =>
        {
            var p = _media.CanSeek ? _media.GetProgress() : null;
            if (p == null) return;
            var target = p.Value.Position + TimeSpan.FromSeconds(e.Delta > 0 ? 10 : -10);
            e.Handled = true;
            ShowPosition(target, p.Value.Duration);
            await SeekTo(target);
        };
    }

    private void SetSeekHover(bool on)
    {
        bool show = on && _media.CanSeek;
        TrackBg.Height = ProgressFill.Height = show ? 6 : 4;
        SeekKnob.Visibility = Vis(show);
    }

    private TimeSpan PreviewSeek(double x) => PreviewSeek(x, ProgressTrack);

    private TimeSpan PreviewSeek(double x, FrameworkElement track)
    {
        double w = Math.Max(1, track.ActualWidth);
        double frac = Math.Clamp(x / w, 0, 1);
        var pos = TimeSpan.FromSeconds(_seekDuration.TotalSeconds * frac);
        ShowPosition(pos, _seekDuration);
        return pos;
    }

    private async Task SeekTo(TimeSpan target)
    {
        _pendingSeek = target < TimeSpan.Zero ? TimeSpan.Zero : target;
        _pendingSeekUntil = DateTime.Now + TimeSpan.FromSeconds(1.5);
        await _media.SeekAsync(_pendingSeek);
    }
}
