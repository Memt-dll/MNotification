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

// Sistem sekmesi
public partial class MainWindow
{
    // ---------------------------------------------------------------- sistem

    private void UpdateStatsUi()
    {
        if (_closed || !_statsOn) return;
        var s = _host.Stats;
        CpuText.Text = $"%{s.CpuNow:0}";
        MemText.Text = $"%{s.MemPercent:0}";
        MemDetail.Text = L("{0:0.0} / {1:0} GB kullanımda", s.MemUsedGb, s.MemTotalGb);
        double memTrack = (MemFill.Parent as FrameworkElement)?.ActualWidth ?? 0;
        MemFill.Width = memTrack * s.MemPercent / 100;
        NetDown.Text = "↓ " + StatsService.Speed(s.DownKBs);
        NetUp.Text = "↑ " + StatsService.Speed(s.UpKBs);
        double w = Math.Max(10, (CpuSpark.Parent as FrameworkElement)?.ActualWidth ?? 120);
        CpuSpark.Data = StatsService.Spark(s.Cpu, 100, w, CpuSpark.Height);
        NetSpark.Data = StatsService.Spark(s.Net, 64, w, NetSpark.Height);
    }

    private async void FreeMem_Click(object sender, RoutedEventArgs e)
    {
        FreeMemBtn.IsEnabled = false;
        FreeMemText.Text = L("Boşaltılıyor…");
        long freed = 0;
        try { freed = await StatsService.FreeMemoryAsync(); }
        catch (Exception ex) { App.LogError(ex); }
        if (_closed) return;
        double mb = Math.Max(0, freed) / 1048576.0;
        FreeMemText.Text = mb < 1 ? L("Zaten boş")
            : L("{0} boşaltıldı", mb >= 1024 ? $"{mb / 1024:0.0} GB" : $"{mb:0} MB");
        var reset = MakeTimer(3500, () =>
        {
            FreeMemText.Text = L("Belleği boşalt");
            FreeMemBtn.IsEnabled = true;
        });
        reset.Start();
    }
}
