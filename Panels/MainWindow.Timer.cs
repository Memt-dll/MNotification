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

// Zamanlayıcı sekmesi
public partial class MainWindow
{
    // ---------------------------------------------------------------- zamanlayıcı

    private void UpdateTimerUi()
    {
        if (_closed) return;
        var t = _host.Timer;
        bool wasActive = CompactTimer.Visibility == Visibility.Visible;
        CompactTimer.Visibility = Vis(t.Active);
        string text = TimerService.Format(t.Shown);
        CompactTimerText.Text = text;
        TimerBig.Text = t.Active ? text : "0:00";
        TimerPhase.Text = t.PhaseText;
        TimerPlayBtn.Content = t.Running ? "" : "";
        PomodoroText.Text = $"Pomodoro · {_settings.PomodoroFocus}/{_settings.PomodoroBreak}";
        LapBtn.Visibility = Vis(t.IsStopwatch);
        LapText.Visibility = Vis(t.IsStopwatch && t.Laps.Count > 0);
        if (t.IsStopwatch && t.Laps.Count > 0)
            LapText.Text = string.Join("  ·  ", t.Laps.Take(3).Select((l, i) => $"{t.Laps.Count - i}. {TimerService.Format(l)}"));
        double track = (TimerFill.Parent as FrameworkElement)?.ActualWidth ?? 0;
        // Kronometrede çubuk her dakika dolup boşalır (saniye göstergesi)
        TimerFill.Width = t.IsStopwatch ? track * (t.Elapsed.TotalSeconds % 60) / 60
            : t.Active && t.Total.TotalSeconds > 0
            ? track * Math.Clamp(1 - t.Remaining.TotalSeconds / t.Total.TotalSeconds, 0, 1) : 0;
        if (wasActive != t.Active && _mode == Mode.Compact && IsLoaded) SetMode(Mode.Compact);
    }

    private void TimerPreset_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string s && int.TryParse(s, out int min))
            _host.Timer.StartCountdown(TimeSpan.FromMinutes(min));
    }

    private void TimerAdd_Click(object sender, RoutedEventArgs e) => _host.Timer.Add(TimeSpan.FromMinutes(1));
    private void Pomodoro_Click(object sender, RoutedEventArgs e) => _host.Timer.StartPomodoro();
    private void Stopwatch_Click(object sender, RoutedEventArgs e) => _host.Timer.StartStopwatch();
    private void Lap_Click(object sender, RoutedEventArgs e) => _host.Timer.Lap();
    private void TimerStop_Click(object sender, RoutedEventArgs e) => _host.Timer.Stop();

    private void TimerPlay_Click(object sender, RoutedEventArgs e)
    {
        if (_host.Timer.Active) _host.Timer.PauseResume();
        else _host.Timer.StartCountdown(TimeSpan.FromMinutes(5));
    }
}
