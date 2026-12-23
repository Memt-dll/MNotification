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

// Takvim sekmesi
public partial class MainWindow
{
    // ---------------------------------------------------------------- takvim

    private void UpdateCalendarUi()
    {
        if (_closed) return;
        var c = _host.Calendar;
        CalendarEmpty.Visibility = Vis(c.Events.Count == 0);
        CalendarProblem.Text = c.Problem ?? "";
        CalendarAccessBtn.Visibility = Vis(c.NoAccess);
    }

    private void OpenCalendarSettings_Click(object sender, RoutedEventArgs e) => OpenUri("ms-settings:privacy-calendar");
    private async void CalendarRefresh_Click(object sender, RoutedEventArgs e) => await _host.Calendar.RefreshAsync();
}
