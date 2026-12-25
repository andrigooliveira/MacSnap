using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MacSnap;

/// <summary>A mesa do editor: mostra a imagem com as marcas e recebe o mouse.</summary>
sealed class Board : FrameworkElement
{
    readonly BitmapSource _image;
    readonly double _unit;
    readonly Covers _covers;
    readonly DrawingVisual _tools = new();
    readonly Stack<Doc> _past = [], _future = [];
    ContainerVisual? _shown;
    DrawingVisual? _marks;
    Size _size;
    Tool _tool = Tool.Arrow;
    double _zoom = 1;
    Mark? _hidden; // o texto que esta sendo digitado
    Point _from, _last;
    Rect _cropBefore;
    int _grip = -1; // alca; 8: mover; 9: desenhando
    bool _saved;
    string _run = "";

    public Doc Doc { get; private set; }
    public Mark? Selected { get; private set; }
    public Color Ink { get; set; }
    public double InkSize { get; set; } = 4;
    public Cover Cover { get; set; }
    public bool CanUndo => _past.Count > 0;
    public bool CanRedo => _future.Count > 0;
    public bool Dirty { get; set; }
    public double Zoom { get => _zoom; set { _zoom = Math.Clamp(value, 0.05, 8); InvalidateMeasure(); Place(); } }
    public Size Output => _size;
    double Pad => _tool == Tool.Crop ? 0 : Doc.Pad(_unit);
    Point Corner => _tool == Tool.Crop ? new() : Doc.Crop.TopLeft;

    /// <summary>Mudou algo que a barra mostra.</summary>
    public event Action? Changed;
    /// <summary>Digitar um texto novo ou editar um que existe.</summary>
    public event Action<Mark, bool>? Typing;

    public Board(BitmapSource image, double unit)
    {
        (_image, _unit) = (image, unit);
        _covers = new(image, unit);
        Doc = new() { Crop = new(0, 0, image.PixelWidth, image.PixelHeight) };
        ClipToBounds = false;
        Rebuild();
    }

    public Tool Tool
    {
        get => _tool;
        set
        {
            if (_tool == value) return;
            var crops = _tool == Tool.Crop || value == Tool.Crop;
            _tool = value;
            if (value != Tool.Pointer) Selected = null;
            if (crops) Rebuild(); else Touch();
            Changed?.Invoke();
        }
    }

