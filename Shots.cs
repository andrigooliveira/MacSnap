using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MacSnap;

/// <summary>Uma captura ou gravacao. Saved: esta na pasta da pessoa; senao, so nos recentes.</summary>
public sealed class Shot
{
    public string Path { get; set; } = "";
    public bool Saved { get; set; }
    public bool Movie { get; set; }
    public DateTime At { get; set; }
    public double Scale { get; set; } = 1;
    /// <summary>Termina quando o arquivo esta inteiro no disco.</summary>
    internal Task Ready = Task.CompletedTask;
}

/// <summary>Grava as capturas e guarda a lista das ultimas.</summary>
sealed class Gallery(string home)
{
    public const int Most = 30;
    readonly string _list = Path.Combine(home, "recentes.json");
    readonly string _loose = Path.Combine(home, "recentes");
    List<Shot>? _all;

    public event Action? Changed;

    public static string DefaultFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "MacSnap");
    public static string Folder => Settings.Current.Folder is { Length: > 0 } f ? f : DefaultFolder;

    public List<Shot> All => _all ??= Load();

    List<Shot> Load()
    {
        try { return File.Exists(_list) ? (JsonSerializer.Deserialize<List<Shot?>>(File.ReadAllText(_list)) ?? []).OfType<Shot>().Where(s => File.Exists(s.Path)).ToList() : []; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return []; }
    }

    void Keep()
    {
        Directory.CreateDirectory(home);
        File.WriteAllText(_list + ".tmp", JsonSerializer.Serialize(All));
        File.Move(_list + ".tmp", _list, true);
        Changed?.Invoke();
    }

    /// <summary>Um nome livre, com a data. O arquivo pode ir para a pasta da pessoa ou ficar so nos recentes.</summary>
    public string NewPath(string extension, bool movie, bool saved)
    {
        var folder = saved ? Folder : _loose;
        Directory.CreateDirectory(folder);
        var name = (movie ? Tr("Gravação") : Tr("Captura")) + DateTime.Now.ToString(" yyyy-MM-dd HH.mm.ss", System.Globalization.CultureInfo.InvariantCulture);
        var path = Path.Combine(folder, name + extension);
        for (var i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{name} ({i}){extension}");
        return path;
    }

    public Shot Add(BitmapSource image, double scale)
    {
        var s = Settings.Current;
        // JPG nao tem transparencia: uma janela com sombra vai sempre em PNG.
        var jpg = s.Format == ImageFormat.Jpg && image.Format == PixelFormats.Bgr32;
        var shot = new Shot { Path = NewPath(jpg ? ".jpg" : ".png", false, s.AutoSave), Saved = s.AutoSave, At = DateTime.Now, Scale = scale };
        File.WriteAllBytes(shot.Path, []); // segura o nome enquanto a imagem e comprimida
        shot.Ready = Task.Run(() => Encode(image, shot.Path));
        return Put(shot);
    }

    public Shot AddMovie(string path) => Put(new Shot { Path = path, Saved = true, Movie = true, At = DateTime.Now });

    Shot Put(Shot shot)
    {
        All.Insert(0, shot);
        foreach (var old in All.Skip(Most).ToList()) Forget(old);
        Keep();
        return shot;
    }

    void Forget(Shot shot)
    {
        All.Remove(shot);
        // So apaga o que nunca foi para a pasta da pessoa.
        try { if (!shot.Saved && Inside(shot.Path)) File.Delete(shot.Path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    bool Inside(string path) => Path.GetDirectoryName(path)?.Equals(_loose, StringComparison.OrdinalIgnoreCase) == true;

    public void Clear() { foreach (var s in All.ToList()) Forget(s); Keep(); }

    /// <summary>Manda o arquivo para a Lixeira.</summary>
    public void Trash(Shot shot)
    {
        shot.Ready.Wait();
        if (File.Exists(shot.Path)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(shot.Path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        All.Remove(shot);
        Keep();
    }

    /// <summary>Leva dos recentes para a pasta da pessoa.</summary>
    public void Save(Shot shot)
    {
        if (shot.Saved) return;
        shot.Ready.Wait();
        var to = NewPath(Path.GetExtension(shot.Path), shot.Movie, true);
        File.Move(shot.Path, to);
        (shot.Path, shot.Saved) = (to, true);
        Keep();
    }

    /// <summary>Grava por cima, com o que foi feito no editor.</summary>
    public void Replace(Shot shot, BitmapSource image)
    {
        shot.Ready.Wait();
        if (Path.GetExtension(shot.Path).Equals(".jpg", StringComparison.OrdinalIgnoreCase) && image.Format != PixelFormats.Bgr32) image = Flat(image);
        var temp = shot.Path + ".tmp";
        Encode(image, temp, Path.GetExtension(shot.Path));
        File.Move(temp, shot.Path, true);
        Changed?.Invoke();
    }

    static BitmapSource Flat(BitmapSource image)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) { var r = new Rect(0, 0, image.PixelWidth, image.PixelHeight); dc.DrawRectangle(Brushes.White, null, r); dc.DrawImage(image, r); }
        var to = new RenderTargetBitmap(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        to.Render(v);
        to.Freeze();
        return to;
    }

    public static void Encode(BitmapSource image, string path, string? type = null)
    {
        BitmapEncoder e = (type ?? Path.GetExtension(path)).ToLowerInvariant() is ".jpg" or ".jpeg" ? new JpegBitmapEncoder { QualityLevel = 92 } : new PngBitmapEncoder { Interlace = PngInterlaceOption.Off };
        e.Frames.Add(BitmapFrame.Create(image));
        using var to = File.Create(path);
        e.Save(to);
    }

    /// <summary>Le do disco e solta o arquivo. width: ja reduzida, para miniaturas.</summary>
    public static BitmapSource? Open(string path, int width = 0)
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.CreateOptions = BitmapCreateOptions.IgnoreImageCache | BitmapCreateOptions.IgnoreColorProfile;
            b.UriSource = new Uri(path);
            if (width > 0) b.DecodePixelWidth = width;
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException or ArgumentException or COMException) { return null; }
    }
}

/// <summary>A area de transferencia, que outro programa pode estar segurando.</summary>
static class Pasteboard
{
    /// <summary>So nos testes: nao toca no que a pessoa copiou.</summary>
    public static bool Off { get; set; }

    public static bool Text(string text) => Put(new DataObject(DataFormats.UnicodeText, text));

    public static bool Image(BitmapSource image)
    {
        var data = new DataObject();
        data.SetImage(image);
        // Os programas que entendem PNG recebem tambem a transparencia.
        var png = new MemoryStream();
        var e = new PngBitmapEncoder { Interlace = PngInterlaceOption.Off, Frames = { BitmapFrame.Create(image) } };
        e.Save(png);
        data.SetData("PNG", png, false);
        return Put(data);
    }

    public static bool File(string path) { var d = new DataObject(); d.SetFileDropList(new StringCollection { path }); return Put(d); }

    static bool Put(DataObject data)
    {
        if (Off) return true;
        for (var i = 0; ; i++)
            try { Clipboard.SetDataObject(data, true); return true; }
            catch (ExternalException) { if (i == 3) return false; Thread.Sleep(60); }
    }
}
