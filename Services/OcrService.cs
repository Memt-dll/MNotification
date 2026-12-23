using System.IO;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace MNotification.Services;

/// <summary>
/// Resimdeki yazıyı okur. Windows'un kendi OCR'ı kullanılır: internet gerekmez, görüntü bilgisayardan çıkmaz.
/// Yalnızca istenince çalışır (her ekran görüntüsünde değil).
/// </summary>
public static class OcrService
{
    public enum Status { Ok, NoText, NoLanguage, Failed }

    public static async Task<(Status Status, string Text)> ReadAsync(byte[] image)
    {
        try
        {
            // Kullanıcının Windows dillerinden OCR'ı yüklü olan ilki; hiçbiri yüklü değilse null
            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null) return (Status.NoLanguage, "");

            using var ms = new MemoryStream(image);
            using var stream = ms.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(stream);

            double scale = Scale(decoder.PixelWidth, decoder.PixelHeight, OcrEngine.MaxImageDimension);
            var transform = new BitmapTransform
            {
                ScaledWidth = Math.Max(1, (uint)(decoder.PixelWidth * scale)),
                ScaledHeight = Math.Max(1, (uint)(decoder.PixelHeight * scale)),
                InterpolationMode = BitmapInterpolationMode.Fant
            };
            using var bmp = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                transform, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);

            var result = await engine.RecognizeAsync(bmp);
            string text = string.Join(Environment.NewLine, result.Lines.Select(l => l.Text)).Trim();
            return text.Length > 0 ? (Status.Ok, text) : (Status.NoText, "");
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            return (Status.Failed, "");
        }
    }

    /// <summary>
    /// Ekran yazıları küçüktür; küçük görüntüler 2 kat büyütülünce çok daha doğru okunur.
    /// Büyük görüntüler ise OCR'ın kabul ettiği en büyük boyuta küçültülür.
    /// </summary>
    internal static double Scale(uint width, uint height, uint max)
    {
        double longest = Math.Max(1, Math.Max(width, height));
        double wanted = longest <= 2000 ? 2 : 1;
        return Math.Min(wanted, max / longest);
    }
}
