using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MacSnap;

/// <summary>A tela do clique no icone: os jeitos de capturar e as ultimas capturas.</summary>
sealed class HomeWindow : Window
{
    const double Wide = 348;
    readonly Capturer _capturer;
    readonly UniformRows _recent = new();
    readonly StackPanel _lower = new();
    bool _closing;

    public HomeWindow(Capturer capturer, Action<Mode> run, Action settings)
    {
        _capturer = capturer;
        Title = "MacSnap";
        ShowInTaskbar = false;
        Topmost = true;
        var ways = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Width = Wide + 8, Margin = new(-4) };
        foreach (var (mode, glyph, name) in new[]
        {
            (Mode.Area, "area", Tr("Área")), (Mode.Window, "window", Tr("Janela")), (Mode.Screen, "screen", Tr("Tela")), (Mode.Bar, "bar", Tr("Barra")),
            (Mode.Record, "record-area", Tr("Gravar")), (Mode.Scroll, "scroll", Tr("Rolagem")), (Mode.Text, "text-scan", Tr("Texto")), (Mode.Repeat, "repeat", Tr("Repetir"))
        }) ways.Children.Add(Way(glyph, name, Hotkeys.Text(mode), () => { Quit(); run(mode); }));

        var title = Ui.Text(13, bold: true);
        (title.Text, title.VerticalAlignment) = (Tr("Recentes"), VerticalAlignment.Center);
        title.Margin = new(4, 0, 0, 0);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        tools.Children.Add(Small("folder", Tr("Abrir pasta"), () => { Directory.CreateDirectory(Gallery.Folder); Shell.Open(Gallery.Folder); Quit(); }));
        var words = Ui.Text(12.5);
        (words.Text, words.Margin, words.VerticalAlignment) = (Tr("Ajustes…"), new(6, 0, 2, 0), VerticalAlignment.Center);
        var gear = Small("gear", Tr("Ajustes…"), () => { Quit(); settings(); });
        gear.Content = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(8, 0, 8, 0), Children = { Glyphs.Show("gear", 18), words } };
        gear.Width = double.NaN;
        gear.Margin = new(0);
        tools.Children.Add(gear);
        var recent = Ui.Group(new StackPanel { Children = { new Grid { Margin = new(4, 0, 0, 2), Children = { title, tools } }, _lower } }, 16, 5);
        recent.Margin = new(0, 8, 0, 0);
        var body = new StackPanel { Width = Wide, Children = { ways, recent } };
        Ui.Surface(this, body, 12, 24);
        Fill();
        SourceInitialized += (_, _) => Screens.HideFromCapture(this);
        Loaded += (_, _) => Place.On(this, Screens.UnderMouse(), (r, w, h) => { Screens.GetCursorPos(out var p); var k = VisualTreeHelper.GetDpi(this).DpiScaleX; return (Math.Clamp(p.X - w / 2, r.Left, r.Right - w + 16 * k), r.Bottom - h + 22 * k); });
        Closing += (_, _) => _closing = true; // fechar tira o foco, e perder o foco fecharia de novo
        Deactivated += (_, _) => Quit();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Quit(); };
        Closed += (_, _) => Lean.Soon();
    }

    void Quit() { if (_closing) return; _closing = true; Close(); }

    static Button Way(string glyph, string name, string key, Action click)
    {
        var label = Ui.Text(12);
        (label.Text, label.HorizontalAlignment, label.Margin) = (name, HorizontalAlignment.Center, new(0, 7, 0, 0));
        var symbol = Glyphs.Show(glyph, 32);
        var b = new Button { Content = new StackPanel { Children = { symbol, label }, Margin = new(0, 12, 0, 10) }, Margin = new(4), ToolTip = key == "" ? null : key };
        b.SetResourceReference(StyleProperty, "TileButton");
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    static Button Small(string glyph, string name, Action click)
    {
        var b = new Button { Content = Glyphs.Show(glyph, 18), ToolTip = name, Focusable = false };
        b.SetResourceReference(StyleProperty, "ToolButton");
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    void Fill()
    {
        var shots = _capturer.Gallery.All.Where(s => File.Exists(s.Path)).Take(9).ToList();
        if (shots.Count == 0)
        {
            var none = Ui.Text(12.5, dim: true);
            (none.Text, none.Margin) = (Tr("Suas capturas aparecem aqui"), new(6, 4, 0, 8));
            _lower.Children.Add(none);
            return;
        }
        _lower.Children.Add(_recent);
        foreach (var shot in shots)
        {
            var picture = new Border { Height = 72, CornerRadius = new(9), Margin = new(3) };
            picture.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            var face = new Grid { Children = { picture } };
            if (shot.Movie) face.Children.Add(new Border { Width = 28, Height = 28, CornerRadius = new(14), Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = Glyphs.Play(15) });
            var tile = new Border { Background = Brushes.Transparent, CornerRadius = new(12), Child = face, ToolTip = Path.GetFileName(shot.Path), Cursor = Cursors.Hand };
            tile.MouseEnter += (_, _) => tile.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
            tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;
            Point? press = null;
            tile.MouseLeftButtonDown += (_, e) => press = e.GetPosition(this);
            tile.MouseLeftButtonUp += (_, _) => { if (press is null) return; press = null; Quit(); _capturer.Edit(shot); };
            tile.MouseMove += (_, e) =>
            {
                if (press is not { } p || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(this) - p).Length < 5) return;
                press = null;
                DragDrop.DoDragDrop(tile, new DataObject(DataFormats.FileDrop, new[] { shot.Path }), DragDropEffects.Copy);
            };
            tile.ContextMenu = Menu(shot);
            _recent.Children.Add(tile);
            Load(picture, shot);
        }
    }

    /// <summary>As miniaturas chegam depois, para a tela abrir na hora.</summary>
    static async void Load(Border on, Shot shot)
    {
        var image = await Task.Run(async () => { await shot.Ready; return Shell.Thumbnail(shot.Path, 256) ?? (shot.Movie ? null : Gallery.Open(shot.Path, 220)); });
        if (image is not null) on.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Top };
    }

    ContextMenu Menu(Shot shot)
    {
        var menu = new ContextMenu();
        void Item(string text, string glyph, Action click)
        {
            var i = new MenuItem { Header = text, Icon = Glyphs.Show(glyph, 17) };
            i.Click += (_, _) => { Quit(); click(); };
            menu.Items.Add(i);
        }
        if (!shot.Movie) Item(Tr("Editar"), "pen", () => _capturer.Edit(shot));
        Item(Tr("Copiar"), "copy", () => { if (shot.Movie) Pasteboard.File(shot.Path); else if (Gallery.Open(shot.Path) is { } i) Pasteboard.Image(i); });
        if (!shot.Movie) Item(Tr("Fixar na tela"), "pin", () => Pin.Show(_capturer, shot));
        if (!shot.Saved) Item(Tr("Salvar"), "save", () => _capturer.Gallery.Save(shot));
        Item(Tr("Ver na pasta"), "folder", () => Shell.Reveal(shot.Path));
        menu.Items.Add(new Separator());
        Item(Tr("Mover para a Lixeira"), "trash", () => _capturer.Gallery.Trash(shot));
        return menu;
    }

    sealed class UniformRows : System.Windows.Controls.Primitives.UniformGrid { public UniformRows() { Columns = 3; } }
}
