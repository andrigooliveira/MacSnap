using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Foundation;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage.Streams;
using Imaging = Windows.Graphics.Imaging;

namespace MacSnap;

/// <summary>Grava uma area em MP4 ou GIF. O quadro vai da tela ao codificador sem sair da placa de video.</summary>
sealed class Recorder(RECT area, Screen screen, string path, bool gif, int fps, bool sound, bool mic, bool cursor)
{
    [DllImport("winmm")] static extern int timeBeginPeriod(int ms);
    [DllImport("winmm")] static extern int timeEndPeriod(int ms);

    // O codificador so aceita medidas pares.
    readonly int _w = Math.Max(16, gif ? area.Width : area.Width & ~1), _h = Math.Max(16, gif ? area.Height : area.Height & ~1);
    readonly Stopwatch _clock = new();
    readonly Lock _gate = new();
    readonly SemaphoreSlim _news = new(0, 1);
    Direct3D11CaptureFrame? _frame;
    Gpu? _gpu;
    volatile bool _stopped, _cancelled, _paused, _closed;

    public RECT Area => area;
    public bool Paused => _paused;
    public TimeSpan Elapsed => _clock.Elapsed;

    /// <summary>Segundos de gravacao, ou negativo enquanto nao corre.</summary>
    double Now => _clock.IsRunning ? _clock.Elapsed.TotalSeconds : -1;

    public void Finish() { _stopped = true; _clock.Stop(); }
    public void Cancel() { _cancelled = true; Finish(); }
    public void Pause()
    {
        if (_stopped) return;
        _paused = !_paused;
        if (_paused) _clock.Stop(); else _clock.Start();
    }

