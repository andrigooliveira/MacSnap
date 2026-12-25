using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace MacSnap;

/// <summary>A barra do Command+Shift+5 do Mac: o que capturar, as opcoes e o botao.</summary>
sealed class CaptureBar : Grid
{
    readonly Session _session;
    readonly Overlay _on;
    readonly Dictionary<Pick, RadioButton> _picks = [];
    readonly Button _go;
    readonly Border _frost = new() { CornerRadius = new(Round), ClipToBounds = true };
    const double Round = 22;
    ContextMenu? _menu;
    internal Action ShowOptions { get; }

    public ContextMenu? Menu => _menu;
    public bool MenuOpen => _menu?.IsOpen == true;

    public CaptureBar(Session session, Overlay on)
    {
        (_session, _on) = (session, on);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(10, 9, 9, 9) };
        row.Children.Add(Button("close", Tr("Cancelar"), () => session.Finish(null)));
        Line();
        Choice(Pick.Screen, "screen", Tr("Capturar a tela inteira"));
        Choice(Pick.Window, "window", Tr("Capturar uma janela"));
        Choice(Pick.Area, "area", Tr("Capturar uma área"));
        Line();
        Choice(Pick.RecordScreen, "record-screen", Tr("Gravar a tela inteira"));
        Choice(Pick.RecordArea, "record-area", Tr("Gravar uma área"));
        Line();
        Choice(Pick.Scroll, "scroll", Tr("Capturar com rolagem"));
        Choice(Pick.Text, "text-scan", Tr("Copiar o texto de uma área"));
        Line();
        var options = new Button { Content = Down(Tr("Opções")), VerticalAlignment = VerticalAlignment.Center, Margin = new(4, 0, 4, 0), Focusable = false };
        options.SetResourceReference(StyleProperty, "BarButton");
        ShowOptions = () => Options(options);
        options.Click += (_, _) => ShowOptions();
        row.Children.Add(options);
        _go = new Button { VerticalAlignment = VerticalAlignment.Center, Margin = new(4, 0, 4, 0), Focusable = false, Foreground = Brushes.White };
        _go.SetResourceReference(StyleProperty, "BarButton");
        _go.SetResourceReference(BackgroundProperty, "Accent");
        _go.Click += (_, _) => session.Confirm(on);
        row.Children.Add(_go);

