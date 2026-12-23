using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MNotification.Services;
using Windows.Media.Ocr;

namespace MNotification.Tests;

public class OcrTests
{
    [Theory]
    [InlineData(400, 200, 2)]
    [InlineData(3840, 2160, 1)]
    [InlineData(20000, 100, 0.5)]
    public void Olcek(uint w, uint h, double beklenen) => Assert.Equal(beklenen, OcrService.Scale(w, h, 10000));

    [Fact]
    public async Task Resimdeki_yaziyi_okur()
    {
        // Derleme sunucusunda OCR dil paketi olmayabilir
        if (OcrEngine.TryCreateFromUserProfileLanguages() == null) return;

        var (status, text) = await OcrService.ReadAsync(Render("Hello World 12345"));
        Assert.Equal(OcrService.Status.Ok, status);
        Assert.Contains("Hello World 12345", text);
        Assert.Equal(OcrService.Status.NoText, (await OcrService.ReadAsync(Render(""))).Status);
    }

    private static byte[] Render(string text)
    {
        byte[] png = null!;
        var t = new Thread(() =>
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 400, 80));
                dc.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 16, Brushes.Black, 1), new Point(20, 25));
            }
            var bmp = new RenderTargetBitmap(400, 80, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(v);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            enc.Save(ms);
            png = ms.ToArray();
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        return png;
    }
}
