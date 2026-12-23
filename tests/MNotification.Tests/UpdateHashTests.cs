using MNotification.Services;

namespace MNotification.Tests;

public class UpdateHashTests
{
    private const string Name = "MNotification-Setup-1.0.24.exe";
    private static readonly string Hash = new('a', 64);

    [Theory]
    [InlineData("  ")]
    [InlineData(" *")]
    public void Ozeti_okur(string ayirici) =>
        Assert.Equal(Hash, UpdateService.ParseHash($"{Hash}{ayirici}{Name}\r\n", Name));

    [Fact]
    public void Gecersiz_icerik_reddedilir()
    {
        Assert.Null(UpdateService.ParseHash("", Name));
        Assert.Null(UpdateService.ParseHash(Hash, Name));                       // dosya adı yok
        Assert.Null(UpdateService.ParseHash($"{Hash}  baska.exe", Name));       // başka dosyanın özeti
        Assert.Null(UpdateService.ParseHash($"{Hash[..63]}  {Name}", Name));    // eksik
        Assert.Null(UpdateService.ParseHash($"{Hash[..63]}z  {Name}", Name));   // onaltılık değil
    }
}
