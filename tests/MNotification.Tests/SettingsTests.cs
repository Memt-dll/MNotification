using System.IO;
using MNotification.Services;

namespace MNotification.Tests;

/// <summary>Geçici klasörde çalışır; kullanıcının gerçek ayar dosyasına dokunmaz.</summary>
public sealed class SettingsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mnotification-test").FullName;
    private string File1 => Path.Combine(_dir, "settings.json");

    public void Dispose() => Directory.Delete(_dir, true);

    private AppSettings LoadJson(string json)
    {
        File.WriteAllText(File1, json);
        return AppSettings.Load(File1);
    }

    [Fact]
    public void Dosya_yoksa_varsayilanlar() => Assert.Equal(1.0, AppSettings.Load(File1).Scale);

    [Theory]
    [InlineData("{ bozuk")]
    [InlineData("")]
    [InlineData("null")]
    public void Bozuk_dosya_varsayilanlara_doner(string json) =>
        Assert.Equal(AppSettings.AllTabs, LoadJson(json).TabOrder);

    [Fact]
    public void Kaydedip_geri_yukler()
    {
        var s = AppSettings.Load(File1);
        s.Scale = 1.2;
        s.Shortcuts.Add(new Shortcut { Name = "Site", Target = "github.com" });
        s.Save();

        var again = AppSettings.Load(File1);
        Assert.Equal(1.2, again.Scale);
        Assert.Equal("github.com", Assert.Single(again.Shortcuts).Target);
    }

    [Fact]
    public void Gecersiz_degerler_duzeltilir()
    {
        var s = LoadJson("""
            {"Scale":9,"GameZoom":7,"Game":{"Coins":-4,"Owned":["crown","yok","crown"],"Outfit":"armor","Hat":"crown","Knife":true},"PomodoroFocus":0,"PetKind":"ejderha","Shape":"kare","HomeCurrency":"XXX",
             "TabOrder":["weather","olmayan","weather"],"Shortcuts":null}
            """);
        Assert.Equal(AppSettings.MaxScale, s.Scale);
        Assert.Equal(PixelGame.MaxZoom, s.GameZoom);
        // Alınmamış eşya giyilemez
        Assert.Equal((0, "", "crown", false), (s.Game.Coins, s.Game.Outfit, s.Game.Hat, s.Game.Knife));
        Assert.Equal(["crown"], s.Game.Owned);
        Assert.Equal(1, s.PomodoroFocus);
        Assert.Equal(AppSettings.PetDevil, s.PetKind);
        Assert.Equal(AppSettings.ShapeNotch, s.Shape);
        Assert.Equal("", s.HomeCurrency);
        Assert.Empty(s.Shortcuts);
        // Eski sürümden gelen eksik listede bütün sekmeler bir kez bulunur
        Assert.Equal(AppSettings.AllTabs.Order(), s.TabOrder.Order());
    }

    [Fact]
    public void Ice_aktarma_surum_bilgisini_almaz()
    {
        string backup = Path.Combine(_dir, "yedek.json");
        File.WriteAllText(backup, """{"Scale":0.9,"LastVersion":"9.9.9"}""");
        var s = AppSettings.Load(File1);
        s.LastVersion = "1.0.5";
        Assert.True(s.ImportFrom(backup));
        Assert.Equal(0.9, s.Scale);
        Assert.Equal("1.0.5", s.LastVersion);
        Assert.False(s.ImportFrom(Path.Combine(_dir, "yok.json")));
    }
}
