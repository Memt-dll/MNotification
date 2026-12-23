using MNotification.Services;

namespace MNotification.Tests;

public class VerificationCodeTests
{
    [Theory]
    [InlineData("Banka", "Kodunuz 482913", "482913")]
    [InlineData("Doğrulama kodu", "482913", "482913")]
    [InlineData("Banka", "Doğrulama kodunuz: 482913. Kimseyle paylaşmayın.", "482913")]
    [InlineData("Banka", "Kod:482913", "482913")]
    [InlineData("Banka", "Tek kullanımlık ŞİFRENİZ 4829", "4829")]
    [InlineData("Google", "G-482913 is your Google verification code.", "482913")]
    [InlineData("WhatsApp", "Your code: 123-456", "123456")]
    [InlineData("Instagram", "Hesabını doğrulamak için 123 456 kodunu kullan", "123456")]
    [InlineData("Steam", "Steam Guard code: R4T6Y", "R4T6Y")]
    [InlineData("Banka", "1.250,00 TL tutarındaki işlem için şifreniz 739201", "739201")]
    [InlineData("Banka", "Sonu 1234 ile biten kartınız için onay kodu 739201", "739201")]
    [InlineData("Banka", "23.12.2026 14:05 tarihli işleminizin kodu 739201", "739201")]
    [InlineData("Microsoft", "Use 7391 as your one-time password", "7391")]
    public void Kodu_bulur(string baslik, string metin, string beklenen) =>
        Assert.Equal(beklenen, VerificationCode.Find(baslik, metin));

    [Theory]
    [InlineData("Ayşe", "Akşam 1930 gibi gelirim")]
    [InlineData("Banka", "Hesabınıza 15000 TL geldi")]
    [InlineData("Mağaza", "İndirim kodunuz 20262026")]
    [InlineData("Mağaza", "Promo code 12345678")]
    [InlineData("Uygulama", "Error code 50012")]
    [InlineData("Harita", "Posta kodu 34710")]
    [InlineData("Banka", "Kodu paylaşmayın. Bizi 0 212 444 1234 numaradan arayın")]
    [InlineData("Banka", "Şifreniz 23.12.2026 tarihinde değiştirildi")]
    [InlineData("Banka", "Kod 5000 TL üzerindeki işlemlerde istenir")]
    [InlineData("Takvim", "Kodlama dersi 14:30")]
    [InlineData("", "")]
    public void Kod_olmayani_almaz(string baslik, string metin) =>
        Assert.Null(VerificationCode.Find(baslik, metin));
}
