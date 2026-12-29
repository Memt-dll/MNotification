using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static MNotification.Services.Loc;

namespace MNotification;

// Bölüm seçme ekranı: açılan bölümler, kalan altınlar ve kaldığı yer
public sealed partial class PixelGame
{
    /// <summary>Bölümdeki en çok altın (kutulardakiler dahil).</summary>
    internal static readonly int[] LevelCoins =
        Levels.Select(l => l.SelectMany(c => c).Sum(row => row.Count(ch => ch is 'o' or '?'))).ToArray();

    private static readonly Brush HereBack = Frozen(Color.FromArgb(0x90, 0xD8, 0x4A, 0x24));

    private Border _select = null!, _backBtn = null!;
    private readonly List<(Border Card, TextBlock Name, TextBlock Info)> _levelCards = new();
    private int _selectSel;                  // seçili bölüm; Levels.Length = "Geri" düğmesi
    private State _selectFrom = State.Title; // "Geri" buraya döner

    private void BuildSelect()
    {
        var head = new DockPanel { Margin = new Thickness(4, 0, 4, 4) };
        var hint = new TextBlock { Text = L("● Bu turda kalan altın"), FontSize = 9, Foreground = Gold, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(hint, Dock.Right);
        head.Children.Add(hint);
        head.Children.Add(new TextBlock { Text = L("Bölüm seç"), FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Brushes.White });

        var all = new StackPanel();
        all.Children.Add(head);
        for (int start = 0; start < Levels.Length; start += LevelsPerChapter)
        {
            int chapter = start / LevelsPerChapter + 1;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 3) };
            var title = new StackPanel { Width = 66, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            title.Children.Add(new TextBlock { Text = L("Chapter {0}", chapter), FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
            title.Children.Add(new TextBlock { Text = ChapterName(chapter), FontSize = 9, Foreground = Faded, TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(title);
            for (int i = start; i < start + LevelsPerChapter; i++)
            {
                int index = i;
                var name = new TextBlock { FontSize = 11, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center, Foreground = Brushes.White };
                var info = new TextBlock { FontSize = 8, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center };
                var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                stack.Children.Add(name);
                stack.Children.Add(info);
                var card = Selectable(stack, () =>
                {
                    if (index > Save.Unlocked) return;
                    _selectSel = index;
                    UseLevelSelection();
                });
                card.Width = 35;
                card.Height = 30;
                card.Margin = new Thickness(1.5, 0, 1.5, 0);
                row.Children.Add(card);
                _levelCards.Add((card, name, info));
            }
            all.Children.Add(row);
        }

        _backBtn = Selectable(new TextBlock { Text = "←  " + L("Geri"), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White }, () =>
        {
            _selectSel = Levels.Length;
            UseLevelSelection();
        });
        _backBtn.Padding = new Thickness(14, 1, 14, 2);
        _backBtn.HorizontalAlignment = HorizontalAlignment.Center;
        all.Children.Add(_backBtn);

        _select = new Border
        {
            Child = all, Background = new SolidColorBrush(Color.FromArgb(0xE8, 0x10, 0x10, 0x1C)), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(6, 4, 6, 5), Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        _root.Children.Add(_select);
    }

    private static string ChapterName(int chapter) => chapter switch
    {
        1 => L("Tilki Koşusu"),
        2 => L("Ateş Mağarası"),
        _ => L("Gök Kalesi"),
    };

    private void OpenSelect()
    {
        if (_state is not (State.Title or State.Paused or State.Won)) return;
        _selectFrom = _state;
        _selectSel = _state == State.Paused ? Math.Min(_level, Save.Unlocked) : Save.Level;
        SetState(State.Select);
        WakeShop();
        UpdateSelect();
    }

    private void UpdateSelect()
    {
        var save = Save;
        int here = _selectFrom == State.Paused ? _level : save.Level;
        for (int i = 0; i < _levelCards.Count; i++)
        {
            var (card, name, info) = _levelCards[i];
            bool open = i <= save.Unlocked;
            int left = Math.Max(0, LevelCoins[i] - save.TakenAt(i));
            name.Text = (i % LevelsPerChapter + 1).ToString();
            info.Text = !open ? "\uE72E" : left > 0 ? "● " + left : "✓"; // kilit
            info.FontFamily = open ? name.FontFamily : new FontFamily("Segoe MDL2 Assets");
            info.Foreground = open && left > 0 ? Gold : Faded;
            card.Opacity = open ? 1 : 0.4;
            card.Cursor = open ? Cursors.Hand : Cursors.Arrow;
            card.Background = open && i == here ? HereBack : CardBack;
            card.BorderBrush = _selectSel == i ? Brushes.White : Brushes.Transparent;
        }
        _backBtn.BorderBrush = _selectSel == Levels.Length ? Brushes.White : Brushes.Transparent;
    }

    /// <summary>Klavyeyle gezinme: yalnızca açık bölümler ve "Geri".</summary>
    private void MoveLevelSelection(int by)
    {
        int last = Save.Unlocked, back = Levels.Length;
        if (Math.Abs(by) == 1)
        {
            int at = _selectSel == back ? last + 1 : _selectSel;
            at = Mod(at + by, last + 2);
            _selectSel = at > last ? back : at;
        }
        else if (_selectSel == back) _selectSel = by < 0 ? last : 0;
        else
        {
            int to = _selectSel + by;
            _selectSel = to < 0 || to > last ? back : to;
        }
        UpdateSelect();
    }

    private void UseLevelSelection()
    {
        if (_state != State.Select) return;
        if (_selectSel >= Levels.Length) SetState(_selectFrom);
        else if (_selectSel <= Save.Unlocked) StartLevel(_selectSel);
    }
}
