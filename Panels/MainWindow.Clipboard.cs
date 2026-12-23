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

// Kopyalananlar sekmesi
public partial class MainWindow
{
    // ---------------------------------------------------------------- kopyalananlar

    private void OnClipChanged(object? sender, EventArgs e)
    {
        if (_closed) return;
        bool any = _host.Clipboard.Items.Count > 0;
        ClipEmpty.Visibility = Vis(!any);
        ClipClearBtn.Visibility = Vis(any);
        ClipHint.Visibility = Vis(any);
    }

    private void ClipItem_Click(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ClipItem item) return;
        _host.Clipboard.Copy(item);
        ClipHint.Text = L("Kopyalandı");
        var reset = MakeTimer(1500, () => ClipHint.Text = L("Tıklayınca yeniden kopyalanır · yalnızca bellekte tutulur"));
        reset.Start();
    }

    private void ClipClear_Click(object sender, RoutedEventArgs e) => _host.Clipboard.Clear();
}
