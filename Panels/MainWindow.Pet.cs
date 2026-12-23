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

// Panel karakteri ve yılbaşı süsleri
public partial class MainWindow
{
    // ---------------------------------------------------------------- panel karakteri

    /// <summary>Açık panelde sekme şeridinin altında kalan içerik (212) + alt boşluk (11).</summary>
    private const double ExpandedContentAndBottom = 223;

    /// <summary>Sekme şeridinin üstündeki boşluk: karakter açıksa onun boyu kadar, kapalıysa 10.</summary>
    private double PetTopSpace() => Math.Max(
        _settings.ShowPet ? Math.Ceiling(PanelPet.SpaceAbove(_settings.PetScale) + 1) : 10,
        _settings.ShowXmas ? 34 : 10); // yılbaşı ağacı sağ üstte sekmelerin üstüne binmesin

    private void ApplyPet()
    {
        _pet.Configure(_settings.PetKind, _settings.PetScale);
        _pet.Enabled = _settings.ShowPet;
        _pet.Festive = _settings.ShowXmas; // yılbaşında karakterin başında Noel Baba şapkası
        _game.Snowy = _settings.ShowXmas;  // yılbaşında oyun karlı
        bool xmasChanged = _xmas.Enabled != _settings.ShowXmas;
        _xmas.Island = IsIsland;
        _xmas.Enabled = _settings.ShowXmas;
        _xmas.ShowTree = _mode != Mode.Peek;
        if (xmasChanged && _mode == Mode.Compact && IsLoaded) SetMode(Mode.Compact); // ağaç için genişlik
        double top = PetTopSpace();
        bool resized = Math.Abs(ExpandedView.Margin.Top - top) > 0.1;
        ExpandedView.Margin = new Thickness(16, top, 16, 11);
        CompactView.Margin = new Thickness(10, 0, 12 + (_settings.ShowXmas ? XmasDecor.CompactTreeSpace : 0), 0);
        SetTile(PetTile, _settings.ShowPet);
        PetTileState.Text = OnOff(_settings.ShowPet);
        SetTile(XmasTile, _settings.ShowXmas);
        XmasTileState.Text = OnOff(_settings.ShowXmas);
        if (resized && _mode == Mode.Expanded && IsLoaded) SetMode(Mode.Expanded);
    }

    private void PetTile_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowPet = !_settings.ShowPet;
        _settings.Save(); // ayarlar penceresi ve diğer ekranlar da güncellensin
    }

    private void XmasTile_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowXmas = !_settings.ShowXmas;
        _settings.Save();
    }
}
