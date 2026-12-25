using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MacSnap;

static class Place
{
    /// <summary>Move uma janela ja aberta, com as medidas do monitor de destino. pick recebe a area util e o tamanho, em pixels.</summary>
    public static void On(Window w, Screen screen, Func<RECT, double, double, (double X, double Y)> pick)
    {
        const uint noSize = 1, noZOrder = 4;
        var h = new WindowInteropHelper(w).Handle;
        // Primeiro entra no monitor: e a mudanca de escala que da o tamanho certo.
        if (Math.Abs(VisualTreeHelper.GetDpi(w).DpiScaleX - screen.Scale) > 0.01) { Native.SetWindowPos(h, 0, screen.Work.Left + 50, screen.Work.Top + 50, 0, 0, noSize | noZOrder | Native.SWP_NOACTIVATE); w.UpdateLayout(); }
        var (x, y) = pick(screen.Work, w.ActualWidth * screen.Scale, w.ActualHeight * screen.Scale);
        Native.SetWindowPos(h, 0, (int)Math.Round(x), (int)Math.Round(y), 0, 0, noSize | noZOrder | Native.SWP_NOACTIVATE);
    }

    public static (double, double) BottomCenter(RECT work, double w, double h) => (work.Left + (work.Width - w) / 2, work.Bottom - h - 24);
}

/// <summary>Um aviso curto embaixo, no meio, que some sozinho.</summary>
sealed class Toast : Window
{
    static Toast? _open;

    Toast(string glyph, string title, string note, Screen screen)
    {
        Title = "MacSnap";
        ShowInTaskbar = ShowActivated = false;
        Topmost = true;
        IsHitTestVisible = false;
        var head = Ui.Text(13, bold: true);
        head.Text = title;
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(10, 0, 4, 0), MaxWidth = 380, Children = { head } };
        if (note != "")
        {
            var n = Ui.Text(12, dim: true);
            (n.Text, n.Margin) = (note.ReplaceLineEndings(" "), new(0, 1, 0, 0));
            words.Children.Add(n);
        }
        Ui.Surface(this, new StackPanel { Orientation = Orientation.Horizontal, Children = { Glyphs.Show(glyph, 28), words } }, 12, 22);
        SourceInitialized += (_, _) => { Shell.Quiet(this); Screens.HideFromCapture(this); };
        Loaded += (_, _) => Place.On(this, screen, Place.BottomCenter);
    }

    public static void Show(string glyph, string title, string note, Screen? screen = null)
    {
        _open?.Close();
        var t = _open = new Toast(glyph, title, note, screen ?? Screens.UnderMouse()) { Opacity = 0 };
        t.Closed += (_, _) => { if (_open == t) _open = null; };
        t.Show();
        t.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(240));
            fade.Completed += (_, _) => t.Close();
            t.BeginAnimation(OpacityProperty, fade);
        };
        timer.Start();
    }

    internal static Toast? Open => _open;
}

/// <summary>A contagem grande antes de uma captura com temporizador.</summary>
sealed class Countdown : Window
{
    public static async Task Run(Screen screen, int seconds)
    {
        var number = Ui.Text(54, bold: true);
        number.HorizontalAlignment = HorizontalAlignment.Center;
        number.VerticalAlignment = VerticalAlignment.Center;
        var w = new Countdown { Title = "MacSnap", ShowInTaskbar = false, ShowActivated = false, Topmost = true, IsHitTestVisible = false };
        Ui.Surface(w, new Grid { MinWidth = 86, MinHeight = 86, Children = { number } }, 14, 30);
        w.SourceInitialized += (_, _) => { Shell.Quiet(w); Screens.HideFromCapture(w); };
        w.Loaded += (_, _) => Place.On(w, screen, (r, a, b) => (r.Left + (r.Width - a) / 2, r.Bottom - b - 80 * screen.Scale));
        for (var i = seconds; i > 0; i--)
        {
            number.Text = i.ToString();
            if (!w.IsVisible) w.Show();
            await Task.Delay(1000);
        }
        w.Close();
        await Task.Delay(80); // o Windows tira a janela da tela
    }
}

/// <summary>O som do obturador, feito na hora: dois estalos curtos.</summary>
static class Shutter
{
    static System.Media.SoundPlayer? _player;

    public static void Play()
    {
        try { (_player ??= new(new MemoryStream(Make()))).Play(); }
        catch (InvalidOperationException) { } // sem aparelho de som
    }

    static byte[] Make()
    {
        const int rate = 44100, count = rate * 16 / 100;
        var to = new MemoryStream();
        var w = new BinaryWriter(to);
        w.Write("RIFF"u8); w.Write(36 + count * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(count * 2);
        var noise = new Random(7);
        double low = 0;
        for (var i = 0; i < count; i++)
        {
            var t = i / (double)rate;
            var push = 0.55 * Math.Exp(-t * 170) + (t > 0.062 ? 0.8 * Math.Exp(-(t - 0.062) * 120) : 0);
            low += ((noise.NextDouble() * 2 - 1) * push - low) * 0.42; // tira o chiado
            w.Write((short)(Math.Clamp(low * 0.5, -1, 1) * short.MaxValue));
        }
        return to.ToArray();
    }
}
