using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace MacSnap;

/// <summary>A janela de edicao: ferramentas em cima, o que cada uma ajusta logo abaixo, e a mesa.</summary>
sealed class Editor : Window
{
    static readonly (Tool Tool, string Glyph, string Name, Key Key)[] Tools =
    [
        (Tool.Pointer, "pointer", Tr("Selecionar"), Key.V), (Tool.Arrow, "arrow", Tr("Seta"), Key.A), (Tool.Line, "line", Tr("Linha"), Key.L), (Tool.Box, "box", Tr("Retângulo"), Key.R), (Tool.Oval, "oval", Tr("Elipse"), Key.O),
        (Tool.Pen, "pen", Tr("Lápis"), Key.P), (Tool.Marker, "marker", Tr("Marca-texto"), Key.H), (Tool.Text, "text", Tr("Texto"), Key.T), (Tool.Count, "count", Tr("Número"), Key.N), (Tool.Blur, "blur", Tr("Esconder"), Key.B),
        (Tool.Crop, "crop", Tr("Recortar"), Key.C), (Tool.Scene, "scene", Tr("Fundo"), Key.F)
    ];
    static readonly string[] Inks = ["#FF453A", "#FF9F0A", "#FFD60A", "#30D158", "#0A84FF", "#BF5AF2", "#FFFFFF", "#1D1D1F"];

    readonly Capturer _capturer;
    readonly Shot _shot;
    readonly Board _board;
    readonly double _unit;
    readonly Dictionary<Tool, RadioButton> _buttons = [];
    readonly StackPanel _options = new() { Orientation = Orientation.Horizontal, Height = 34, HorizontalAlignment = HorizontalAlignment.Center };
    readonly Canvas _typing = new();
    readonly ScrollViewer _scroll;
    readonly Button _undo, _redo;
    readonly TextBlock _info = Ui.Text(12, dim: true);
    TextBox? _box;
    (Mark Mark, bool Fresh)? _writing;
    bool _fit = true, _copied, _sync;

    internal Board Board => _board;

