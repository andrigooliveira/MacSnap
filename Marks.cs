using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace MacSnap;

public enum Tool { Pointer, Arrow, Line, Box, Oval, Pen, Marker, Text, Count, Blur, Crop, Scene }
public enum Cover { Pixels, Blur, Solid }

/// <summary>Uma anotacao. Os pontos estao em pixels da imagem original, e ela continua editavel ate salvar.</summary>
public sealed class Mark
{
    public Tool Kind { get; init; }
    public List<Point> Points { get; init; } = [];
    public Color Color { get; set; }
    /// <summary>De 1 a 20, como no controle; Unit leva para pixels.</summary>
    public double Size { get; set; }
    public double Unit { get; init; } = 1;
    public string Text { get; set; } = "";
    public int Number { get; set; }
    public Cover Cover { get; set; }

    static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public Mark Clone() => new() { Kind = Kind, Points = [.. Points], Color = Color, Size = Size, Unit = Unit, Text = Text, Number = Number, Cover = Cover };

    public double Stroke => Size * Unit;
    public double FontSize => (9 + Size * 3.2) * Unit;
    double Radius => (8 + Size * 1.7) * Unit;
    public bool TwoEnds => Kind is Tool.Arrow or Tool.Line;
    public bool Boxed => Kind is Tool.Box or Tool.Oval or Tool.Blur;
    public Rect Frame => new(Points[0], Points[^1]);
    /// <summary>Um toque sem arrastar nao deixa nada.</summary>
    public bool Empty => Kind switch { Tool.Text => Text.Trim() == "", Tool.Count => false, Tool.Pen or Tool.Marker => Points.Count < 2, _ => (Points[^1] - Points[0]).Length < 4 };

    FormattedText Words(Brush brush) => new(Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, FontSize, brush, 1);

    public Rect Bounds
    {
        get
        {
            if (Kind == Tool.Text) { var t = Words(Brushes.Black); return new(Points[0], new Size(Math.Max(8, t.WidthIncludingTrailingWhitespace), Math.Max(8, t.Height))); }
            if (Kind == Tool.Count) return new(Points[0].X - Radius, Points[0].Y - Radius, Radius * 2, Radius * 2);
            var r = new Rect(Points[0], Points[0]);
            foreach (var p in Points) r.Union(p);
            return r;
        }
    }

    public void Move(Vector d) { for (var i = 0; i < Points.Count; i++) Points[i] += d; }

    /// <summary>O ponto esta no traco. loose aceita tambem o lado de dentro.</summary>
    public bool Hit(Point p, double slack, bool loose)
    {
        slack += Stroke / 2;
        if (Kind is Tool.Text or Tool.Count or Tool.Blur) return Rect.Inflate(Bounds, 4, 4).Contains(p);
        if (Boxed)
        {
            var r = Frame;
            return Rect.Inflate(r, slack, slack).Contains(p) && (loose || !(r.Width > slack * 2 && r.Height > slack * 2 && Rect.Inflate(r, -slack, -slack).Contains(p)));
        }
        for (var i = 1; i < Points.Count; i++) if (Far(p, Points[i - 1], Points[i]) <= slack * (Kind == Tool.Marker ? 3 : 1)) return true;
        return false;
    }

    static double Far(Point p, Point a, Point b)
    {
        var d = b - a;
        var t = d.LengthSquared == 0 ? 0 : Math.Clamp((p - a) * d / d.LengthSquared, 0, 1);
        return (p - (a + d * t)).Length;
    }

    public void Draw(DrawingContext dc, Covers covers)
    {
        var brush = new SolidColorBrush(Color);
        var pen = new Pen(brush, Stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        // Um contorno leve da cor oposta: a marca aparece em qualquer fundo.
        var light = Color.R * 0.3 + Color.G * 0.59 + Color.B * 0.11 > 150;
        var edge = new SolidColorBrush(light ? System.Windows.Media.Color.FromArgb(0x66, 0, 0, 0) : System.Windows.Media.Color.FromArgb(0xCC, 255, 255, 255));
        switch (Kind)
        {
            case Tool.Line: dc.DrawLine(pen, Points[0], Points[1]); break;
            case Tool.Arrow: dc.DrawGeometry(brush, new Pen(edge, 1.2 * Unit) { LineJoin = PenLineJoin.Round }, Pointed(Points[0], Points[1], Stroke)); break;
            case Tool.Box: dc.DrawRoundedRectangle(null, pen, Frame, 3 * Unit, 3 * Unit); break;
            case Tool.Oval: var f = Frame; dc.DrawEllipse(null, pen, new(f.X + f.Width / 2, f.Y + f.Height / 2), f.Width / 2, f.Height / 2); break;
            case Tool.Pen: dc.DrawGeometry(null, pen, Smooth()); break;
            case Tool.Marker:
                dc.PushOpacity(0.42);
                dc.DrawGeometry(null, new Pen(brush, Stroke * 3 + 6 * Unit) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square }, Smooth());
                dc.Pop();
                break;
            case Tool.Text:
                var words = Words(brush);
                dc.DrawGeometry(null, new Pen(edge, Math.Max(2, FontSize / 9)) { LineJoin = PenLineJoin.Round }, words.BuildGeometry(Points[0]));
                dc.DrawText(words, Points[0]);
                break;
            case Tool.Count:
                dc.DrawEllipse(brush, new Pen(edge, 1.6 * Unit), Points[0], Radius, Radius);
                var n = new FormattedText(Number.ToString(), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, Radius * 1.15, light ? Brushes.Black : Brushes.White, 1);
                dc.DrawText(n, new(Points[0].X - n.Width / 2, Points[0].Y - n.Height / 2));
                break;
            case Tool.Blur:
                if (Cover == Cover.Solid) { dc.DrawRectangle(brush, null, Frame); break; }
                dc.PushClip(new RectangleGeometry(Frame));
                dc.DrawImage(covers.Get(Cover), covers.All);
                dc.Pop();
                break;
        }
    }