    /// <summary>Grava ate Finish. Devolve o primeiro quadro, para a miniatura, ou null se a pessoa desistiu.</summary>
    public async Task<BitmapSource?> Run()
    {
        timeBeginPeriod(1);
        _gpu = new Gpu();
        var item = GlassDevice.ItemFor(screen.Handle, monitor: true);
        var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_gpu.Device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, item.Size);
        var session = pool.CreateCaptureSession(item);
        var done = false;
        try
        {
            session.IsCursorCaptureEnabled = cursor;
#pragma warning disable CA1416
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) session.IsBorderRequired = false;
#pragma warning restore CA1416
            pool.FrameArrived += Arrived;
            item.Closed += (_, _) => Finish(); // o monitor foi desligado
            session.StartCapture();
            var first = await Task.Run(First);
            if (first is null) { if (!_cancelled) throw new InvalidOperationException(Tr("O Windows não entregou a imagem da tela.")); return null; }
            _clock.Start();
            if (gif) await Task.Run(() => Gif(first)); else await Movie(first);
            done = !_cancelled;
            if (!done) return null;
            var raw = _gpu.Read(first, _w, _h);
            var image = BitmapSource.Create(_w, _h, 96, 96, PixelFormats.Bgr32, null, raw, _w * 4);
            image.Freeze();
            return image;
        }
        finally
        {
            _stopped = true;
            pool.FrameArrived -= Arrived;
            lock (_gate) { _closed = true; _frame?.Dispose(); _frame = null; }
            session.Dispose();
            pool.Dispose();
            _gpu.Dispose();
            timeEndPeriod(1);
            if (!done) try { File.Delete(path); } catch (IOException) { }
        }
    }

    void Arrived(Direct3D11CaptureFramePool pool, object _)
    {
        lock (_gate)
        {
            if (_closed) return;
            while (pool.TryGetNextFrame() is { } f) { _frame?.Dispose(); _frame = f; }
            if (_frame is not null && _news.CurrentCount == 0) _news.Release();
        }
    }

    /// <summary>O recorte do quadro mais novo, ou null se a tela nao mudou.</summary>
    IDirect3DSurface? Take()
    {
        Direct3D11CaptureFrame? f;
        lock (_gate) (f, _frame) = (_frame, null);
        if (f is null) return null;
        using (f)
        using (var s = f.Surface)
            return _gpu!.Crop(s, Math.Clamp(area.Left - screen.Bounds.Left, 0, screen.Bounds.Width - _w), Math.Clamp(area.Top - screen.Bounds.Top, 0, screen.Bounds.Height - _h), _w, _h);
    }

    async Task<IDirect3DSurface?> First()
    {
        for (var i = 0; i < 60 && !_stopped; i++)
        {
            await _news.WaitAsync(50);
            if (Take() is { } s) return s;
        }
        return null;
    }

    // ---- MP4 ----

    async Task Movie(IDirect3DSurface first)
    {
        const double piece = 0.02, slack = 0.08; // o som vai de 20 em 20 ms, um pouco atrasado para dar tempo de chegar
        using var pc = sound ? new SoundTap(true, () => Now) : null;
        using var voice = mic ? new SoundTap(false, () => Now) : null;
        var video = new VideoStreamDescriptor(VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)_w, (uint)_h));
        var audio = sound || mic ? new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm(SoundTap.Rate, 2, 16)) : null;
        var source = audio is null ? new MediaStreamSource(video) : new MediaStreamSource(video, audio);
        source.BufferTime = TimeSpan.Zero;
        source.Starting += (_, e) => e.Request.SetActualStartPosition(TimeSpan.Zero);

        IDirect3DSurface current = first;
        double last = -1;
        bool ended = false;
        long chunk = 0;
        async Task Picture(MediaStreamSourceSampleRequest request)
        {
            if (last < 0) { last = 0; request.Sample = MediaStreamSample.CreateFromDirect3D11Surface(current, TimeSpan.Zero); return; }
            while (!_stopped)
            {
                var wait = last + 1.0 / fps - _clock.Elapsed.TotalSeconds;
                if (_paused || wait > 0.0015) { await Task.Delay(_paused ? 30 : Math.Max(1, (int)(wait * 1000))); continue; }
                // Com a tela parada, repete o mesmo quadro quatro vezes por segundo.
                if (Take() is { } fresh) current = fresh;
                else if (_clock.Elapsed.TotalSeconds - last < 0.25) { await _news.WaitAsync(20); if (!HasFrame) continue; if (Take() is { } late) current = late; else continue; }
                last = Math.Max(last + 0.001, _clock.Elapsed.TotalSeconds);
                request.Sample = MediaStreamSample.CreateFromDirect3D11Surface(current, TimeSpan.FromSeconds(last));
                return;
            }
            if (ended) return; // sem amostra: acabou
            ended = true;
            last = Math.Max(last + 0.001, _clock.Elapsed.TotalSeconds);
            request.Sample = MediaStreamSample.CreateFromDirect3D11Surface(current, TimeSpan.FromSeconds(last));
        }
        async Task Sound(MediaStreamSourceSampleRequest request)
        {
            var at = chunk * piece;
            while (!_stopped && _clock.Elapsed.TotalSeconds < at + piece + slack) await Task.Delay(8);
            if (_stopped && at >= _clock.Elapsed.TotalSeconds) return;
            var pcm = new short[(int)(SoundTap.Rate * piece) * 2];
            pc?.Mix(chunk * pcm.Length / 2, pcm);
            voice?.Mix(chunk * pcm.Length / 2, pcm);
            chunk++;
            var sample = MediaStreamSample.CreateFromBuffer(MemoryMarshal.AsBytes(pcm.AsSpan()).ToArray().AsBuffer(), TimeSpan.FromSeconds(at));
            sample.Duration = TimeSpan.FromSeconds(piece);
            request.Sample = sample;
        }
        Exception? broken = null;
        source.SampleRequested += async (_, e) =>
        {
            var later = e.Request.GetDeferral();
            try { if (e.Request.StreamDescriptor is VideoStreamDescriptor) await Picture(e.Request); else await Sound(e.Request); }
            catch (Exception x) { broken = x; _stopped = true; } // sem amostra, o arquivo fecha com o que ja tem
            finally { later.Complete(); }
        };

        // Acima de 4K o codificador comum nao vai: reduz.
        var k = Math.Min(1, Math.Min(4096.0 / Math.Max(_w, _h), Math.Sqrt(4096.0 * 2304 / _w / _h)));
        // Parte do perfil pronto do Windows: um montado do zero e recusado quando a placa de video codifica.
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        profile.Audio = audio is null ? null : AudioEncodingProperties.CreateAac(SoundTap.Rate, 2, 192000);
        var to = profile.Video;
        (to.Width, to.Height) = ((uint)(_w * k) & ~1u, (uint)(_h * k) & ~1u);
        (to.FrameRate.Numerator, to.FrameRate.Denominator) = ((uint)fps, 1);
        (to.PixelAspectRatio.Numerator, to.PixelAspectRatio.Denominator) = (1, 1);
        to.Bitrate = (uint)Math.Clamp(to.Width * to.Height * (long)fps * 0.13, 2_000_000, 45_000_000);
        using var file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite);
        using var stream = file.AsRandomAccessStream();
        var work = await new MediaTranscoder { HardwareAccelerationEnabled = true }.PrepareMediaStreamSourceTranscodeAsync(source, stream, profile);
        if (!work.CanTranscode) throw new InvalidOperationException(Tr("O Windows não conseguiu preparar o vídeo ({0}).", work.FailureReason));
        await work.TranscodeAsync();
        if (broken is not null && _clock.Elapsed.TotalSeconds < 0.5) throw new InvalidOperationException(broken.Message);
    }

    bool HasFrame { get { lock (_gate) return _frame is not null; } }

    // ---- GIF ----

    async Task Gif(IDirect3DSurface first)
    {
        const double pace = 1 / 15.0;
        const int widest = 1000;
        var k = Math.Min(1, (double)widest / _w);
        using var file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite);
        using var stream = file.AsRandomAccessStream();
        var encoder = await Imaging.BitmapEncoder.CreateAsync(Imaging.BitmapEncoder.GifEncoderId, stream);
        await encoder.BitmapContainerProperties.SetPropertiesAsync(new Imaging.BitmapPropertySet
        {
            ["/appext/Application"] = new Imaging.BitmapTypedValue("NETSCAPE2.0"u8.ToArray(), PropertyType.UInt8Array),
            ["/appext/Data"] = new Imaging.BitmapTypedValue(new byte[] { 3, 1, 0, 0, 0 }, PropertyType.UInt8Array) // repete para sempre
        });
        var held = _gpu!.Read(first, _w, _h);
        double since = 0;
        var count = 0;
        while (!_stopped)
        {
            var wait = since + pace - _clock.Elapsed.TotalSeconds;
            if (_paused || wait > 0) { await Task.Delay(_paused ? 30 : Math.Max(1, (int)(wait * 1000))); continue; }
            if (Take() is not { } fresh) { await _news.WaitAsync(30); continue; }
            var next = _gpu.Read(fresh, _w, _h);
            fresh.Dispose();
            if (next.AsSpan().SequenceEqual(held)) continue; // mudou fora da area
            // Cada quadro so e gravado quando o seguinte chega: ai se sabe quanto ele durou.
            var now = _clock.Elapsed.TotalSeconds;
            await Write(held, now - since);
            (held, since) = (next, now);
        }
        if (_cancelled) return;
        await Write(held, Math.Max(0.1, _clock.Elapsed.TotalSeconds - since));
        await encoder.FlushAsync();

        async Task Write(byte[] pixels, double seconds)
        {
            if (count++ > 0) await encoder.GoToNextFrameAsync();
            BitmapSource image = BitmapSource.Create(_w, _h, 96, 96, PixelFormats.Bgr32, null, pixels, _w * 4);
            if (k < 1) image = new TransformedBitmap(image, new ScaleTransform(k, k));
            int w = image.PixelWidth, h = image.PixelHeight;
            var raw = pixels;
            if (k < 1) { raw = new byte[w * h * 4]; image.CopyPixels(raw, w * 4, 0); }
            encoder.SetPixelData(Imaging.BitmapPixelFormat.Bgra8, Imaging.BitmapAlphaMode.Ignore, (uint)w, (uint)h, 96, 96, raw);
            await encoder.BitmapProperties.SetPropertiesAsync(new Imaging.BitmapPropertySet { ["/grctlext/Delay"] = new Imaging.BitmapTypedValue((ushort)Math.Clamp(Math.Round(seconds * 100), 2, 65000), PropertyType.UInt16) });
        }
    }
}