        var back = new Border { CornerRadius = new(Round), Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 10, Direction = 270, Opacity = 0.4 } };
        back.SetResourceReference(Border.BackgroundProperty, "FlyoutBrush");
        var frame = new Border { CornerRadius = new(Round), BorderThickness = new(1), Child = row };
        frame.SetResourceReference(Border.BorderBrushProperty, "PanelRim");
        Children.Add(back);
        Children.Add(_frost);
        Children.Add(frame);
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, Frost);
        MouseEnter += (_, _) => on.Refresh();
        MouseLeave += (_, _) => on.Refresh();
        Sync(true);

        void Line()
        {
            var l = new Border { Width = 1, Margin = new(6, 7, 6, 7) };
            l.SetResourceReference(Border.BackgroundProperty, "LineBrush");
            row.Children.Add(l);
        }
        void Choice(Pick pick, string glyph, string name)
        {
            var b = new RadioButton { Content = Glyphs.Show(glyph, 27), Width = 46, Height = 42, ToolTip = name, GroupName = "pick", Focusable = false };
            b.SetResourceReference(StyleProperty, "ToolToggle");
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => session.Use(pick);
            _picks[pick] = b;
            row.Children.Add(b);
        }
    }

    /// <summary>O fundo fosco: a foto da tela ja esta parada, entao basta borrar uma vez o pedaco atras da barra.</summary>
    void Frost()
    {
        if (!IsLoaded || ActualWidth < 1 || !GlassPane.Active) { _frost.Background = null; return; }
        var k = _on.Screen.Scale;
        var at = TranslatePoint(new(), _on);
        double w = _on.Frozen.PixelWidth, h = _on.Frozen.PixelHeight;
        var part = Rect.Intersect(new(at.X * k, at.Y * k, ActualWidth * k, ActualHeight * k), new(0, 0, w, h));
        if (part.IsEmpty || part.Width < 1 || part.Height < 1) return;
        const double shrink = 0.25;
        var cut = new System.Windows.Media.Imaging.CroppedBitmap(_on.Frozen, new((int)part.X, (int)part.Y, (int)part.Width, (int)part.Height));
        var small = new System.Windows.Media.Imaging.FormatConvertedBitmap(new System.Windows.Media.Imaging.TransformedBitmap(cut, new ScaleTransform(shrink, shrink)), PixelFormats.Bgr32, null, 0);
        int sw = small.PixelWidth, sh = small.PixelHeight;
        byte[] pixels = new byte[sw * sh * 4], spare = new byte[pixels.Length];
        small.CopyPixels(pixels, sw * 4, 0);
        GlassBlur.Run(pixels, spare, sw, sh, 30 * k * shrink);
        var blurred = System.Windows.Media.Imaging.BitmapSource.Create(sw, sh, 96, 96, PixelFormats.Bgr32, null, pixels, sw * 4);
        var tint = new SolidColorBrush(((SolidColorBrush)FindResource("FlyoutBrush")).Color) { Opacity = 0.72 };
        var all = new RectangleGeometry(new(0, 0, sw, sh));
        _frost.Background = new DrawingBrush(new DrawingGroup { Children = { new ImageDrawing(blurred, all.Rect), new GeometryDrawing(tint, null, all) } }) { Stretch = Stretch.Fill };
    }

    /// <summary>O texto com a setinha dos menus do Mac.</summary>
    static StackPanel Down(string text)
    {
        var words = Ui.Text();
        words.Text = text;
        var sign = new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0L3.5,3.5L7,0"), StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center, Margin = new(7, 2, 0, 0) };
        sign.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "PaneDim");
        return new() { Orientation = Orientation.Horizontal, Children = { words, sign } };
    }

    static Button Button(string glyph, string name, Action click)
    {
        var b = new Button { Content = Glyphs.Show(glyph, 21), Height = 42, ToolTip = name, Focusable = false };
        b.SetResourceReference(StyleProperty, "ToolButton");
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    public void Sync(bool ready)
    {
        _picks[_session.Pick].IsChecked = true;
        var records = _session.Pick is Pick.RecordArea or Pick.RecordScreen;
        _go.Content = records ? Tr("Gravar") : _session.Pick == Pick.Text ? Tr("Copiar") : Tr("Capturar");
        // Janela se escolhe com um clique nela.
        _go.IsEnabled = _session.Pick != Pick.Window && (!_session.PicksArea || ready);
    }

    void Options(Button from)
    {
        var s = Settings.Current;
        _menu = new ContextMenu { PlacementTarget = from, Placement = PlacementMode.Top };
        if (_session.Pick is Pick.RecordArea or Pick.RecordScreen)
        {
            Head(Tr("Formato"));
            Item("film", Tr("Vídeo (MP4)"), s.Movie == MovieFormat.Mp4, () => s.Movie = MovieFormat.Mp4);
            Item("picture", Tr("GIF, sem som"), s.Movie == MovieFormat.Gif, () => s.Movie = MovieFormat.Gif);
            Head(Tr("Som"));
            Item("volume", Tr("Som do computador"), s.RecordSound, () => s.RecordSound = !s.RecordSound);
            Item("mic", Tr("Microfone"), s.RecordMic, () => s.RecordMic = !s.RecordMic);
            Head(Tr("Opções"));
            Item("cursor", Tr("Mostrar o cursor"), s.RecordCursor, () => s.RecordCursor = !s.RecordCursor);
        }
        else
        {
            Head(Tr("Temporizador"));
            Item("clock", Tr("Nenhum"), s.Delay == 0, () => s.Delay = 0);
            foreach (var n in new[] { 3, 5, 10 }) Item("timer", Tr("{0} segundos", n), s.Delay == n, () => s.Delay = n);
            Head(Tr("Opções"));
            Item("copy", Tr("Copiar ao capturar"), s.AutoCopy, () => s.AutoCopy = !s.AutoCopy);
            Item("picture", Tr("Mostrar a miniatura"), s.ShowCard, () => s.ShowCard = !s.ShowCard);
            Item("cursor", Tr("Mostrar o cursor"), s.Cursor, () => s.Cursor = !s.Cursor);
        }
        _menu.Items.Add(new Separator());
        Go("folder", Tr("Guardar em") + "…", SettingsWindow.Capture);
        Go("keyboard", Tr("Atalhos") + "…", SettingsWindow.Keys);
        Go("gear", Tr("Ajustes…"), 0);
        _menu.IsOpen = true;

        // Os Ajustes abririam atras do veu: a escolha termina antes.
        void Go(string icon, string text, int tab) => Item(icon, text, false, () => { _session.Finish(null); Dispatcher.BeginInvoke(() => SettingsWindow.Open(tab)); });
        void Head(string text)
        {
            if (_menu!.Items.Count > 0) _menu.Items.Add(new Separator());
            var t = Ui.Text(11.5, dim: true, bold: true);
            (t.Text, t.Margin) = (text, new(-30, 0, 0, -2));
            _menu.Items.Add(new MenuItem { Header = t, IsHitTestVisible = false, Focusable = false });
        }
        void Item(string icon, string text, bool on, Action click)
        {
            var i = new MenuItem { Header = text, Icon = Glyphs.Show(icon, 17), InputGestureText = on ? "✓" : "" };
            i.Click += (_, _) => click();
            _menu!.Items.Add(i);
        }
    }
}