    /// <summary>A seta cresce da ponta fina ate a cabeca.</summary>
    static Geometry Pointed(Point a, Point b, double stroke)
    {
        var d = b - a;
        var length = d.Length;
        if (length < 1) return Geometry.Empty;
        d /= length;
        var n = new Vector(-d.Y, d.X);
        var head = Math.Min(length * 0.6, stroke * 3.4 + 6);
        var (half, wing) = (Math.Min(stroke * 0.62, head * 0.3), head * 0.56);
        var neck = b - d * head * 0.82;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(a + n * half * 0.35, true, true);
            c.PolyLineTo([neck + n * half, b - d * head + n * wing, b, b - d * head - n * wing, neck - n * half, a - n * half * 0.35], true, true);
        }
        g.Freeze();
        return g;
    }

    Geometry Smooth()
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(Points[0], false, false);
            for (var i = 1; i < Points.Count - 1; i++) c.QuadraticBezierTo(Points[i], Points[i] + (Points[i + 1] - Points[i]) / 2, true, true);
            c.LineTo(Points[^1], true, true);
        }
        g.Freeze();
        return g;
    }
}

/// <summary>A imagem inteira desfocada ou em blocos, feita so quando alguem usa.</summary>
public sealed class Covers(BitmapSource image, double unit)
{
    readonly Dictionary<Cover, BitmapSource> _made = [];
    public Rect All { get; } = new(0, 0, image.PixelWidth, image.PixelHeight);

    public BitmapSource Get(Cover kind)
    {
        if (_made.TryGetValue(kind, out var done)) return done;
        int w = image.PixelWidth, h = image.PixelHeight, block = Math.Max(6, (int)Math.Round(11 * unit));
        var raw = new byte[w * h * 4];
        image.CopyPixels(raw, w * 4, 0);
        // O desfoque tambem passa pelos blocos: so desfocar deixaria o texto recuperavel.
        Blocks(raw, w, h, block);
        if (kind == Cover.Blur) { var spare = new byte[raw.Length]; GlassBlur.Run(raw, spare, w, h, block * 1.1); }
        var made = BitmapSource.Create(w, h, 96, 96, kind == Cover.Blur ? PixelFormats.Bgr32 : image.Format, null, raw, w * 4);
        made.Freeze();
        return _made[kind] = made;
    }

    static void Blocks(byte[] p, int w, int h, int size) => Parallel.For(0, (h + size - 1) / size, row =>
    {
        var top = row * size;
        var bottom = Math.Min(h, top + size);
        for (var left = 0; left < w; left += size)
        {
            var right = Math.Min(w, left + size);
            int b = 0, g = 0, r = 0, a = 0, n = (bottom - top) * (right - left);
            for (var y = top; y < bottom; y++) for (int i = (y * w + left) * 4, x = left; x < right; x++, i += 4) { b += p[i]; g += p[i + 1]; r += p[i + 2]; a += p[i + 3]; }
            var color = (uint)(b / n | g / n << 8 | r / n << 16 | a / n << 24);
            for (var y = top; y < bottom; y++) MemoryMarshal.Cast<byte, uint>(p.AsSpan((y * w + left) * 4, (right - left) * 4)).Fill(color);
        }
    });
}

/// <summary>O fundo bonito em volta da captura.</summary>
public sealed record Scene(int Style, double Pad, double Corner)
{
    public static readonly (string From, string To)[] Styles =
    [
        ("#3FB2FF", "#0A5CFF"), ("#8E7BFF", "#E15BD6"), ("#FF9A5C", "#FF4D7E"), ("#34D9A8", "#1283B8"),
        ("#FFD36B", "#FF7A45"), ("#3A3F58", "#12131C"), ("#F4F6FA", "#D5DBE6"), ("#FFFFFF", "#FFFFFF")
    ];

