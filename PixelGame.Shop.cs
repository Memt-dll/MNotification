using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MNotification.Services;
using static MNotification.Services.Loc;

namespace MNotification;

/// <summary>Oyunda biriktirilen altınlar ve dükkândan alınanlar (ayar dosyasında saklanır).</summary>
public sealed class GameSave
{
    public int Coins { get; set; }
    /// <summary>Satın alınan eşyaların kimlikleri.</summary>
    public List<string> Owned { get; set; } = new();
    /// <summary>Giyilen kıyafet ve şapka ("" = yok).</summary>
    public string Outfit { get; set; } = "";
    public string Hat { get; set; } = "";
    /// <summary>Bıçak elde mi.</summary>
    public bool Knife { get; set; }
    /// <summary>"Devam et" ile açılacak bölüm (0'dan başlar).</summary>
    public int Level { get; set; }
    /// <summary>Açılan en ileri bölüm.</summary>
    public int Unlocked { get; set; }
    /// <summary>Bu turda her bölümden alınan en çok altın (-1 = bitirilmedi). Aynı altın bir turda iki kez kazanılmaz;
    /// bütün bölümler bitince yeni tur başlar ve altınlar yerine gelir.</summary>
    public List<int> Taken { get; set; } = new();

    internal int TakenAt(int level) => level < Taken.Count ? Math.Max(0, Taken[level]) : 0;

    /// <summary>Bölüm bitti: yeni altınları cüzdana ekler, sonraki bölümü açar.</summary>
    internal void Finish(int level, int coins)
    {
        int count = PixelGame.Levels.Length;
        while (Taken.Count < count) Taken.Add(-1);
        Coins += Math.Max(0, coins - TakenAt(level));
        Taken[level] = Math.Max(Taken[level], coins);
        if (Taken.All(t => t >= 0)) Taken.Clear();
        Unlocked = Math.Max(Unlocked, Math.Min(level + 1, count - 1));
        Level = level + 1 < count ? level + 1 : 0; // oyun bitti: baştan
    }

    /// <summary>Dosyadan gelen değerleri düzeltir: bilinmeyen ya da satın alınmamış eşya giyilemez.</summary>
    internal void Normalize()
    {
        Coins = Math.Clamp(Coins, 0, 99999);
        Owned = (Owned ?? new()).Where(id => PixelGame.ShopItems.Any(i => i.Id == id)).Distinct().ToList();
        if (!Wearable(Outfit, PixelGame.Slot.Outfit)) Outfit = "";
        if (!Wearable(Hat, PixelGame.Slot.Hat)) Hat = "";
        Knife &= Owned.Contains("knife");
        Unlocked = Math.Clamp(Unlocked, 0, PixelGame.Levels.Length - 1);
        Level = Math.Clamp(Level, 0, Unlocked);
        Taken = (Taken ?? new()).Take(PixelGame.Levels.Length).Select(t => Math.Clamp(t, -1, 999)).ToList();
    }

    private bool Wearable(string? id, PixelGame.Slot slot) =>
        id != null && Owned.Contains(id) && PixelGame.ShopItems.Any(i => i.Id == id && i.Slot == slot);
}

// Bölüm sonundaki dükkân: altınla kıyafet, şapka ve bıçak
public sealed partial class PixelGame
{
    internal enum Slot { Outfit, Hat, Knife }
    internal sealed record ShopItem(string Id, string Name, int Price, Slot Slot);

    // Oyunun tamamında en çok 168 altın var (1. bölümde 16): ilk eşya 2-3 bölümde, hepsi birkaç turda alınabilir.
    // Bölüm seçerek kolay bölümden altın kasılamaz (GameSave.Taken)
    internal static readonly ShopItem[] ShopItems =
    {
        new("sweater", "Mavi kazak", 25, Slot.Outfit),
        new("cowboy", "Kovboy şapkası", 45, Slot.Hat),
        new("knife", "Bıçak", 70, Slot.Knife),
        new("ninja", "Ninja", 110, Slot.Outfit),
        new("armor", "Altın zırh", 180, Slot.Outfit),
        new("crown", "Taç", 250, Slot.Hat),
    };

