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

// Retro (Winamp tarzı) çalar ve son çalınanlar listesi
public partial class MainWindow
{
    // ---------------------------------------------------------------- retro çalar

    private const int RetroBarCount = 19;

    /// <summary>Spektrum çubuklarını ve animasyonunu kurar, retro konum çubuğunu bağlar.</summary>
    private void BuildRetroPlayer()
    {
        // Alttan yeşil → sarı → kırmızı, eski çalarlardaki gibi
        var fill = new LinearGradientBrush { StartPoint = new Point(0, 1), EndPoint = new Point(0, 0) };
        fill.GradientStops.Add(new GradientStop(Color.FromRgb(0x1E, 0xC8, 0x1E), 0));
        fill.GradientStops.Add(new GradientStop(Color.FromRgb(0x9C, 0xE8, 0x1E), 0.5));
        fill.GradientStops.Add(new GradientStop(Color.FromRgb(0xF0, 0xD0, 0x20), 0.75));
        fill.GradientStops.Add(new GradientStop(Color.FromRgb(0xF0, 0x40, 0x20), 1));
        fill.Freeze();

        var sb = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(sb, 24);
        var rnd = new Random(7);
        for (int i = 0; i < RetroBarCount; i++)
        {
            var bar = new System.Windows.Shapes.Rectangle
            {
                Width = 5, Height = 22, Margin = new Thickness(0, 0, 1.5, 0), Fill = fill,
                VerticalAlignment = VerticalAlignment.Bottom, RenderTransformOrigin = new Point(0.5, 1),
                RenderTransform = new ScaleTransform(1, 0.08),
            };
            RetroSpectrum.Children.Add(bar);

            // Bas tarafı (soldaki çubuklar) daha yüksek zıplar
            double top = 0.55 + 0.45 * (1 - (double)i / RetroBarCount) * rnd.NextDouble() + 0.15 * rnd.NextDouble();
            var anim = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
            double t = 0;
            for (int k = 0; k < 6; k++)
            {
                t += 0.12 + rnd.NextDouble() * 0.22;
                double v = k % 2 == 0 ? Math.Min(1, top * (0.6 + rnd.NextDouble() * 0.4)) : 0.08 + rnd.NextDouble() * 0.3;
                anim.KeyFrames.Add(new LinearDoubleKeyFrame(v, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t))));
            }
            t += 0.15;
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(0.08, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t))));
            Storyboard.SetTarget(anim, bar);
            Storyboard.SetTargetProperty(anim, new PropertyPath("RenderTransform.ScaleY"));
            sb.Children.Add(anim);
        }
        _retroSpectrum = sb;

        RetroList.ItemsSource = _media.Recent;
        _media.Recent.CollectionChanged += (_, _) => UpdateRetroListInfo();
        UpdateRetroListInfo();

        RetroMarqueeBox.SizeChanged += (_, _) => RestartRetroMarquee();
        RetroTime.MouseLeftButtonUp += (_, _) => { _retroRemaining = !_retroRemaining; UpdateProgress(); };

        RetroSeek.MouseLeftButtonDown += (_, e) =>
        {
            var p = _media.CanSeek ? _media.GetProgress() : null;
            if (p == null) return;
            _seekDuration = p.Value.Duration;
            _seeking = true;
            RetroSeek.CaptureMouse();
            PreviewSeek(e.GetPosition(RetroSeek).X, RetroSeek);
            e.Handled = true;
        };
        RetroSeek.MouseMove += (_, e) =>
        {
            if (_seeking) PreviewSeek(e.GetPosition(RetroSeek).X, RetroSeek);
        };
        RetroSeek.MouseLeftButtonUp += async (_, e) =>
        {
            if (!_seeking) return;
            var target = PreviewSeek(e.GetPosition(RetroSeek).X, RetroSeek);
            _seeking = false;
            RetroSeek.ReleaseMouseCapture();
            await SeekTo(target);
        };
        RetroSeek.LostMouseCapture += (_, _) => _seeking = false;
        RetroSeek.SizeChanged += (_, _) => UpdateProgress();
        RetroSeek.MouseWheel += async (_, e) =>
        {
            var p = _media.CanSeek ? _media.GetProgress() : null;
            if (p == null) return;
            var target = p.Value.Position + TimeSpan.FromSeconds(e.Delta > 0 ? 10 : -10);
            e.Handled = true;
            ShowPosition(target, p.Value.Duration);
            await SeekTo(target);
        };
    }

    private bool IsRetro => _settings.PlayerStyle == AppSettings.PlayerRetro;

    private void ApplyPlayerStyle()
    {
        ModernPlayer.Visibility = Vis(!IsRetro);
        RetroArea.Visibility = Vis(IsRetro);
        ResizeForRetroList();
        UpdateRetroMedia();
        SyncRetroAnimations();
    }

    private void UpdateRetroMedia()
    {
        bool has = _media.HasMedia;
        RetroState.Text = !has ? "\uE71A" : _media.IsPlaying ? "\uE768" : "\uE769"; // durdu · çalıyor · duraklatıldı
        RetroPrevBtn.IsEnabled = RetroPlayBtn.IsEnabled = RetroPauseBtn.IsEnabled =
            RetroStopBtn.IsEnabled = RetroNextBtn.IsEnabled = has;
        RetroApp.Text = has && _media.AppName.Length > 0 ? _media.AppName.ToUpperInvariant() : "---";
        var lit = (Brush)Resources["RetroLcd"];
        var dim = (Brush)Resources["RetroLcdDim"];
        RetroStereo.Foreground = has ? lit : dim;
        RetroSeek.Cursor = _media.CanSeek ? Cursors.Hand : null;

        string text = !has ? L("Şu anda çalan bir şey yok")
            : _media.Artist.Length > 0 ? $"{_media.Artist} - {_media.Title}" : _media.Title;
        if (text != _retroMarqueeText)
        {
            _retroMarqueeText = text;
            _retroMarqueeRunning = false;
            RestartRetroMarquee();
        }
        if (_mode == Mode.Expanded) UpdateProgress();
    }

    private void ShowRetroPosition(TimeSpan? pos, TimeSpan? dur)
    {
        if (pos is not { } p || dur is not { } d)
        {
            RetroTime.Text = _media.HasMedia ? "00:00" : "--:--";
            RetroDur.Text = "";
            RetroLength.Text = "-:--";
            RetroSeekFill.Width = 0;
            RetroSeekKnob.Margin = new Thickness(0);
            return;
        }
        var shown = _retroRemaining ? d - p : p;
        string t = shown.TotalHours >= 1 ? shown.ToString(@"h\:mm\:ss") : shown.ToString(@"mm\:ss");
        RetroTime.Text = _retroRemaining ? "-" + t : t;
        RetroDur.Text = Fmt(d);
        RetroLength.Text = Fmt(d);
        double w = RetroSeek.ActualWidth;
        double frac = d.TotalSeconds > 0 ? Math.Clamp(p.TotalSeconds / d.TotalSeconds, 0, 1) : 0;
        double knob = RetroSeekKnob.Width;
        double x = Math.Max(0, (w - knob) * frac);
        RetroSeekKnob.Margin = new Thickness(x, 0, 0, 0);
        RetroSeekFill.Width = Math.Max(0, x + knob / 2 - 1);
    }

    /// <summary>Spektrum ve kayan yazı yalnızca retro çalar ekranda görünürken çalışır (CPU tasarrufu).</summary>
    private void SyncRetroAnimations()
    {
        if (_retroSpectrum == null || RetroPlayer == null) return;
        bool visible = _mode == Mode.Expanded && !_closed && IsRetro && TabMedia.IsChecked == true;
        bool spectrum = visible && _media.HasMedia && _media.IsPlaying;
        if (spectrum != _retroSpectrumRunning)
        {
            _retroSpectrumRunning = spectrum;
            if (spectrum) _retroSpectrum.Begin(this, true);
            else _retroSpectrum.Stop(this);
        }
        if (visible != _retroMarqueeRunning)
        {
            _retroMarqueeRunning = visible;
            RestartRetroMarquee();
        }
    }

    /// <summary>Şarkı adı kutuya sığmıyorsa sürekli sola kayar ("***" ile ayrılmış kesintisiz döngü).</summary>
    private void RestartRetroMarquee()
    {
        RetroMarquee.BeginAnimation(Canvas.LeftProperty, null);
        Canvas.SetLeft(RetroMarquee, 0);
        string s = _retroMarqueeText;
        RetroMarquee.Text = s;
        double box = RetroMarqueeBox.ActualWidth;
        if (box <= 0) return;
        RetroMarquee.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        if (RetroMarquee.DesiredSize.Width <= box) return;

        string unit = s + "  ***  ";
        RetroMarquee.Text = unit;
        RetroMarquee.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double span = RetroMarquee.DesiredSize.Width;
        RetroMarquee.Text = unit + s;
        if (!_retroMarqueeRunning) return; // görünmüyor: başı sabit dursun
        var anim = new DoubleAnimation(0, -span, TimeSpan.FromSeconds(span / 32))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            BeginTime = TimeSpan.FromSeconds(1),
        };
        Timeline.SetDesiredFrameRate(anim, 30);
        RetroMarquee.BeginAnimation(Canvas.LeftProperty, anim);
    }

    private async void RetroPlay_Click(object sender, RoutedEventArgs e) => await _media.PlayAsync();
    private async void RetroPause_Click(object sender, RoutedEventArgs e) => await _media.PauseAsync();
    private async void RetroStop_Click(object sender, RoutedEventArgs e) => await _media.StopAsync();

    // ---------------------------------------------------------------- retro çalma listesi (son çalınanlar)

    /// <summary>Liste penceresi (118) + üst boşluk (6) − müzik alanında çaların altında zaten kalan boşluk (166 − 149).</summary>
    private const double RetroPlaylistExtra = 108;
    private double _appliedRetroExtra;

    /// <summary>Retro çalar Müzik sekmesinde görünürken panel liste kadar uzar.</summary>
    private double RetroExtraHeight() => IsRetro && TabMedia.IsChecked == true ? RetroPlaylistExtra : 0;

    private void ResizeForRetroList()
    {
        if (RetroArea == null) return;
        double extra = RetroExtraHeight();
        if (Math.Abs(extra - _appliedRetroExtra) < 0.1) return;
        _appliedRetroExtra = extra;
        if (_mode == Mode.Expanded && IsLoaded) SetMode(Mode.Expanded);
    }

    private void UpdateRetroListInfo()
    {
        if (RetroList == null) return;
        var list = _media.Recent;
        RetroListEmpty.Visibility = Vis(list.Count == 0);
        var total = TimeSpan.FromSeconds(list.Sum(t => t.Duration?.TotalSeconds ?? 0));
        string time = total.TotalHours >= 1 ? total.ToString(@"h\:mm\:ss") : total.ToString(@"m\:ss");
        RetroListInfo.Text = L("{0} şarkı · {1}", list.Count, time);
    }

    private void RetroClearList_Click(object sender, RoutedEventArgs e)
    {
        _media.ClearRecent();
        RetroListScroll.ScrollToTop();
    }
}