    public static Brush BrushOf(int style)
    {
        var (from, to) = Styles[Math.Clamp(style, 0, Styles.Length - 1)];
        var b = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(from), (Color)ColorConverter.ConvertFromString(to), new Point(0, 0), new Point(1, 1));
        b.Freeze();
        return b;
    }

    public string Save() => string.Create(CultureInfo.InvariantCulture, $"{Style};{Pad};{Corner}");
    public static Scene Parse(string text) =>
        text.Split(';') is [var a, var b, var c] && int.TryParse(a, out var style) && double.TryParse(b, CultureInfo.InvariantCulture, out var pad) && double.TryParse(c, CultureInfo.InvariantCulture, out var corner)
            ? new(Math.Clamp(style, 0, Styles.Length - 1), Math.Clamp(pad, 8, 200), Math.Clamp(corner, 0, 40)) : new(0, 56, 12);
}

/// <summary>Tudo o que o editor pode desfazer.</summary>
public sealed class Doc
{
    public List<Mark> Marks { get; init; } = [];
    public Rect Crop { get; set; }
    public Scene? Scene { get; set; }

    public Doc Clone() => new() { Marks = Marks.ConvertAll(m => m.Clone()), Crop = Crop, Scene = Scene };

    public double Pad(double unit) => Scene is null ? 0 : Math.Round(Scene.Pad * unit);

    /// <summary>A imagem final como desenho, com o canto em 0,0. marks recebe as anotacoes, para mudar sem refazer o resto.</summary>
    public (ContainerVisual All, DrawingVisual Marks, Size Size) Compose(BitmapSource image, double unit, bool whole)
    {
        var crop = whole ? new Rect(0, 0, image.PixelWidth, image.PixelHeight) : Crop;
        var scene = whole ? null : Scene;
        var pad = whole ? 0 : Pad(unit);
        var size = new Size(crop.Width + pad * 2, crop.Height + pad * 2);
        var at = new Rect(pad, pad, crop.Width, crop.Height);
        var corner = (scene?.Corner ?? 0) * unit;
        var all = new ContainerVisual();
        if (scene is not null)
        {
            var back = new DrawingVisual();
            using (var dc = back.RenderOpen()) dc.DrawRectangle(Scene.BrushOf(scene.Style), null, new Rect(size));
            all.Children.Add(back);
            if (image.Format == PixelFormats.Bgr32) // uma janela ja traz a propria sombra
            {
                var shade = new DrawingVisual { Effect = new DropShadowEffect { BlurRadius = 34 * unit, ShadowDepth = 10 * unit, Direction = 270, Opacity = 0.45 } };
                using (var dc = shade.RenderOpen()) dc.DrawRoundedRectangle(Brushes.Black, null, Rect.Inflate(at, -1, -1), corner, corner);
                all.Children.Add(shade);
            }
        }
        var frame = new ContainerVisual { Clip = new RectangleGeometry(at, corner, corner) };
        var inner = new ContainerVisual { Transform = new TranslateTransform(pad - crop.X, pad - crop.Y) };
        var photo = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(photo, BitmapScalingMode.HighQuality);
        using (var dc = photo.RenderOpen()) dc.DrawImage(image, new(0, 0, image.PixelWidth, image.PixelHeight));
        var marks = new DrawingVisual();
        inner.Children.Add(photo);
        inner.Children.Add(marks);
        frame.Children.Add(inner);
        all.Children.Add(frame);
        return (all, marks, size);
    }

    public void DrawMarks(DrawingVisual on, Covers covers, Mark? except = null)
    {
        using var dc = on.RenderOpen();
        foreach (var m in Marks.Where(m => m != except && m.Kind == Tool.Blur).Concat(Marks.Where(m => m != except && m.Kind != Tool.Blur))) m.Draw(dc, covers);
    }

    public BitmapSource Render(BitmapSource image, double unit, Covers covers)
    {
        if (Marks.Count == 0 && Scene is null) return Capturer.Crop(image, new((int)Crop.X, (int)Crop.Y, (int)Crop.Width, (int)Crop.Height));
        var (all, marks, size) = Compose(image, unit, false);
        DrawMarks(marks, covers);
        var to = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        to.Render(all);
        // Sem partes transparentes, volta ao formato comum, que tambem serve para JPG.
        BitmapSource done = Scene is not null || image.Format == PixelFormats.Bgr32 ? new FormatConvertedBitmap(to, PixelFormats.Bgr32, null, 0) : to;
        done.Freeze();
        return done;
    }
}
