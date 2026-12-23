using System.Globalization;
using MNotification.Services;

namespace MNotification.Tests;

public class CalculatorTests
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    [Theory]
    [InlineData("2+3*4", 14)]
    [InlineData("(3+4)^2", 49)]
    [InlineData("2^3^2", 512)]
    [InlineData("12*1,2", 14.4)]
    [InlineData("12*1.2", 14.4)]
    [InlineData("1.234,5+0,5", 1235)]
    [InlineData("%18 * 200", 36)]
    [InlineData("200*18%", 36)]
    [InlineData("-5+2", -3)]
    [InlineData("√16", 4)]
    [InlineData("sqrt(9)", 3)]
    [InlineData("2(3+4)", 14)]
    public void Islem(string ifade, double beklenen) => Assert.Equal(beklenen, Calculator.Parse(ifade)!.Value, 9);

    [Theory]
    [InlineData("")]
    [InlineData("2+")]
    [InlineData("(2+3")]
    [InlineData("merhaba")]
    public void Gecersiz_ifade_null_doner(string ifade) => Assert.Null(Calculator.Parse(ifade));

    [Theory]
    [InlineData("5 km m", "5.000 m")]
    [InlineData("100 f c", "37,7777777778 °C")]
    [InlineData("2 gb mb", "2.048 MB")]
    [InlineData("1 sa dk", "60 dk")]
    [InlineData("0,1+0,2", "0,3")]
    public void Birim_ve_bicim(string girdi, string beklenen) =>
        Assert.Equal(beklenen, Calculator.Evaluate(girdi, new CurrencyService(), Tr)!.Text);

    [Fact]
    public void Farkli_turden_birimler_cevrilmez() =>
        Assert.Null(Calculator.Evaluate("5 km kg", new CurrencyService(), Tr));

    [Fact]
    public void Kur_yokken_kur_ister() =>
        Assert.True(Calculator.Evaluate("100 usd tl", new CurrencyService(), Tr)!.NeedsRates);

    [Fact]
    public void Doviz_cevirir()
    {
        var fx = new CurrencyService();
        fx.SetRates(new() { ["EUR"] = 1, ["USD"] = 1.25, ["TRY"] = 50 });
        Assert.Equal("4.000 TRY", Calculator.Evaluate("100 usd tl", fx, Tr)!.Text);
        Assert.Equal("4000", Calculator.Evaluate("100 $ ₺", fx, Tr)!.Copy);
    }
}