    public Editor(Capturer capturer, Shot shot, BitmapSource image)
    {
        (_capturer, _shot, _unit) = (capturer, shot, shot.Scale);
        Title = Path.GetFileName(shot.Path);
        FontFamily = new("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;
        SetResourceReference(BackgroundProperty, "Knob");
        SetResourceReference(ForegroundProperty, "Fg");
        ResizeMode = ResizeMode.CanResize;
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new() { CaptionHeight = 54, ResizeBorderThickness = new(6), GlassFrameThickness = new(0, 0, 0, 1), CornerRadius = new(0), UseAeroCaptionButtons = false });
        var here = Screens.UnderMouse();
        double availW = here.Work.Width / here.Scale, availH = here.Work.Height / here.Scale;
        MinWidth = Math.Min(990, availW);
        MinHeight = 420;
        Width = Math.Clamp(image.PixelWidth / _unit + 90, MinWidth, Math.Max(MinWidth, availW * 0.88));
        Height = Math.Clamp(image.PixelHeight / _unit + 210, 520, Math.Max(520, availH * 0.88));
        _board = new Board(image, _unit) { Ink = (Color)ColorConverter.ConvertFromString(Settings.Current.InkColor), InkSize = Settings.Current.Ink };

        // Os botoes do Windows, no lugar em que a mao ja os procura.
        var frame = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        frame.Children.Add(Caption("\uE921", Tr("Minimizar"), () => WindowState = WindowState.Minimized));
        var grow = Caption("\uE922", Tr("Aumentar a janela"), () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        frame.Children.Add(grow);
        frame.Children.Add(Caption("\uE8BB", Tr("Fechar"), Close));
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(_undo = Plain("undo", Tr("Desfazer") + "  Ctrl+Z", _board.Undo));
        left.Children.Add(_redo = Plain("redo", Tr("Refazer") + "  Ctrl+Y", _board.Redo));
        var middle = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var (tool, glyph, name, key) in Tools)
        {
            var b = new RadioButton { Content = Glyphs.Show(glyph, 22), ToolTip = $"{name}  {key}", GroupName = "tool", IsChecked = tool == _board.Tool, Focusable = false };
            b.SetResourceReference(StyleProperty, "ToolToggle");
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => Use(tool);
            _buttons[tool] = b;
            middle.Children.Add(b);
        }
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(Plain("text-scan", Tr("Copiar o texto da imagem"), async () => await Reader.Copy(_board.Render(), Screens.UnderMouse())));
        right.Children.Add(Plain("pin", Tr("Fixar na tela"), () => { Pin.Show(_capturer, _shot, image: _board.Render()); }));
        right.Children.Add(Plain("copy", Tr("Copiar") + "  Ctrl+C", Copy));
        var save = new Button { Content = Tr("Salvar"), ToolTip = "Ctrl+S", Margin = new(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White, Focusable = false };
        save.SetResourceReference(StyleProperty, "BarButton");
        save.SetResourceReference(BackgroundProperty, "Accent");
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(save, true);
        save.Click += (_, _) => SaveAndClose();
        right.Children.Add(save);

        var top = new Grid { Margin = new(12, 8, 12, 4) };
        foreach (var width in new[] { new GridLength(1, GridUnitType.Star), GridLength.Auto, new GridLength(1, GridUnitType.Star) }) top.ColumnDefinitions.Add(new() { Width = width });
        var tray = Ui.Group(middle);
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(tray, true);
        Grid.SetColumn(tray, 1);
        Grid.SetColumn(right, 2);
        right.Margin = new(12, 0, 3 * 46, 0); // ao lado dos botoes da janela
        // As ferramentas ficam no meio enquanto ha espaco; sem ele, cedem para a esquerda.
        right.SizeChanged += (_, _) => top.ColumnDefinitions[2].MinWidth = right.ActualWidth + right.Margin.Left + right.Margin.Right;
        right.HorizontalAlignment = HorizontalAlignment.Right;
        top.Children.Add(left);
        top.Children.Add(tray);
        top.Children.Add(right);
        var bar = new Border { BorderThickness = new(0, 0, 0, 1), Child = new StackPanel { Children = { top, _options } }, Padding = new(0, 0, 0, 6) };
        bar.SetResourceReference(Border.BackgroundProperty, "SideBrush");
        bar.SetResourceReference(Border.BorderBrushProperty, "HoverBrush");

        // O campo de texto mora em uma camada do mesmo tamanho da mesa.
        var shade = new Border { Margin = new(1), Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 5, Direction = 270, Opacity = 0.28 } }; // parada: desenhar por cima nao a refaz
        shade.SetResourceReference(Border.BackgroundProperty, "Knob"); // onde a imagem for transparente
        var table = new Grid { Margin = new(28), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { shade, _board, _typing } };
        _scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = table, Focusable = false };
        _scroll.SizeChanged += (_, _) => { if (_fit) Fit(); };
        _scroll.PreviewMouseLeftButtonDown += (_, e) => { if (_box is not null && !_box.IsMouseOver) { EndTyping(); if (!_board.IsMouseOver) e.Handled = true; } };
        _scroll.PreviewMouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            _fit = false;
            _board.Zoom *= Math.Pow(1.15, e.Delta / 120.0);
            ShowInfo();
            e.Handled = true;
        };
        _info.HorizontalAlignment = HorizontalAlignment.Right;
        _info.VerticalAlignment = VerticalAlignment.Bottom;
        _info.Margin = new(0, 0, 16, 8);
        _info.IsHitTestVisible = false;
        var body = new DockPanel();
        var head = new Grid { Children = { bar, frame } };
        DockPanel.SetDock(head, Dock.Top);
        body.Children.Add(head);
        body.Children.Add(new Grid { Children = { _scroll, _info } });
        // Aumentada, a janela passa um pouco da tela: a folga traz o conteudo de volta.
        StateChanged += (_, _) => { var full = WindowState == WindowState.Maximized; body.Margin = new(full ? 7 : 0); grow.Content = full ? "\uE923" : "\uE922"; };
        Content = body;

        _board.Changed += Sync;
        _board.Typing += Type;
        SourceInitialized += (_, _) => PaintTitleBar();
        Loaded += (_, _) => Place.On(this, here, (r, w, h) => (r.Left + (r.Width - w) / 2, r.Top + (r.Height - h) / 2));
        Theme.Changed += PaintTitleBar;
        Closing += OnClosing;
        Closed += (_, _) => { Theme.Changed -= PaintTitleBar; Content = null; Lean.Soon(); };
        ShowOptions();
        Sync();
    }

    static Button Caption(string sign, string name, Action click)
    {
        var b = new Button { Content = sign, Tag = sign == "\uE8BB" ? "close" : null, ToolTip = name };
        b.SetResourceReference(StyleProperty, "CaptionButton");
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    static Button Plain(string glyph, string name, Action click)
    {
        var b = new Button { Content = Glyphs.Show(glyph, 21), ToolTip = name, Focusable = false };
        b.SetResourceReference(StyleProperty, "ToolButton");
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    internal void Use(Tool tool)
    {
        EndTyping();
        _board.Tool = tool;
        _buttons[tool].IsChecked = true;
        if (tool == Tool.Scene && _board.Doc.Scene is null) _board.SetScene(Scene.Parse(Settings.Current.Scene), "");
        ShowOptions();
        if (_fit) Fit();
    }

    void Sync()
    {
        _undo.IsEnabled = _board.CanUndo;
        _redo.IsEnabled = _board.CanRedo;
        _copied = false;
        ShowOptions();
        if (_fit) Fit(); else ShowInfo();
    }

    void ShowInfo() => _info.Text = $"{_board.Output.Width:0} × {_board.Output.Height:0}   {_board.Zoom * _unit:P0}";

    /// <summary>A imagem inteira na janela, sem passar do tamanho real.</summary>
    void Fit()
    {
        double w = _scroll.ActualWidth - 58, h = _scroll.ActualHeight - 58;
        if (w < 20 || h < 20) return;
        _board.Zoom = Math.Min(1 / _unit, Math.Min(w / _board.Output.Width, h / _board.Output.Height));
        ShowInfo();
    }

    // ---- A segunda linha: o que a ferramenta em uso ajusta ----

    string _shown = "";

    void ShowOptions()
    {
        var kind = _board.Selected?.Kind ?? _board.Tool;
        var state = kind + "|" + (_board.Selected?.Color ?? _board.Ink) + "|" + (_board.Selected?.Cover ?? _board.Cover) + "|" + _board.Doc.Scene?.Style;
        if (state == _shown) return;
        _shown = state;
        _options.Children.Clear();
        _sync = true;
        switch (kind)
        {
            case Tool.Pointer: Hint(Tr("Clique em uma marca para mover, mudar ou apagar")); break;
            case Tool.Crop:
                Hint(Tr("Arraste para recortar"));
                _options.Children.Add(Text(Tr("Imagem inteira"), _board.ResetCrop));
                break;
            case Tool.Scene:
                var scene = _board.Doc.Scene;
                _options.Children.Add(Swatch(null, scene is null, Tr("Sem fundo"), () => _board.SetScene(null, "")));
                for (var i = 0; i < Scene.Styles.Length; i++) { var style = i; _options.Children.Add(Swatch(Scene.BrushOf(i), scene?.Style == i, Tr("Fundo {0}", i + 1), () => PutScene(s => s with { Style = style }, ""))); }
                if (scene is null) break;
                Slide(Tr("Margem"), 8, 160, scene.Pad, v => PutScene(s => s with { Pad = v }, "margem"));
                Slide(Tr("Cantos"), 0, 40, scene.Corner, v => PutScene(s => s with { Corner = v }, "cantos"));
                break;
            default:
                var cover = _board.Selected?.Cover ?? _board.Cover;
                if (kind == Tool.Blur)
                    foreach (var (c, name) in new[] { (Cover.Pixels, Tr("Blocos")), (Cover.Blur, Tr("Desfoque")), (Cover.Solid, Tr("Tarja")) })
                    {
                        var b = new RadioButton { Content = name, GroupName = "cover", IsChecked = c == cover, Focusable = false, VerticalAlignment = VerticalAlignment.Center };
                        b.SetResourceReference(StyleProperty, "Segment");
                        b.Click += (_, _) => { _board.Restyle(cover: c); ShowOptions(); };
                        _options.Children.Add(b);
                    }
                if (kind != Tool.Blur || cover == Cover.Solid)
                    foreach (var ink in Inks)
                    {
                        var color = (Color)ColorConverter.ConvertFromString(ink);
                        _options.Children.Add(Swatch(new SolidColorBrush(color), color == (_board.Selected?.Color ?? _board.Ink), ink, () => { _board.Restyle(color: color); Settings.Current.InkColor = ink; ShowOptions(); }));
                    }
                if (kind != Tool.Blur) Slide(Tr("Tamanho"), 1, 20, _board.Selected?.Size ?? _board.InkSize, v => { _board.Restyle(size: v); Settings.Current.Ink = v; });
                break;
        }
        _sync = false;

        void Hint(string text) { var t = Ui.Text(12.5, dim: true); (t.Text, t.VerticalAlignment) = (text, VerticalAlignment.Center); _options.Children.Add(t); }
        void Slide(string name, double least, double most, double value, Action<double> change)
        {
            var t = Ui.Text(12, dim: true);
            (t.Text, t.VerticalAlignment, t.Margin) = (name, VerticalAlignment.Center, new(16, 0, 8, 0));
            var s = new Slider { Minimum = least, Maximum = most, Value = value, Width = 120, TickFrequency = 1, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center, Focusable = false };
            AutomationProperties.SetName(s, name);
            s.ValueChanged += (_, e) => { if (!_sync) change(e.NewValue); };
            _options.Children.Add(t);
            _options.Children.Add(s);
        }
    }

    void PutScene(Func<Scene, Scene> change, string run)
    {
        var next = change(_board.Doc.Scene ?? Scene.Parse(Settings.Current.Scene));
        _board.SetScene(next, run);
        Settings.Current.Scene = next.Save();
    }

    static Button Text(string text, Action click)
    {
        var b = new Button { Content = text, VerticalAlignment = VerticalAlignment.Center, Margin = new(14, 0, 0, 0), Focusable = false };
        b.SetResourceReference(StyleProperty, "CapsuleButton");
        b.Click += (_, _) => click();
        return b;
    }

    static RadioButton Swatch(Brush? fill, bool on, string name, Action click)
    {
        var b = new RadioButton { IsChecked = on, ToolTip = name, Background = fill ?? Brushes.Transparent, Tag = fill is null ? "none" : null, GroupName = "swatch", Focusable = false, VerticalAlignment = VerticalAlignment.Center };
        b.SetResourceReference(StyleProperty, "Swatch");
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    // ---- Texto ----

    void Type(Mark mark, bool fresh)
    {
        EndTyping();
        _writing = (mark, fresh);
        var at = _board.View(mark.Points[0]);
        _box = new TextBox
        {
            Text = mark.Text, AcceptsReturn = true, FontSize = mark.FontSize * _board.Zoom, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(mark.Color), CaretBrush = new SolidColorBrush(mark.Color),
            Background = Brushes.Transparent, BorderThickness = new(0), Padding = new(0), MinWidth = 30
        };
        // O campo do WPF tem 2 de folga por dentro.
        Canvas.SetLeft(_box, at.X - 2);
        Canvas.SetTop(_box, at.Y);
        _typing.Children.Add(_box);
        _board.HideWhileTyping(mark);
        var box = _box;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => { box.Focus(); box.SelectAll(); });
    }

    void EndTyping()
    {
        if (_box is null || _writing is not { } w) return;
        var text = _box.Text;
        _typing.Children.Remove(_box);
        (_box, _writing) = (null, null);
        _board.Typed(w.Mark, text, w.Fresh);
        Focus();
    }

    // ---- Salvar e copiar ----

    void Copy()
    {
        EndTyping();
        if (Pasteboard.Image(_board.Render())) { _copied = true; Toast.Show("check", Tr("Captura copiada"), ""); }
        else Toast.Show("warn", Tr("Outro programa está usando a área de transferência"), "");
    }

    internal void SaveAndClose(bool elsewhere = false) { if (Save(elsewhere)) Close(); }

    bool Save(bool elsewhere = false)
    {
        EndTyping();
        try
        {
            var image = _board.Render();
            if (elsewhere)
            {
                var d = new SaveFileDialog { FileName = Path.GetFileNameWithoutExtension(_shot.Path), Filter = "PNG|*.png|JPG|*.jpg", InitialDirectory = Gallery.Folder };
                if (d.ShowDialog(this) != true) return false;
                Gallery.Encode(image, d.FileName);
            }
            else
            {
                _capturer.Gallery.Replace(_shot, image);
                _capturer.Gallery.Save(_shot);
                if (Settings.Current.AutoCopy) Pasteboard.Image(image);
            }
            _board.Dirty = false;
            Toast.Show("check", Tr("Captura guardada"), elsewhere ? "" : Path.GetFileName(_shot.Path));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { Ask.Show(this, "warn", Tr("Não deu certo"), e.Message, "OK"); return false; }
    }

    void OnClosing(object? s, System.ComponentModel.CancelEventArgs e)
    {
        EndTyping();
        if (!_board.Dirty || _copied) return;
        var answer = Ask.Show(this, "picture", Tr("Quer salvar o que você mudou?"), Title, Tr("Salvar"), Tr("Não salvar"), Tr("Cancelar"));
        e.Cancel = answer == 2 || answer == 0 && !Save();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (ctrl && e.Key == Key.S) { e.Handled = true; SaveAndClose(shift); return; }
        if (_box is not null)
        {
            if (e.Key == Key.Escape || ctrl && e.Key == Key.Return) { EndTyping(); e.Handled = true; }
            return;
        }
        var step = shift ? 10 : 1;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Z when ctrl && !shift: _board.Undo(); break;
            case Key.Y when ctrl: case Key.Z when ctrl: _board.Redo(); break;
            case Key.C when ctrl: Copy(); break;
            case Key.D0 or Key.NumPad0 when ctrl: _fit = true; Fit(); break;
            case Key.D1 or Key.NumPad1 when ctrl: _fit = false; _board.Zoom = 1 / _unit; ShowInfo(); break;
            case Key.W when ctrl: Close(); break;
            case Key.Delete or Key.Back: _board.Delete(); break;
            case Key.Left: _board.Nudge(new(-step, 0)); break;
            case Key.Right: _board.Nudge(new(step, 0)); break;
            case Key.Up: _board.Nudge(new(0, -step)); break;
            case Key.Down: _board.Nudge(new(0, step)); break;
            case Key.Return when _board.Tool == Tool.Crop: Use(Tool.Pointer); break;
            case Key.Escape: if (!_board.Unselect()) { if (_board.Tool == Tool.Crop) Use(Tool.Pointer); else Close(); } break;
            default:
                e.Handled = false;
                if (!ctrl && Array.Find(Tools, t => t.Key == e.Key) is { Glyph: not null } tool) { Use(tool.Tool); e.Handled = true; }
                break;
        }
    }

    void PaintTitleBar()
    {
        var dark = Theme.IsLight ? 0 : 1;
        var h = new WindowInteropHelper(this).Handle;
        DwmSetWindowAttribute(h, 20, ref dark, sizeof(int));
        var round = 2;
        DwmSetWindowAttribute(h, 33, ref round, sizeof(int));
    }

    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint h, int what, ref int value, int size);
}
