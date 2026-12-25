using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace MacSnap;

/// <summary>Uma captura que flutua por cima de tudo. A roda muda o tamanho, Ctrl com a roda a transparencia, e dois cliques fecham.</summary>
sealed class Pin : Window
{
    readonly BitmapSource _image;
    readonly double _base;
    double _zoom = 1;
    readonly Border _body = new();

    Pin(Capturer capturer, Shot shot, BitmapSource image, Screen screen)
    {
        _image = image;
        Title = "MacSnap";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowInTaskbar = false;
        Topmost = true;
        // Do tamanho que tinha na tela, sem passar de dois tercos dela.
        _base = Math.Min(1 / screen.Scale, Math.Min(screen.Work.Width * 0.66 / screen.Scale / image.PixelWidth, screen.Work.Height * 0.66 / screen.Scale / image.PixelHeight));
        _body.Margin = new(16);
        _body.Background = new ImageBrush(image);
        _body.CornerRadius = new(10);
        RenderOptions.SetBitmapScalingMode(_body, BitmapScalingMode.HighQuality);
        _body.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Direction = 270, Opacity = 0.45 };
        Content = _body;
        Size();
        Loaded += (_, _) => Place.On(this, screen, (r, w, h) => (r.Left + (r.Width - w) / 2, r.Top + (r.Height - h) / 2));

        var menu = new ContextMenu();
        void Item(string text, string icon, Action click)
        {
            var i = new MenuItem { Header = text, Icon = Glyphs.Show(icon, 17) };
            i.Click += (_, _) => click();
            menu.Items.Add(i);
        }
        Item(Tr("Copiar"), "copy", () => Pasteboard.Image(image));
        Item(Tr("Editar"), "pen", () => capturer.Edit(shot, image));
        Item(Tr("Tamanho original"), "area", () => { _zoom = 1; Opacity = 1; Size(); });
        menu.Items.Add(new Separator());
        Item(Tr("Fechar"), "close", Close);
        ContextMenu = menu;
        Closed += (_, _) => Lean.Soon();
    }

    void Size() { _body.Width = _image.PixelWidth * _base * _zoom; _body.Height = _image.PixelHeight * _base * _zoom; }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.ClickCount == 2) Close(); else DragMove();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) { Opacity = Math.Clamp(Opacity + Math.Sign(e.Delta) * 0.1, 0.2, 1); return; }
        // Cresce em volta do mouse.
        var at = e.GetPosition(_body);
        var before = _zoom;
        _zoom = Math.Clamp(_zoom * Math.Pow(1.1, e.Delta / 120.0), 0.15, 5);
        Size();
        (Left, Top) = (Left - at.X * (_zoom / before - 1), Top - at.Y * (_zoom / before - 1));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) Pasteboard.Image(_image);
    }

    public static void Show(Capturer capturer, Shot shot, Screen? screen = null, BitmapSource? image = null)
    {
        shot.Ready.Wait();
        if ((image ?? Gallery.Open(shot.Path)) is not { } picture) return;
        var p = new Pin(capturer, shot, picture, screen ?? Screens.UnderMouse());
        p.Show();
        p.Activate();
    }
}
