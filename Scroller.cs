using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MacSnap;

/// <summary>Rola a pagina sozinho e junta tudo em uma imagem alta. Mexer no mouse ou apertar Esc encerra com o que ja tem.</summary>
static class Scroller
{
    const int MostRows = 30000;
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public int Type, Pad; public int X, Y, Data; public uint Flags, Time; public nint Extra; }
    [DllImport("user32")] static extern uint SendInput(uint n, ref INPUT i, int size);
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);

    static void Wheel(int amount)
    {
        const uint wheel = 0x800;
        var i = new INPUT { Data = amount, Flags = wheel };
        SendInput(1, ref i, Marshal.SizeOf<INPUT>());
    }

    public static async Task<BitmapSource?> Run(RECT area, Screen screen)
    {
        const int escape = 0x1B;
        int w = area.Width, h = area.Height, x = area.Left + w / 2, y = area.Top + h / 2;
        if (h < 60) { Toast.Show("scroll", Tr("Escolha uma área mais alta para rolar"), "", screen); return null; }
        var stop = false;
        using var frame = new AreaFrame(area, screen);
        var text = Ui.Text(13, bold: true);
        text.Text = Tr("Rolando a página…");
        var done = Ui.Button(Tr("Concluir"), Tr("Concluir"), () => stop = true);
        done.Margin = new(14, 0, 0, 0);
        text.VerticalAlignment = done.VerticalAlignment = VerticalAlignment.Center;
        using var strip = new Strip(new StackPanel { Orientation = Orientation.Horizontal, Children = { text, done } }, area, screen);
        Screens.GetCursorPos(out var home);
        Screens.SetCursorPos(x, y);
        await Task.Delay(250); // o veu sai da tela e o que reage ao mouse assenta
        var join = new Stitch(w, h);
        byte[] now = new byte[w * h * 4], before = new byte[w * h * 4];
        Screens.Grab(area, false, now);
        join.Add(now);
        int still = 0, notches = 1, fails = 0;
        double each = 0; // quanto a pagina anda por giro
        GetAsyncKeyState(escape);
        while (!stop && still < 2 && join.Height < MostRows)
        {
            Wheel(-120 * notches);
            // Espera a rolagem suave parar: dois quadros iguais seguidos.
            await Task.Delay(70);
            Screens.Grab(area, false, now);
            for (var i = 0; i < 24; i++)
            {
                await Task.Delay(35);
                (now, before) = (before, now);
                await Task.Run(() => Screens.Grab(area, false, now));
                if (now.AsSpan().SequenceEqual(before)) break;
            }
            Screens.GetCursorPos(out var p);
            if ((GetAsyncKeyState(escape) & 0x8001) != 0 || Math.Abs(p.X - x) + Math.Abs(p.Y - y) > 12 * screen.Scale) stop = true;
            var tall = join.Height;
            if (await Task.Run(() => join.Add(now, each > 0 ? (int)(each * notches * 1.5) + 8 : 0)))
            {
                still = 0;
                // Mais rapido quando cada giro anda pouco, sempre com folga para encaixar.
                each = (join.Height - tall) / (double)notches;
                if (tall > h && each > 0) notches = Math.Clamp((int)(h * 0.55 / each), 1, 10);
                text.Text = Tr("Rolando a página… {0} px", join.Height);
            }
            else if (++still == 2 && notches > 1 && fails++ < 2) (still, notches) = (0, 1); // passo grande demais: tenta com calma
        }
        Screens.GetCursorPos(out var last);
        if (Math.Abs(last.X - x) + Math.Abs(last.Y - y) < 4) Screens.SetCursorPos(home.X, home.Y);
        return await Task.Run(() =>
        {
            var all = join.Finish(out var total);
            var image = BitmapSource.Create(w, total, 96, 96, PixelFormats.Bgr32, null, all, w * 4);
            image.Freeze();
            return image;
        });
    }
}

/// <summary>O contorno em volta da area em uso. Os cliques passam por ele, e as capturas nao o veem.</summary>
sealed class AreaFrame : Window, IDisposable
{
    readonly Border _line = new() { BorderThickness = new(2) };

    public AreaFrame(RECT area, Screen screen)
    {
        Title = "MacSnap";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = ShowActivated = IsHitTestVisible = false;
        Topmost = true;
        _line.SetResourceReference(Border.BorderBrushProperty, "Accent");
        Content = _line;
        var out_ = (int)Math.Ceiling(2 * screen.Scale);
        void Fit() => Native.SetWindowPos(new WindowInteropHelper(this).Handle, -1, area.Left - out_, area.Top - out_, area.Width + out_ * 2, area.Height + out_ * 2, Native.SWP_NOACTIVATE);
        SourceInitialized += (_, _) => { Shell.Quiet(this); Shell.ClickThrough(this); Screens.HideFromCapture(this); Fit(); };
        Loaded += (_, _) => Fit();
        Show();
    }

    public void Color(Brush b) => _line.BorderBrush = b;
    public void Dispose() => Close();
}

/// <summary>Uma faixa de controle perto da area: embaixo dela, em cima ou, sem lugar, dentro.</summary>
class Strip : Window, IDisposable
{
    public Strip(FrameworkElement content, RECT area, Screen screen)
    {
        Title = "MacSnap";
        ShowInTaskbar = ShowActivated = false;
        Topmost = true;
        Ui.Surface(this, content, 8, 24, live: false);
        SourceInitialized += (_, _) => { Shell.Quiet(this); Screens.HideFromCapture(this); };
        void Fit() => Place.On(this, screen, (r, w, h) =>
        {
            double up = Ui.Halo.Top * screen.Scale, down = Ui.Halo.Bottom * screen.Scale, gap = 10 * screen.Scale;
            var y = area.Bottom + gap - up;
            if (y + h - down > r.Bottom) y = area.Top - gap - h + down;
            if (y + up < r.Top) y = Math.Min(area.Bottom, r.Bottom) - gap - h + down;
            return (Math.Clamp(area.Left + (area.Width - w) / 2, r.Left, Math.Max(r.Left, r.Right - w)), y);
        });
        Loaded += (_, _) => Fit();
        SizeChanged += (_, _) => { if (IsLoaded) Fit(); };
        Show();
    }

    public virtual void Dispose() => Close();
}
