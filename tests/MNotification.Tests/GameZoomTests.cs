namespace MNotification.Tests;

public sealed class GameZoomTests
{
    [Theory]
    [InlineData(4, 1840, 950, 4)]
    [InlineData(4, 960, 320, 4)]
    [InlineData(4, 959, 950, 3)]  // genişliğe sığmıyor
    [InlineData(4, 1840, 300, 3)] // yüksekliğe sığmıyor
    [InlineData(3, 1840, 950, 3)]
    [InlineData(4, 100, 100, 2)]  // en küçük boyutun altına inmez
    [InlineData(9, 1840, 950, 4)]
    public void Sigan_en_buyuk_kat(int wanted, double width, double height, int expected) =>
        Assert.Equal(expected, PixelGame.FitZoom(wanted, width, height));
}
