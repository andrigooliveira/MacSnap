using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace MacSnap;

/// <summary>O icone perto do relogio. Durante a gravacao fica vermelho, e o clique para.</summary>
sealed class Tray : IDisposable
{
    readonly Forms.NotifyIcon _icon;
    readonly ContextMenu _menu = new() { Placement = PlacementMode.MousePoint };
    readonly System.Drawing.Icon _calm, _red;

    public ContextMenu Menu => _menu;

    public Tray(Capturer capturer, Action home, Action<Mode> run, Action settings, Action quit)
    {
        // So aparece para quem desligou a atualizacao sozinha.
        var update = Add(Tr("Atualizar"), "restart", settings);
        update.Visibility = System.Windows.Visibility.Collapsed;
        Updater.Found += () =>
        {
            update.Header = Tr("Atualizar para {0}", Updater.Available!.Version);
            update.Visibility = Settings.Current.AutoUpdate ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
        };
        var keys = new List<(MenuItem Item, Mode Mode)>();
        foreach (var (mode, icon, name) in new[]
        {
            (Mode.Area, "corners", Tr("Capturar uma área")), (Mode.Window, "window", Tr("Capturar uma janela")), (Mode.Screen, "desktop", Tr("Capturar a tela inteira")), (Mode.Record, "fullscreen", Tr("Gravar a tela")),
            (Mode.Scroll, "reach", Tr("Capturar com rolagem")), (Mode.Text, "search", Tr("Copiar o texto de uma área")), (Mode.Bar, "sliders", Tr("Todas as opções"))
        }) keys.Add((Add(name, icon, () => run(mode)), mode));
        _menu.Items.Add(new Separator());
        Add(Tr("Abrir pasta"), "folder", () => { Directory.CreateDirectory(Gallery.Folder); Shell.Open(Gallery.Folder); });
        Add(Tr("Ajustes…"), "gear", settings);
        _menu.Items.Add(new Separator());
        Add(Tr("Sair"), "power", quit);
        _menu.Opened += (_, _) => { foreach (var (item, mode) in keys) item.InputGestureText = Hotkeys.Text(mode); };

        using var file = typeof(Tray).Assembly.GetManifestResourceStream("logo.ico")!;
        _calm = new(file, Forms.SystemInformation.SmallIconSize);
        using (var bitmap = new System.Drawing.Bitmap(_calm.Width, _calm.Height))
        {
            using (var g = System.Drawing.Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.FillEllipse(System.Drawing.Brushes.Red, 1, 1, _calm.Width - 3, _calm.Height - 3);
                g.FillRectangle(System.Drawing.Brushes.White, _calm.Width * 0.34f, _calm.Height * 0.34f, _calm.Width * 0.3f, _calm.Height * 0.3f);
            }
            _red = System.Drawing.Icon.FromHandle(bitmap.GetHicon());
        }
        _icon = new() { Icon = _calm, Text = "MacSnap", Visible = true };
        capturer.RecordingChanged += () => { _icon.Icon = capturer.Recorder is null ? _calm : _red; _icon.Text = capturer.Recorder is null ? "MacSnap" : Tr("Gravando. Clique para parar"); };
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) { if (capturer.Recorder is { } r) r.Finish(); else home(); }
            else if (e.Button == Forms.MouseButtons.Right) Open();
        };
    }

    void Open()
    {
        _menu.IsOpen = true;
        // Sem o foco, clicar fora nao fecharia o menu.
        if (System.Windows.PresentationSource.FromVisual(_menu) is HwndSource s) SetForegroundWindow(s.Handle);
    }

    MenuItem Add(string text, string icon, Action click)
    {
        var picture = new Image { Width = 18, Height = 18 };
        picture.SetResourceReference(Image.SourceProperty, "Icon." + icon);
        var item = new MenuItem { Header = text, Icon = picture };
        item.Click += (_, _) => click();
        _menu.Items.Add(item);
        return item;
    }

    public void Dispose() { _icon.Visible = false; _icon.Dispose(); }

    [DllImport("user32")] static extern bool SetForegroundWindow(nint h);
}
