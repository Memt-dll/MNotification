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

// Kısa bildirimler ve göstergeler
public partial class MainWindow
{
    // ---------------------------------------------------------------- kısa bildirim (peek)

    public void Peek(PeekItem item, bool urgent = false)
    {
        if (_closed || _hiddenForFullscreen) return;
        if (urgent)
        {
            // Sırayı beklemeden hemen göster (panel açık olsa bile)
            _hoverTimer.Stop();
            _leaveTimer.Stop();
            ShowPeekNow(item);
            return;
        }
        if (_mode == Mode.Expanded) return;
        if (_mode == Mode.Peek)
        {
            if (_peekQueue.Count < 5) _peekQueue.Enqueue(item);
            return;
        }
        ShowPeekNow(item);
    }

    /// <summary>Ses / parlaklık göstergesi: sırayı beklemez, açık gösterge varsa yerinde günceller.</summary>
    public void ShowOsd(PeekItem item)
    {
        if (_closed || _hiddenForFullscreen || _mode == Mode.Expanded) return;
        // Bir bildirim gösteriliyorsa onu kaybetme: gösterge bitince sıradan devam etsin
        if (_mode == Mode.Peek && !_peekIsOsd && _peekQueue.Count < 5)
            _peekQueue.Enqueue(_peekItem!);
        ShowPeekNow(item, osd: true);
    }

    private void ShowPeekNow(PeekItem p, bool osd = false)
    {
        bool sameOsd = osd && _peekIsOsd && _mode == Mode.Peek;
        _peekIsOsd = osd;
        _peekItem = p;
        PeekActionBtn.Content = p.ActionText;
        PeekActionBtn.Visibility = Vis(p.Action != null);
        PeekTitle.Text = p.Title;
        PeekText.Text = p.Text;
        PeekArtBrush.ImageSource = p.Image;
        PeekGlyph.Text = p.Image == null ? p.Glyph : "";
        _peekClick = p.Click;
        PeekView.Cursor = p.Click != null ? Cursors.Hand : null;

        bool level = p.Level != null;
        bool levelChanged = (PeekLevel.Visibility == Visibility.Visible) != level;
        PeekLevel.Visibility = Vis(level);
        if (level)
        {
            double w = Math.Max(0, PeekLevel.ActualWidth > 0 ? PeekLevel.ActualWidth : 300);
            PeekLevelFill.Width = w * Math.Clamp(p.Level!.Value, 0, 1);
        }

        // Gösterge yerinde güncellenir (yanıp sönmesin)
        if (!sameOsd || levelChanged)
        {
            if (_mode == Mode.Peek) PeekView.Opacity = 0;
            SetMode(Mode.Peek);
            _peekClick = p.Click;
        }
        _peekTimer.Interval = TimeSpan.FromMilliseconds(osd ? 1600 : p.Action != null ? 6000 : 3500);
        _peekTimer.Stop();
        _peekTimer.Start();
    }

    /// <summary>Düğmeli bildirim ekranda mı: üzerine gelince panel açılmaz ve süre dolsa da kapanmaz (düğmeye basılabilsin).</summary>
    private bool PeekHasAction => _mode == Mode.Peek && _peekItem?.Action != null;

    private void PeekAction_Click(object sender, RoutedEventArgs e)
    {
        var action = _peekItem?.Action;
        if (_peekQueue.Count > 0) ShowPeekNow(_peekQueue.Dequeue());
        else SetMode(Mode.Compact);
        action?.Invoke();
    }
}
