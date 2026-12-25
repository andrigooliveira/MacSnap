using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace MacSnap;

/// <summary>Le o texto de uma imagem com o leitor do proprio Windows: nada sai do computador.</summary>
static class Reader
{
    public static async Task Copy(BitmapSource image, Screen screen)
    {
        var text = await Read(image);
        if (text is null) Toast.Show("warn", Tr("O Windows não tem o leitor de texto do seu idioma"), Tr("Ele vem com o pacote de idioma, nas Configurações do Windows."), screen);
        else if (text == "") Toast.Show("text-scan", Tr("Nenhum texto encontrado"), "", screen);
        else if (Pasteboard.Text(text)) Toast.Show("check", Tr("Texto copiado"), text, screen);
        else Toast.Show("warn", Tr("Outro programa está usando a área de transferência"), "", screen);
    }

    /// <summary>null: falta o leitor no Windows.</summary>
    public static async Task<string?> Read(BitmapSource image)
    {
        if (OcrEngine.TryCreateFromUserProfileLanguages() is not { } engine) return null;
        // Letra pequena de tela sai bem melhor ampliada.
        var most = (double)OcrEngine.MaxImageDimension;
        var k = Math.Min(image.PixelHeight < 1200 && image.PixelWidth < 2000 ? 2 : 1, Math.Min(most / image.PixelWidth, most / image.PixelHeight));
        BitmapSource ready = k == 1 ? image : new TransformedBitmap(image, new ScaleTransform(k, k));
        if (ready.Format != PixelFormats.Bgr32) ready = new FormatConvertedBitmap(ready, PixelFormats.Bgr32, null, 0);
        int w = ready.PixelWidth, h = ready.PixelHeight;
        var raw = new byte[w * h * 4];
        ready.CopyPixels(raw, w * 4, 0);
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(raw.AsBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Ignore);
        var result = await engine.RecognizeAsync(bitmap);
        var text = new StringBuilder();
        // Chines e japones nao separam as palavras.
        var tight = engine.RecognizerLanguage.LanguageTag is var tag && (tag.StartsWith("zh") || tag.StartsWith("ja"));
        foreach (var line in result.Lines) text.AppendLine(tight ? string.Concat(line.Words.Select(x => x.Text)) : line.Text);
        return text.ToString().TrimEnd();
    }
}
