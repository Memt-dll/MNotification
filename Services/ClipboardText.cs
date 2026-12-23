using System.IO;
using System.Windows;

namespace MNotification.Services;

/// <summary>Panoya metin koyar; pano o an başka bir uygulamada açıksa birkaç kez dener.</summary>
public static class ClipboardText
{
    /// <param name="secret">
    /// Tek kullanımlık kodlar için: Windows pano geçmişine, buluta ve kopyalananlar listesine girmez.
    /// </param>
    public static bool Set(string text, bool secret = false)
    {
        var data = new DataObject();
        data.SetText(text);
        if (secret)
        {
            data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[4]));
            data.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[4]));
            data.SetData("CanUploadToCloudClipboard", new MemoryStream(new byte[4]));
        }
        for (int i = 0; i < 5; i++)
        {
            try { Clipboard.SetDataObject(data, true); return true; }
            catch { Thread.Sleep(30); }
        }
        return false;
    }
}
