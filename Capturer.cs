using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace MacSnap;

/// <summary>Do atalho ate o resultado: abre a escolha, fotografa e entrega na miniatura.</summary>
sealed class Capturer(Gallery gallery)
{
    Session? _session;
    Recorder? _recorder;
    bool _busy;
    (RECT Area, Screen Screen)? _last;

    public bool Busy => _busy || _session is not null || _recorder is not null;
    public Session? Session => _session;
    public Recorder? Recorder => _recorder;
    public Gallery Gallery => gallery;
    internal Exception? Failed { get; private set; }
    /// <summary>Comecou ou parou de gravar.</summary>
    public event Action? RecordingChanged;

    /// <summary>Clicar no atalho de novo durante a escolha a cancela; durante a gravacao, o de gravar encerra.</summary>
    public void Run(Mode mode)
    {
        if (_recorder is { } r) { if (mode is Mode.Record or Mode.Bar) r.Finish(); if (mode is not (Mode.Area or Mode.Window or Mode.Screen or Mode.Repeat)) return; }
        if (_session is { } open) { open.Finish(null); return; }
        Guard(() => Start(mode));
    }

    /// <summary>Com a escolha ja feita, sem abrir o veu.</summary>
    internal void Run(Choice c) => Guard(() => Take(c));

    async void Guard(Func<Task> work)
    {
        if (_busy) return;
        _busy = true;
        try { await work(); }
        catch (Exception e) when (e is OutOfMemoryException or System.ComponentModel.Win32Exception or System.IO.IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            Failed = e;
            Toast.Show("warn", Tr("Não deu certo"), e.Message);
        }
        finally { _busy = false; Lean.Soon(); }
    }

    async Task Start(Mode mode)
    {
        if (mode == Mode.Screen)
        {
            var s = Screens.UnderMouse();
            await Wait(s);
            Deliver(Screens.Grab(s.Bounds, Settings.Current.Cursor), s);
            return;
        }
        if (mode == Mode.Repeat && _last is { } last)
        {
            await Wait(last.Screen);
            Deliver(Screens.Grab(last.Area, Settings.Current.Cursor), last.Screen);
            return;
        }
        var pick = mode switch { Mode.Window => Pick.Window, Mode.Record => Pick.RecordArea, Mode.Text => Pick.Text, Mode.Scroll => Pick.Scroll, _ => Pick.Area };
        _session = new Session(pick, mode is Mode.Bar or Mode.Record);
        Choice? c;
        try { c = await _session.Result; }
        finally { _session = null; }
        if (c is not null) await Take(c);
    }

    /// <summary>O que foi escolhido vira captura, texto ou gravacao.</summary>
    async Task Take(Choice c)
    {
        switch (c.Pick)
        {
            case Pick.Text: await Reader.Copy(Cut(c), c.Screen); break;
            case Pick.Scroll: await ScrollFrom(c); break;
            case Pick.RecordArea or Pick.RecordScreen: await Record(c); break;
            default: await Photo(c); break;
        }
    }

    static BitmapSource Cut(Choice c) => Crop(c.Frozen, new(c.Area.Left - c.Screen.Bounds.Left, c.Area.Top - c.Screen.Bounds.Top, c.Area.Width, c.Area.Height));

    /// <summary>Uma copia so do pedaco: um recorte do WPF seguraria a tela inteira na memoria.</summary>
    public static BitmapSource Crop(BitmapSource from, Int32Rect r)
    {
        int x = Math.Clamp(r.X, 0, from.PixelWidth - 1), y = Math.Clamp(r.Y, 0, from.PixelHeight - 1);
        r = new(x, y, Math.Clamp(r.X + r.Width - x, 1, from.PixelWidth - x), Math.Clamp(r.Y + r.Height - y, 1, from.PixelHeight - y));
        var raw = GC.AllocateUninitializedArray<byte>(r.Width * r.Height * 4);
        from.CopyPixels(r, raw, r.Width * 4, 0);
        var to = BitmapSource.Create(r.Width, r.Height, 96, 96, from.Format, null, raw, r.Width * 4);
        to.Freeze();
        return to;
    }

    async Task Photo(Choice c)
    {
        var s = Settings.Current;
        if (c.Pick != Pick.Window) _last = (c.Area, c.Screen);
        var waited = await Wait(c.Screen);
        BitmapSource image;
        if (c.Window is { } w)
        {
            var clean = await Screens.Grab(w);
            image = clean ?? (waited ? Screens.Grab(Visible(w.Bounds, c.Screen.Bounds)) : Crop(c.Frozen, new(w.Bounds.Left - c.Screen.Bounds.Left, w.Bounds.Top - c.Screen.Bounds.Top, w.Bounds.Width, w.Bounds.Height)));
            if (!w.Maximized) image = Dress(image, c.Screen.Scale, clean is not null, s.WindowShadow);
        }
        // Sem espera nem cursor, vale a foto congelada: e exatamente o que a pessoa viu.
        else image = waited || s.Cursor ? Screens.Grab(c.Area, s.Cursor) : Cut(c);
        Deliver(image, c.Screen);
    }