    private readonly Func<GameSave> _getSave;
    private readonly Action _saved;
    private GameSave Save => _getSave();

    private Border _shop = null!;
    private TextBlock _shopCoins = null!, _shopNext = null!;
    private Border _nextBtn = null!;
    private readonly List<(Border Card, Image Icon, TextBlock Info, Border Bar)> _cards = new();
    private int _shopSel; // seçili kart; ShopItems.Length = "Devam" düğmesi
    /// <summary>Dükkân ya da bölüm seçme ekranı açıkken kullanıcı başka pencereye geçti: tıklayana kadar tuşlar yakalanmaz.</summary>
    private bool _shopIdle;

    private static readonly Brush CardBack = Frozen(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
    private static readonly Brush WornBack = Frozen(Color.FromArgb(0x70, 0x3F, 0xA8, 0x5A));
    private static readonly Brush Gold = Frozen(Color.FromRgb(0xFF, 0xD2, 0x3F));
    private static readonly Brush Faded = Frozen(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF));

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private void BuildShop()
    {
        var head = new DockPanel { Margin = new Thickness(4, 0, 4, 4) };
        _shopCoins = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Gold };
        DockPanel.SetDock(_shopCoins, Dock.Right);
        head.Children.Add(_shopCoins);
        head.Children.Add(new TextBlock { Text = L("Dükkân"), FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Brushes.White });

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < ShopItems.Length; i++)
        {
            int index = i;
            var icon = new Image { Width = 40, Height = 44, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.NearestNeighbor);
            var info = new TextBlock { FontSize = 10, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center };
            var stack = new StackPanel();
            stack.Children.Add(icon);
            stack.Children.Add(new TextBlock
            {
                Text = L(ShopItems[i].Name), FontSize = 9, TextAlignment = TextAlignment.Center, Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            stack.Children.Add(info);
            // Biriken altının fiyata oranı
            var bar = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = Gold, HorizontalAlignment = HorizontalAlignment.Left };
            var track = new Border
            {
                Child = bar, Width = BarWidth, Height = 3, CornerRadius = new CornerRadius(1.5), Background = CardBack,
                Margin = new Thickness(0, 2, 0, 1), HorizontalAlignment = HorizontalAlignment.Center,
            };
            stack.Children.Add(track);
            var card = Selectable(stack, () => UseShopCard(index));
            card.Width = 70;
            card.Padding = new Thickness(1, 2, 1, 3);
            row.Children.Add(card);
            _cards.Add((card, icon, info, bar));
        }

        _shopNext = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
        _nextBtn = Selectable(_shopNext, () => UseShopCard(ShopItems.Length));
        _nextBtn.Padding = new Thickness(14, 2, 14, 3);
        _nextBtn.Margin = new Thickness(0, 5, 0, 0);
        _nextBtn.HorizontalAlignment = HorizontalAlignment.Center;

        var all = new StackPanel();
        all.Children.Add(head);
        all.Children.Add(row);
        all.Children.Add(_nextBtn);
        _shop = new Border
        {
            Child = all, Background = new SolidColorBrush(Color.FromArgb(0xE8, 0x10, 0x10, 0x1C)), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(6, 5, 6, 6), Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        _root.Children.Add(_shop);
    }

    private const double BarWidth = 54;

    private void UseShopCard(int index)
    {
        _shopSel = index;
        UseShopSelection();
    }

    private Border Selectable(UIElement child, Action use)
    {
        var b = new Border
        {
            Child = child, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1.5), Margin = new Thickness(2, 0, 2, 0),
            Background = CardBack,
        };
        b.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            WakeShop();
            use();
        };
        return b;
    }

    /// <summary>Kullanıcı dükkâna / bölüm seçmeye döndü: tuşlar yeniden oyuna gelsin.</summary>
    private void WakeShop()
    {
        _shopIdle = false;
        _fg = GetForegroundWindow();
        UpdateHook();
    }

    private void OpenShop()
    {
        _bannerT = 0;
        _shopSel = ShopItems.Length;
        _shopIdle = !_active;
        SetState(State.Shop);
        for (int i = 0; i < ShopItems.Length; i++) _cards[i].Icon.Source = ItemIcon(ShopItems[i]);
        UpdateShop();
    }

    /// <summary>Eşyayı giymiş tilkinin küçük resmi.</summary>
    private BitmapSource ItemIcon(ShopItem item)
    {
        const int w = 20, h = 22, back = 0x2A2C3C;
        bool snowy = _snowy;
        _snowy = false; // Noel şapkası eşyayı örtmesin
        FillRect(0, 0, w, h, back);
        DrawFox(5, 7, false, 0, false, item.Slot == Slot.Outfit ? item.Id : "", item.Slot == Slot.Hat ? item.Id : "", item.Slot == Slot.Knife, 0);
        _snowy = snowy;
        var px = new int[w * h];
        for (int y = 0; y < h; y++) Array.Copy(_pix, y * W, px, y * w, w); // sonraki karede ekran yeniden çizilir
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }

    private static bool IsWorn(GameSave s, ShopItem i) => i.Slot switch
    {
        Slot.Outfit => s.Outfit == i.Id,
        Slot.Hat => s.Hat == i.Id,
        _ => s.Knife,
    };

    private void UpdateShop()
    {
        var save = Save;
        _shopCoins.Text = "● " + save.Coins;
        int next = _level + 1;
        _shopNext.Text = (next >= Levels.Length ? L("Bitir")
            : next % LevelsPerChapter == 0 ? L("Chapter {0}", next / LevelsPerChapter + 1)
            : L("Bölüm {0}", next % LevelsPerChapter + 1)) + "  →";
        for (int i = 0; i < ShopItems.Length; i++)
        {
            var item = ShopItems[i];
            var (card, icon, info, bar) = _cards[i];
            bool owned = save.Owned.Contains(item.Id), worn = IsWorn(save, item);
            info.Text = worn ? L("Çıkar") : owned ? L("Giy")
                : save.Coins >= item.Price ? L("Al") + " · " + item.Price : $"{save.Coins}/{item.Price}";
            ((UIElement)bar.Parent).Visibility = owned ? Visibility.Hidden : Visibility.Visible;
            bar.Width = BarWidth * Math.Min(1.0, (double)save.Coins / item.Price);
            if (item.Slot == Slot.Knife && owned) info.Text = worn ? L("Bırak") : L("Eline al");
            info.Foreground = owned ? Brushes.White : save.Coins >= item.Price ? Gold : Faded;
            icon.Opacity = owned || save.Coins >= item.Price ? 1 : 0.5;
            card.Background = worn ? WornBack : CardBack;
            card.BorderBrush = _shopSel == i ? Brushes.White : Brushes.Transparent;
        }
        _nextBtn.BorderBrush = _shopSel == ShopItems.Length ? Brushes.White : Brushes.Transparent;
    }

    private void MoveShopSelection(int by)
    {
        _shopSel = Mod(_shopSel + by, ShopItems.Length + 1);
        UpdateShop();
    }

    /// <summary>Seçili kartı satın alır / giyer / çıkarır; "Devam" seçiliyse sonraki bölüme geçer.</summary>
    private void UseShopSelection()
    {
        if (_state != State.Shop) return;
        if (_shopSel >= ShopItems.Length) { LeaveShop(); return; }
        var item = ShopItems[_shopSel];
        var save = Save;
        bool worn = IsWorn(save, item);
        if (!save.Owned.Contains(item.Id))
        {
            if (save.Coins < item.Price) { UpdateShop(); return; }
            save.Coins -= item.Price;
            save.Owned.Add(item.Id);
        }
        switch (item.Slot)
        {
            case Slot.Outfit: save.Outfit = worn ? "" : item.Id; break;
            case Slot.Hat: save.Hat = worn ? "" : item.Id; break;
            default: save.Knife = !worn; break;
        }
        _saved();
        UpdateShop();
    }

    private void LeaveShop()
    {
        if (_level >= Levels.Length - 1) { SetState(State.Won); return; }
        EnterLevel(_level + 1);
    }
}