    protected override int VisualChildrenCount => _shown is null ? 0 : 2;
    protected override Visual GetVisualChild(int index) => index == 0 ? _shown! : _tools;
    protected override Size MeasureOverride(Size _) => new(_size.Width * _zoom, _size.Height * _zoom);
    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint); // a mesa toda recebe o mouse

    /// <summary>Refaz tudo: mudou o recorte ou o fundo.</summary>
    void Rebuild()
    {
        if (_shown is not null) { RemoveVisualChild(_shown); RemoveVisualChild(_tools); }
        (_shown, _marks, _size) = Doc.Compose(_image, _unit, _tool == Tool.Crop);
        AddVisualChild(_shown);
        AddVisualChild(_tools);
        InvalidateMeasure();
        Place();
    }

    void Place()
    {
        var t = new ScaleTransform(_zoom, _zoom);
        _shown!.Transform = t;
        Touch();
    }

    /// <summary>So as marcas e as alcas.</summary>
    void Touch()
    {
        Doc.DrawMarks(_marks!, _covers, _hidden);
        using var dc = _tools.RenderOpen();
        if (_tool == Tool.Crop) { Trim(dc); return; }
        if (Selected is not { } m || _hidden == m) return;
        var line = new Pen((Brush)FindResource("Accent"), 1.2);
        if (m.TwoEnds) { Dot(dc, View(m.Points[0])); Dot(dc, View(m.Points[1])); return; }
        var r = new Rect(View(m.Bounds.TopLeft), View(m.Bounds.BottomRight));
        dc.DrawRoundedRectangle(null, line, Rect.Inflate(r, 4, 4), 3, 3);
        if (m.Boxed) foreach (var p in Veil.Spots(r)) Dot(dc, p);
    }

    void Dot(DrawingContext dc, Point p) => dc.DrawEllipse(Brushes.White, new Pen((Brush)FindResource("Accent"), 1.6), p, 5, 5);

    void Trim(DrawingContext dc)
    {
        var r = new Rect(View(Doc.Crop.TopLeft), View(Doc.Crop.BottomRight));
        var all = new Rect(0, 0, _size.Width * _zoom, _size.Height * _zoom);
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)), null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(r)));
        dc.DrawRectangle(null, new Pen(Brushes.White, 1.5), r);
        var thin = new Pen(new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255)), 0.75);
        for (var i = 1; i < 3; i++)
        {
            dc.DrawLine(thin, new(r.Left + r.Width * i / 3, r.Top), new(r.Left + r.Width * i / 3, r.Bottom));
            dc.DrawLine(thin, new(r.Left, r.Top + r.Height * i / 3), new(r.Right, r.Top + r.Height * i / 3));
        }
        foreach (var p in Veil.Spots(r)) Dot(dc, p);
    }

    /// <summary>De pixels da imagem para a tela, e de volta.</summary>
    public Point View(Point p) => new((p.X - Corner.X + Pad) * _zoom, (p.Y - Corner.Y + Pad) * _zoom);
    Point Image(Point p) => new(p.X / _zoom - Pad + Corner.X, p.Y / _zoom - Pad + Corner.Y);

    // ---- Desfazer ----

    /// <summary>Guarda como estava antes de mudar. Mudancas seguidas com o mesmo nome contam como uma.</summary>
    void Remember(string run = "")
    {
        if (run != "" && run == _run) return;
        _run = run;
        _past.Push(Doc.Clone());
        _future.Clear();
        Dirty = true;
    }

    public void Undo() => Swap(_past, _future);
    public void Redo() => Swap(_future, _past);

    void Swap(Stack<Doc> from, Stack<Doc> to)
    {
        if (from.Count == 0) return;
        to.Push(Doc);
        Doc = from.Pop();
        (Selected, _run, Dirty) = (null, "", true);
        Rebuild();
        Changed?.Invoke();
    }

    // ---- O que a barra muda ----

    public void Restyle(Color? color = null, double? size = null, Cover? cover = null)
    {
        if (color is { } c) Ink = c;
        if (size is { } s) InkSize = s;
        if (cover is { } v) Cover = v;
        if (Selected is not { } m) return;
        Remember(size is null ? "" : "tamanho");
        if (color is not null) m.Color = Ink;
        if (size is not null) m.Size = InkSize;
        if (cover is not null) m.Cover = Cover;
        Touch();
    }

    public void SetScene(Scene? scene, string run) { if (Doc.Scene == scene) return; Remember(run); Doc.Scene = scene; Rebuild(); Changed?.Invoke(); }

    public void ResetCrop() { Remember(); Doc.Crop = new(0, 0, _image.PixelWidth, _image.PixelHeight); Rebuild(); Changed?.Invoke(); }

    public void Delete()
    {
        if (Selected is not { } m) return;
        Remember();
        Doc.Marks.Remove(m);
        Selected = null;
        Touch();
        Changed?.Invoke();
    }

    public void Nudge(Vector d) { if (Selected is not { } m) return; Remember("empurrar"); m.Move(d); Touch(); }

    public bool Unselect() { if (Selected is null) return false; Selected = null; Touch(); Changed?.Invoke(); return true; }

    public void HideWhileTyping(Mark? m) { _hidden = m; Touch(); }

    /// <summary>Termina a digitacao. fresh: a marca ainda nao estava no desenho.</summary>
    public void Typed(Mark m, string text, bool fresh)
    {
        _hidden = null;
        if (text.Trim() == "" && fresh || text == m.Text && !fresh) { Touch(); return; }
        Remember();
        if (text.Trim() == "") { Doc.Marks.Remove(m); Selected = null; }
        else { m.Text = text; if (fresh) Doc.Marks.Add(m); Selected = m; }
        Touch();
        Changed?.Invoke();
    }

    public void Add(Mark m) { Remember(); Doc.Marks.Add(m); Touch(); Changed?.Invoke(); }

    public BitmapSource Render() => Doc.Render(_image, _unit, _covers);

    // ---- Mouse ----

    int GripAt(Point view)
    {
        Rect r;
        if (_tool == Tool.Crop) r = new(View(Doc.Crop.TopLeft), View(Doc.Crop.BottomRight));
        else if (Selected is not { } m) return -1;
        else if (m.TwoEnds) { for (var i = 0; i < 2; i++) if ((View(m.Points[i]) - view).Length < 11) return i; return -1; }
        else if (m.Boxed) r = new(View(m.Frame.TopLeft), View(m.Frame.BottomRight));
        else return -1;
        var spots = Veil.Spots(r);
        for (var i = 0; i < 8; i++) if ((spots[i] - view).Length < 11) return i;
        return -1;
    }

    Mark? Find(Point p)
    {
        var slack = 6 / _zoom;
        return Enumerable.Reverse(Doc.Marks).FirstOrDefault(m => m.Hit(p, slack, false)) ?? Enumerable.Reverse(Doc.Marks).FirstOrDefault(m => m.Hit(p, slack, true));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Press(e.GetPosition(this), e.ClickCount);
        if (_grip >= 0) CaptureMouse();
        e.Handled = true;
    }

    internal void Press(Point view, int clicks = 1)
    {
        var p = Image(view);
        (_from, _last, _saved, _run) = (p, p, false, "");
        _grip = GripAt(view);
        if (_tool == Tool.Crop)
        {
            _cropBefore = Doc.Crop;
            if (_grip < 0) _grip = Doc.Crop.Contains(p) && Doc.Crop.Size != new Size(_image.PixelWidth, _image.PixelHeight) ? 8 : 9;
            return;
        }
        if (_grip >= 0) return;
        if (_tool is Tool.Pointer or Tool.Scene || _tool == Tool.Text && Find(p) is { Kind: Tool.Text })
        {
            Selected = Find(p);
            if (Selected is { Kind: Tool.Text } t && (clicks == 2 || _tool == Tool.Text)) { Typing?.Invoke(t, false); return; }
            if (Selected is not null) _grip = 8;
            Touch();
            Changed?.Invoke();
            return;
        }
        var m = new Mark { Kind = _tool, Points = [p], Color = Ink, Size = InkSize, Unit = _unit, Cover = Cover };
        if (_tool == Tool.Text) { Selected = null; Typing?.Invoke(m, true); return; }
        if (_tool == Tool.Count) m.Number = Doc.Marks.Where(x => x.Kind == Tool.Count).Select(x => x.Number).DefaultIfEmpty().Max() + 1;
        else if (_tool is not (Tool.Pen or Tool.Marker)) m.Points.Add(p);
        Remember();
        _saved = true;
        Doc.Marks.Add(m);
        Selected = m;
        _grip = 9;
        Touch();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var view = e.GetPosition(this);
        if (_grip < 0)
        {
            var g = GripAt(view);
            Cursor = g >= 0 ? Selected?.TwoEnds == true && _tool != Tool.Crop ? Cursors.SizeAll : g switch { 0 or 7 => Cursors.SizeNWSE, 2 or 5 => Cursors.SizeNESW, 1 or 6 => Cursors.SizeNS, _ => Cursors.SizeWE }
                : _tool is Tool.Pointer or Tool.Scene ? Find(Image(view)) is null ? Cursors.Arrow : Cursors.SizeAll : _tool == Tool.Text ? Cursors.IBeam : Cursors.Cross;
            return;
        }
        Drag(view);
    }

    internal void Drag(Point view)
    {
        var p = Image(view);
        var straight = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var all = new Rect(0, 0, _image.PixelWidth, _image.PixelHeight);
        if (_tool == Tool.Crop)
        {
            if (!_saved) { Remember(); _saved = true; }
            var r = _grip == 9 ? new Rect(_from, p) : _grip == 8 ? new Rect(_cropBefore.Location + (p - _from), _cropBefore.Size) : Veil.Stretch(_cropBefore, _grip, p - _from, 8);
            if (_grip == 8) r.Location = new(Math.Clamp(r.X, 0, all.Width - r.Width), Math.Clamp(r.Y, 0, all.Height - r.Height));
            r = Rect.Intersect(r, all);
            if (!r.IsEmpty && r.Width >= 8 && r.Height >= 8) Doc.Crop = new(new Point(Math.Round(r.Left), Math.Round(r.Top)), new Point(Math.Round(r.Right), Math.Round(r.Bottom)));
            Touch();
            return;
        }
        if (Selected is not { } m) return;
        if (!_saved) { Remember(); _saved = true; }
        if (_grip == 8 || _grip == 9 && m.Kind == Tool.Count) m.Move(p - _last);
        else if (m.TwoEnds) { var i = _grip == 9 ? 1 : _grip; m.Points[i] = straight ? Snap(m.Points[1 - i], p) : p; }
        else if (_grip == 9 && m.Boxed) m.Points[1] = straight ? Square(m.Points[0], p) : p;
        else if (_grip == 9) { if (straight) { while (m.Points.Count > 1) m.Points.RemoveAt(1); m.Points.Add(Snap(m.Points[0], p)); } else if ((p - m.Points[^1]).Length * _zoom > 2) m.Points.Add(p); }
        else { var r = Veil.Stretch(m.Frame, _grip, p - _last, 6); (m.Points[0], m.Points[1]) = (r.TopLeft, r.BottomRight); }
        _last = p;
        Touch();
    }

    /// <summary>De 45 em 45 graus.</summary>
    static Point Snap(Point a, Point b)
    {
        var d = b - a;
        var angle = Math.Round(Math.Atan2(d.Y, d.X) / (Math.PI / 4)) * (Math.PI / 4);
        return a + new Vector(Math.Cos(angle), Math.Sin(angle)) * d.Length;
    }

    static Point Square(Point a, Point b)
    {
        var d = b - a;
        var s = Math.Max(Math.Abs(d.X), Math.Abs(d.Y));
        return a + new Vector(d.X < 0 ? -s : s, d.Y < 0 ? -s : s);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
        Release();
    }

    internal void Release()
    {
        if (_grip == 9 && _tool != Tool.Crop && Selected is { } m)
        {
            if (m.Empty) { Doc.Marks.Remove(m); _past.Pop(); Selected = null; Dirty = _past.Count > 0; }
            else if (m.Kind is Tool.Pen or Tool.Marker) Selected = null; // o proximo traco comeca limpo
        }
        _grip = -1;
        Touch();
        Changed?.Invoke();
    }
}