    static RECT Visible(RECT a, RECT b) => new() { Left = Math.Max(a.Left, b.Left), Top = Math.Max(a.Top, b.Top), Right = Math.Min(a.Right, b.Right), Bottom = Math.Min(a.Bottom, b.Bottom) };

    /// <summary>Cantos redondos e, como no Mac, a sombra em volta com o fundo transparente.</summary>
    internal static BitmapSource Dress(BitmapSource image, double scale, bool round, bool shadow)
    {
        double w = image.PixelWidth, h = image.PixelHeight, corner = round && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) ? 8 * scale : 0;
        double side = shadow ? Math.Round(44 * scale) : 0, top = shadow ? Math.Round(30 * scale) : 0, bottom = shadow ? Math.Round(58 * scale) : 0;
        if (corner == 0 && !shadow) return image;
        var at = new Rect(side, top, w, h);
        var all = new ContainerVisual();
        if (shadow)
        {
            var under = new DrawingVisual { Effect = new DropShadowEffect { BlurRadius = 44 * scale, ShadowDepth = 14 * scale, Direction = 270, Opacity = 0.5, RenderingBias = RenderingBias.Quality } };
            using (var dc = under.RenderOpen()) dc.DrawRoundedRectangle(Brushes.Black, null, Rect.Inflate(at, -1, -1), corner, corner);
            all.Children.Add(under);
        }
        var over = new DrawingVisual();
        using (var dc = over.RenderOpen())
        {
            dc.PushClip(new RectangleGeometry(at, corner, corner));
            dc.DrawImage(image, at);
        }
        all.Children.Add(over);
        var to = new RenderTargetBitmap((int)(w + side * 2), (int)(h + top + bottom), 96, 96, PixelFormats.Pbgra32);
        to.Render(all);
        to.Freeze();
        return to;
    }

    static async Task<bool> Wait(Screen screen)
    {
        if (Settings.Current.Delay <= 0) return false;
        await Countdown.Run(screen, Settings.Current.Delay);
        return true;
    }

    /// <summary>Copia, guarda, faz o som e mostra a miniatura.</summary>
    public Shot Deliver(BitmapSource image, Screen screen)
    {
        var s = Settings.Current;
        var shot = gallery.Add(image, screen.Scale);
        var copied = s.AutoCopy && Pasteboard.Image(image);
        if (s.Sound) Shutter.Play();
        if (s.ShowCard) new Card(this, shot, image, screen).Come();
        else Toast.Show("check", copied ? Tr("Captura copiada") : Tr("Captura guardada"), System.IO.Path.GetFileName(shot.Path), screen);
        return shot;
    }

    async Task ScrollFrom(Choice c)
    {
        var image = await Scroller.Run(c.Area, c.Screen);
        if (image is not null) Deliver(image, c.Screen);
    }

    async Task Record(Choice c)
    {
        var s = Settings.Current;
        var gif = s.Movie == MovieFormat.Gif;
        var path = gallery.NewPath(gif ? ".gif" : ".mp4", true, true);
        _recorder = new Recorder(c.Area, c.Screen, path, gif, s.Fps, s.RecordSound && !gif, s.RecordMic && !gif, s.RecordCursor);
        _busy = false; // da para fotografar enquanto grava
        RecordingChanged?.Invoke();
        using var strip = new RecordStrip(_recorder, c.Screen);
        try
        {
            var kept = await _recorder.Run();
            if (kept is null) return;
            var shot = gallery.AddMovie(path);
            if (s.ShowCard) new Card(this, shot, kept, c.Screen).Come();
            else Toast.Show("check", Tr("Gravação guardada"), System.IO.Path.GetFileName(path), c.Screen);
        }
        finally { _recorder = null; RecordingChanged?.Invoke(); }
    }

    public void Edit(Shot shot, BitmapSource? image = null)
    {
        if (shot.Movie) { Shell.Open(shot.Path); return; }
        shot.Ready.Wait();
        if ((image ?? Gallery.Open(shot.Path)) is not { } picture) { Toast.Show("warn", Tr("Não deu para abrir a imagem"), System.IO.Path.GetFileName(shot.Path)); return; }
        var w = new Editor(this, shot, picture);
        w.Show();
        w.Activate();
    }
}
