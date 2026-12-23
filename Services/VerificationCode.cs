using System.Text.RegularExpressions;

namespace MNotification.Services;

/// <summary>
/// Bildirim metnindeki tek kullanımlık doğrulama kodunu bulur: "Kodunuz 482913", "123-456 is your code".
/// Yakınında "kod / şifre / code / OTP" gibi bir sözcük olmayan sayılar (tutar, tarih, telefon) alınmaz.
/// </summary>
public static class VerificationCode
{
    private const RegexOptions Opt = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;

    private static readonly Regex Keyword = new(
        @"(?<!\p{L})(?:kod(?:u\p{L}{0,6})?|şifre\p{L}{0,6}|parola\p{L}{0,6}|doğrulama|(?:pass)?codes?(?!\s+(?:review|block|freeze))|" +
        @"otp|pin|verification|one[- ]time\s+password|einmalcode)(?!\p{L})", Opt);

    /// <summary>Doğrulama kodu olmayan "kod"lar: indirim kodu, posta kodu, error code…</summary>
    private static readonly Regex NotVerification = new(
        @"(?:indirim|kupon|promosyon|kampanya|hediye|posta|hata|alan|ürün|takip|sipariş|rezervasyon|referans|davet|kaynak|kare|" +
        @"discount|coupon|promo|gift|postal|zip|area|error|status|exit|tracking|order|product|booking|reference|referral|invite|source|country|qr|bar)" +
        @"\p{L}{0,4}[\s-]*$", Opt);

    // 482913 · 482 913 · 482-913 · G-482913; tarih, saat, tutar, telefon ve kart numarası parçaları dışarıda kalır
    private static readonly Regex Digits = new(
        @"(?<![\p{L}\d*#+])(?<!\d[.,:/-])(?<!\d{3}[ -])(?<![₺$€£]\s?)" +
        @"(?:\d{3}[ -]\d{3}|\d{4,8})" +
        @"(?![\p{L}\d*])(?![.,:/-]\d)(?! \d{2})" +
        @"(?!\s*(?:tl|try|₺|\$|€|£|usd|eur|lira|puan|dakika|dk|saniye|sn|saat|gün|minutes?|min|seconds?|sec|hours?|days?)(?!\p{L}))" +
        @"(?!\s*(?:ile|ıle)\s+biten)", Opt);

    /// <summary>"sonu 1234", "ending in 1234": kart numarasının sonu.</summary>
    private static readonly Regex CardEnd = new(@"(?:sonu|son\s+(?:4|dört)\s+hane\p{L}*|ending(?:\s+(?:in|with))?)\s*:?\s*$", Opt);

    // Harf + rakam karışık kodlar (ör. Steam: R4T6Y): yalnızca büyük harfli ve sözcüğün hemen ardındaysa
    private static readonly Regex Mixed = new(@"(?<![\p{L}\d-])(?=[A-Z]*\d)(?=\d*[A-Z])[A-Z\d]{5,8}(?![\p{L}\d-])",
        RegexOptions.CultureInvariant);

    private const int MaxGap = 90, MaxMixedGap = 14;

    /// <summary>Bulunan kod (boşluk ve tire olmadan) ya da null.</summary>
    public static string? Find(string title, string body)
    {
        // Türkçe büyük İ kültürden bağımsız karşılaştırmada i ile eşleşmez
        string text = (title + "\n" + body).Replace('İ', 'i');

        var keys = Keyword.Matches(text)
            .Where(k => !NotVerification.IsMatch(text[..k.Index]))
            .ToList();
        if (keys.Count == 0) return null;

        string? best = null;
        int bestGap = int.MaxValue;
        void Consider(string code, int gap, int max)
        {
            if (gap > max || gap >= bestGap) return;
            bestGap = gap;
            best = code;
        }

        foreach (Match m in Digits.Matches(text))
        {
            if (CardEnd.IsMatch(text[..m.Index])) continue;
            string code = m.Value.Replace(" ", "").Replace("-", "");
            // 2026 gibi yıllar yalnızca sözcüğün dibindeyse kod sayılır
            bool year = code.Length == 4 && (code.StartsWith("19") || code.StartsWith("20"));
            foreach (var k in keys) Consider(code, Gap(k, m), year ? MaxMixedGap : MaxGap);
        }
        foreach (Match m in Mixed.Matches(text))
            foreach (var k in keys)
                if (m.Index > k.Index) Consider(m.Value, Gap(k, m), MaxMixedGap);
        return best;
    }

    private static int Gap(Match key, Match code) =>
        code.Index >= key.Index + key.Length ? code.Index - (key.Index + key.Length)
        : key.Index >= code.Index + code.Length ? key.Index - (code.Index + code.Length)
        : 0;
}
