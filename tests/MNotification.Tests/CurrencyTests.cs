using System.Globalization;
using MNotification.Services;

namespace MNotification.Tests;

public class CurrencyTests
{
    private static CurrencyService Fx(double? gold = null)
    {
        var fx = new CurrencyService();
        fx.SetRates(new() { ["EUR"] = 1, ["USD"] = 1.25, ["GBP"] = 0.8, ["CHF"] = 1, ["TRY"] = 50 }, gold);
        return fx;
    }

    [Fact]
    public void Capraz_kur()
    {
        Assert.Equal(40, Fx().Convert(1, "USD", "TRY")!.Value, 9);
        Assert.Equal(1, Fx().Convert(40, "TRY", "USD")!.Value, 9);
    }

    [Fact]
    public void Bilinmeyen_kur_null() => Assert.Null(Fx().Convert(1, "USD", "XXX"));

    [Fact]
    public void Kur_yokken_liste_bos() =>
        Assert.Empty(new CurrencyService().Rates("TRY", CultureInfo.InvariantCulture));

    [Fact]
    public void Ana_para_listede_yok_ve_gram_altin_onstan_hesaplanir()
    {
        var rates = Fx(gold: 3110.34768).Rates("TRY", CultureInfo.InvariantCulture); // gramı 100 USD
        Assert.Equal(new[] { "USD", "EUR", "GBP" }, rates.Take(3).Select(r => r.Code));
        Assert.Equal("4,000.00 ₺", rates[3].Value);
        Assert.Equal(4, rates.Count); // gümüş fiyatı yoksa satırı da yok
    }
}