/// <summary>O tempo e os botoes durante a gravacao. Nao aparece no video.</summary>
sealed class RecordStrip : Strip
{
    readonly AreaFrame _frame;
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };

    public RecordStrip(Recorder recorder, Screen screen) : this(recorder, screen, new StackPanel { Orientation = Orientation.Horizontal }) { }

    RecordStrip(Recorder recorder, Screen screen, StackPanel row) : base(row, recorder.Area, screen)
    {
        var red = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A));
        var dot = new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Fill = red, Margin = new(8, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
        var time = Ui.Text(13, bold: true);
        (time.Text, time.MinWidth, time.VerticalAlignment) = ("0:00", 42, VerticalAlignment.Center);
        var pause = Tool("pause", Tr("Pausar"));
        pause.Click += (_, _) => { recorder.Pause(); pause.Content = Glyphs.Show(recorder.Paused ? "play" : "pause", 22); pause.ToolTip = recorder.Paused ? Tr("Continuar") : Tr("Pausar"); dot.Opacity = recorder.Paused ? 0.3 : 1; };
        var cancel = Tool("trash", Tr("Descartar a gravação"));
        cancel.Click += (_, _) => recorder.Cancel();
        var stop = new Button { Content = Tr("Parar"), Foreground = Brushes.White, Background = red, Focusable = false, VerticalAlignment = VerticalAlignment.Center, Margin = new(6, 0, 0, 0) };
        stop.SetResourceReference(StyleProperty, "BarButton");
        stop.Click += (_, _) => { stop.IsEnabled = false; recorder.Finish(); };
        foreach (var e in new UIElement[] { dot, time, pause, cancel, stop }) row.Children.Add(e);
        _tick.Tick += (_, _) => { time.Text = recorder.Elapsed.ToString(recorder.Elapsed.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss"); };
        _tick.Start();
        _frame = new AreaFrame(recorder.Area, screen);
        _frame.Color(red);
    }

    static Button Tool(string glyph, string name)
    {
        var b = new Button { Content = Glyphs.Show(glyph, 22), ToolTip = name, Focusable = false };
        b.SetResourceReference(StyleProperty, "ToolButton");
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        return b;
    }

    public override void Dispose() { _tick.Stop(); _frame.Dispose(); base.Dispose(); }
}
