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

// Dosya rafı sekmesi
public partial class MainWindow
{
    // ---------------------------------------------------------------- dosya rafı

    private void OnShelfChanged(object? sender, EventArgs e)
    {
        if (_closed) return;
        bool any = _host.Shelf.Items.Count > 0;
        ShelfEmpty.Visibility = Vis(!any);
        ShelfClearBtn.Visibility = Vis(any);
    }

    private void HookShelfDrop()
    {
        Island.DragEnter += (_, e) =>
        {
            if (_draggingOut || !e.Data.GetDataPresent(DataFormats.FileDrop) || TabShelf.Visibility != Visibility.Visible)
            {
                e.Effects = DragDropEffects.None;
                e.Handled = true;
                return;
            }
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
            _leaveTimer.Stop();
            _hoverTimer.Stop();
            TabShelf.IsChecked = true;
            if (_mode != Mode.Expanded) SetMode(Mode.Expanded);
        };
        Island.DragOver += (_, e) =>
        {
            e.Effects = !_draggingOut && e.Data.GetDataPresent(DataFormats.FileDrop) && TabShelf.Visibility == Visibility.Visible
                ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Island.DragLeave += (_, _) => _leaveTimer.Start();
        Island.Drop += (_, e) =>
        {
            if (!_draggingOut && e.Data.GetData(DataFormats.FileDrop) is string[] files) _host.Shelf.Add(files);
            e.Handled = true;
            _leaveTimer.Start();
        };
    }

    private void ShelfItem_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(this);
        if (e.ClickCount == 2 && (sender as FrameworkElement)?.DataContext is ShelfItem item) OpenUri(item.Path);
    }

    private void ShelfItem_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _draggingOut) return;
        if ((sender as FrameworkElement)?.DataContext is not ShelfItem item) return;
        var d = e.GetPosition(this) - _dragStart;
        if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
        _draggingOut = true;
        try
        {
            var data = new DataObject(DataFormats.FileDrop, new[] { item.Path });
            DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }
        catch (Exception ex) { App.LogError(ex); }
        finally { _draggingOut = false; }
        // Taşındıysa raftan da kaldır
        if (!System.IO.File.Exists(item.Path) && !System.IO.Directory.Exists(item.Path)) _host.Shelf.Remove(item);
        _leaveTimer.Start();
    }

    private void ShelfItem_Remove(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // çentik menüsü açılmasın
        if ((sender as FrameworkElement)?.DataContext is ShelfItem item) _host.Shelf.Remove(item);
    }

    private void ShelfClear_Click(object sender, RoutedEventArgs e) => _host.Shelf.Clear();
}
