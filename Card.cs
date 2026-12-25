using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MacSnap;

/// <summary>A miniatura no canto. Clicar edita, arrastar leva o arquivo, e o mouse em cima mostra as acoes.</summary>
sealed class Card : Window
{
    const double Wide = 216, Tall = 150, Gap = 12;
    const int Most = 4;
    static readonly List<Card> Stack = []; // a mais nova por ultimo
    static Capturer? _owner;

    readonly Capturer _capturer;
    readonly Shot _shot;
    readonly Screen _screen;
    readonly Border _back = new(), _picture = new(), _rim = new() { BorderThickness = new(1) }, _over = new() { Opacity = 0 };
    readonly TranslateTransform _slide = new();
    readonly DispatcherTimer _leave = new();
    readonly TextBlock _middle = new() { FontWeight = FontWeights.SemiBold, FontSize = 12, Foreground = Brushes.White };
    readonly Grid _body;
    Point? _press;
    bool _dragging, _leaving, _sample;

    public static bool AnyOpen => Stack.Count > 0;
    internal static Card? Latest => Stack.LastOrDefault();

    /// <param name="image">A captura inteira; o cartao guarda so uma reduzida.</param>
    public Card(Capturer capturer, Shot shot, BitmapSource image, Screen screen)
    {
        (_capturer, _shot, _screen) = (capturer, shot, screen);
        _owner ??= capturer;
        Title = "MacSnap";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowInTaskbar = ShowActivated = false;
        Topmost = true;
        FontFamily = new("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;

        var small = Shrink(image, 2);
        // A forma da captura, sem ficar fina demais para caber os botoes.
        var fit = Math.Min(Wide / image.PixelWidth, Tall / image.PixelHeight);
        double w = Math.Clamp(image.PixelWidth * fit, 128, Wide), h = Math.Clamp(image.PixelHeight * fit, 88, Tall);
        _picture.Background = new ImageBrush(small) { Stretch = Stretch.Uniform };
        _back.Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 5, Direction = 270, Opacity = 0.45 };
        _back.SetResourceReference(Border.BackgroundProperty, "FlyoutBrush");
        _rim.SetResourceReference(Border.BorderBrushProperty, "PanelRim");
        _over.Background = new SolidColorBrush(Color.FromArgb(0x8C, 0, 0, 0));

        var actions = new Grid();
        actions.Children.Add(Corner("close", Tr("Fechar"), HorizontalAlignment.Left, VerticalAlignment.Top, () => Leave()));
        actions.Children.Add(Corner("trash", Tr("Mover para a Lixeira"), HorizontalAlignment.Right, VerticalAlignment.Top, () => { capturer.Gallery.Trash(shot); Leave(); }));
        if (!shot.Movie)
        {
            actions.Children.Add(Corner("pin", Tr("Fixar na tela"), HorizontalAlignment.Left, VerticalAlignment.Bottom, () => { Pin.Show(capturer, shot, screen); Leave(); }));
            actions.Children.Add(Corner("pen", Tr("Editar"), HorizontalAlignment.Right, VerticalAlignment.Bottom, () => Click()));
        }
        var copy = Pill(Tr("Copiar"), () => { shot.Ready.Wait(); var ok = shot.Movie ? Pasteboard.File(shot.Path) : Gallery.Open(shot.Path) is { } full && Pasteboard.Image(full); Leave(); if (!ok) Toast.Show("warn", Tr("Outro programa está usando a área de transferência"), "", screen); });
        var save = Pill(shot.Saved ? Tr("Ver na pasta") : Tr("Salvar"), () => { if (shot.Saved) { shot.Ready.Wait(); Shell.Reveal(shot.Path); } else capturer.Gallery.Save(shot); Leave(); });
        actions.Children.Add(new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { copy, save } });
        _over.Child = actions;
        var body = _body = new Grid { Width = w, Height = h, Background = Brushes.Transparent, Children = { _back, _picture } };
        if (shot.Movie) body.Children.Add(new Border { Width = 40, Height = 40, CornerRadius = new(20), Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), Child = Glyphs.Play(20) });
        body.Children.Add(_over);
        body.Children.Add(_rim);
        _rim.IsHitTestVisible = false;
        Content = new Grid { Children = { new Grid { Margin = Ui.Halo, Children = { body } } }, RenderTransform = _slide };
        AutomationProperties.SetName(this, Path.GetFileName(shot.Path));
        Dress();

        body.MouseLeftButtonDown += (_, e) => _press = e.GetPosition(this);
        body.MouseLeftButtonUp += (_, _) => { var click = _press is not null; _press = null; if (click) Click(); };
        body.MouseMove += (_, e) => Drag(e);
        body.MouseEnter += (_, _) => Hover(true);
        body.MouseLeave += (_, _) => Hover(false);
        _leave.Tick += (_, _) => Leave();
        SourceInitialized += (_, _) => { Shell.Quiet(this); Screens.HideFromCapture(this); };
        Settings.Changed += OnSettings;
        Closed += (_, _) => { Settings.Changed -= OnSettings; Stack.Remove(this); Arrange(); Lean.Soon(); };
    }

    static Button Corner(string glyph, string name, HorizontalAlignment x, VerticalAlignment y, Action click)
    {
        var b = new Button { Content = Glyphs.Show(glyph, 17), ToolTip = name, HorizontalAlignment = x, VerticalAlignment = y, Margin = new(6), Focusable = false };
        b.SetResourceReference(StyleProperty, "CardDot");
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    static Button Pill(string text, Action click)
    {
        var b = new Button { Content = text, Margin = new(0, 2, 0, 2), Focusable = false };
        b.SetResourceReference(StyleProperty, "CardPill");
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Reduzida para o tamanho do cartao, na densidade pedida.</summary>
    internal static BitmapSource Shrink(BitmapSource image, double density)
    {
        var k = Math.Min(1, Math.Max(Wide * density / image.PixelWidth, Tall * density / image.PixelHeight));
        // Uma captura com rolagem e muito alta: a parte de cima basta.
        var most = (int)(image.PixelWidth * 1.6);
        if (image.PixelHeight > most * 2) { image = Capturer.Crop(image, new(0, 0, image.PixelWidth, most)); k = Math.Min(1, Wide * density / image.PixelWidth); }
        var small = new WriteableBitmap(new TransformedBitmap(image, new ScaleTransform(k, k)));
        small.Freeze();
        return small;
    }

    void OnSettings(string _) => Dress();

    void Dress()
    {
        var s = Settings.Current;
        _back.CornerRadius = _picture.CornerRadius = _over.CornerRadius = _rim.CornerRadius = new(s.Rounding);
        ((FrameworkElement)Content).LayoutTransform = new ScaleTransform(s.Scale, s.Scale);
        if (IsVisible) Dispatcher.BeginInvoke(Arrange, DispatcherPriority.Loaded);
        Rest();
    }

    void Hover(bool on)
    {
        _over.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(110)));
        if (on) _leave.Stop(); else Rest();
    }

    internal void ShowActions() { _over.BeginAnimation(OpacityProperty, null); _over.Opacity = 1; }

    void Click()
    {
        if (_sample) return;
        _capturer.Edit(_shot);
        Leave();
    }

    void Drag(MouseEventArgs e)
    {
        if (_press is not { } from || e.LeftButton != MouseButtonState.Pressed || _dragging || _sample) return;
        var d = e.GetPosition(this) - from;
        if (Math.Abs(d.X) < 5 && Math.Abs(d.Y) < 5) return;
        _press = null;
        _shot.Ready.Wait();
        if (!File.Exists(_shot.Path)) return;
        _dragging = true;
        _leave.Stop();
        var result = DragDropEffects.None;
        try { result = DragDrop.DoDragDrop(this, new DataObject(DataFormats.FileDrop, new[] { _shot.Path }), DragDropEffects.Copy); }
        finally { _dragging = false; }
        if (result != DragDropEffects.None) Leave(); else Rest();
    }

    public void Come()
    {
        while (Stack.Count(c => !c._leaving) >= Most) Stack.First(c => !c._leaving).Leave();
        Stack.Add(this);
        Opacity = 0;
        Show();
        UpdateLayout();
        Arrange();
        Slide(Away, 0, 1, 280, null);
        Rest();
    }

    static bool OnLeft => Settings.Current.Corner is ScreenCorner.TopLeft or ScreenCorner.BottomLeft;
    static double Away => OnLeft ? -50 : 50;

    void Rest()
    {
        _leave.Stop();
        // So a imagem conta: a sombra em volta tambem recebe o mouse, e sair por ela deixava o cartao parado.
        if (_body.IsMouseOver || _dragging || Settings.Current.Seconds == 0 || !IsVisible) return;
        _leave.Interval = TimeSpan.FromSeconds(Settings.Current.Seconds);
        _leave.Start();
    }

    internal void Leave()
    {
        _leave.Stop();
        if (_leaving) return;
        _leaving = true;
        Slide(0, Away, 0, 180, Close);
    }

    void Slide(double from, double to, double opacity, int ms, Action? then)
    {
        var time = TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? ms : 1);
        var fade = new DoubleAnimation(opacity, time);
        if (then is not null) fade.Completed += (_, _) => then();
        _slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, to, time) { EasingFunction = new CubicEase { EasingMode = then is null ? EasingMode.EaseOut : EasingMode.EaseIn } });
        BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>A mais nova fica no canto e empurra as outras, em cada monitor.</summary>
    static void Arrange()
    {
        var at = Settings.Current.Corner;
        var k = Settings.Current.Scale;
        foreach (var group in Stack.GroupBy(c => c._screen.Handle))
        {
            double used = 0;
            foreach (var c in group.Reverse())
            {
                var s = c._screen.Scale;
                Place.On(c, c._screen, (work, w, h) => (
                    OnLeft ? work.Left + (16 - Ui.Halo.Left * k) * s : work.Right - w - (16 - Ui.Halo.Right * k) * s,
                    at is ScreenCorner.TopLeft or ScreenCorner.TopRight ? work.Top + (16 - Ui.Halo.Top * k) * s + used : work.Bottom - h - (16 - Ui.Halo.Bottom * k) * s - used));
                used += (c.ActualHeight - (Ui.Halo.Top + Ui.Halo.Bottom) * k + Gap) * s;
            }
        }
    }

    /// <summary>Um cartao de mentira para os Ajustes.</summary>
    public static void Sample(Capturer capturer)
    {
        if (Stack.Find(c => c._sample && !c._leaving) is { } open) { open.Rest(); return; }
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x5C, 0xC8, 0xFF), Color.FromRgb(0x7B, 0x46, 0xD6), 40), null, new(0, 0, 432, 280));
        var image = new RenderTargetBitmap(432, 280, 96, 96, PixelFormats.Pbgra32);
        image.Render(v);
        var c = new Card(capturer, new Shot { Path = "", Saved = true, Movie = false }, image, Screens.UnderMouse()) { _sample = true };
        c._over.IsHitTestVisible = false;
        c.Come();
    }
}
