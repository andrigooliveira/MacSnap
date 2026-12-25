using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MacSnap;

/// <summary>Desenha a foto congelada, a parte escura em volta da selecao, as alcas, a medida e a lupa. Recebe tudo em pixels.</summary>
sealed class Veil : FrameworkElement
{
    const int Cells = 15; // pixels de cada lado da lupa
    readonly BitmapSource _photo;
    static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    static readonly Brush Pill = Frozen(Color.FromArgb(0xD8, 0x1E, 0x1E, 0x20));

    public Rect Hole { get; set; } = Rect.Empty;
    public string Label { get; set; } = "";
    public bool Handles { get; set; }
    /// <summary>Pinta a selecao com a cor de destaque, para janela e tela inteira.</summary>
    public bool Tint { get; set; }
    public bool Aim { get; set; }
    public bool Copied { get; set; }
    public double Dim { get; set; }
    public double Ratio { get; set; } = 1;
    public Point? Mouse { get; set { if (field != value) Copied = false; field = value; } }

    public Veil(BitmapSource photo)
    {
        _photo = photo;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>As oito alcas: cima, meio e baixo, da esquerda para a direita.</summary>
    public static Point[] Spots(Rect r)
    {
        double x = r.Left + r.Width / 2, y = r.Top + r.Height / 2;
        return [r.TopLeft, new(x, r.Top), r.TopRight, new(r.Left, y), new(r.Right, y), r.BottomLeft, new(x, r.Bottom), r.BottomRight];
    }

    /// <summary>Puxa uma alca; passar do outro lado vira o retangulo.</summary>
    public static Rect Stretch(Rect r, int grip, Vector d, double least)
    {
        double l = r.Left, t = r.Top, right = r.Right, b = r.Bottom;
        if (grip is 0 or 3 or 5) l += d.X;
        if (grip is 2 or 4 or 7) right += d.X;
        if (grip is 0 or 1 or 2) t += d.Y;
        if (grip is 5 or 6 or 7) b += d.Y;
        if (Math.Abs(right - l) < least) { if (grip is 0 or 3 or 5) l = right - least; else right = l + least; }
        if (Math.Abs(b - t) < least) { if (grip is 0 or 1 or 2) t = b - least; else b = t + least; }
        return new Rect(new Point(l, t), new Point(right, b));
    }

    public string ColorAt(Point p)
    {
        var px = new byte[4];
        _photo.CopyPixels(new Int32Rect(Math.Clamp((int)p.X, 0, _photo.PixelWidth - 1), Math.Clamp((int)p.Y, 0, _photo.PixelHeight - 1), 1, 1), px, 4, 0);
        return $"#{px[2]:X2}{px[1]:X2}{px[0]:X2}";
    }

    FormattedText Words(string text, double size) => new(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, Brushes.White, Ratio) { MaxTextWidth = 420, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };

    protected override void OnRender(DrawingContext dc)
    {
        double w = _photo.PixelWidth / Ratio, h = _photo.PixelHeight / Ratio;
        var all = new Rect(0, 0, w, h);
        dc.DrawImage(_photo, all);
        var hole = Hole.IsEmpty ? Rect.Empty : new Rect(Hole.X / Ratio, Hole.Y / Ratio, Hole.Width / Ratio, Hole.Height / Ratio);
        var shade = Frozen(Color.FromArgb((byte)(255 * Dim), 0, 0, 0));
        if (hole.IsEmpty) dc.DrawRectangle(shade, null, all);
        else
        {
            dc.DrawGeometry(shade, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(hole)));
            var accent = ((SolidColorBrush)FindResource("Accent")).Color;
            var thin = 1 / Ratio;
            if (Tint) dc.DrawRectangle(Frozen(Color.FromArgb(0x3C, accent.R, accent.G, accent.B)), new Pen(Frozen(accent), 3), Rect.Inflate(hole, -1.5, -1.5) is { IsEmpty: false } inner ? inner : hole);
            else
            {
                dc.DrawRectangle(null, new Pen(Frozen(Color.FromArgb(0x70, 0, 0, 0)), thin), Rect.Inflate(hole, thin * 1.5, thin * 1.5));
                dc.DrawRectangle(null, new Pen(Brushes.White, thin), Rect.Inflate(hole, thin / 2, thin / 2));
            }
            if (Handles && !Tint) foreach (var p in Spots(hole)) dc.DrawEllipse(Brushes.White, new Pen(Frozen(Color.FromArgb(0x60, 0, 0, 0)), 0.75), p, 5, 5);
            if (Label != "")
            {
                var text = Words(Label, 12);
                var box = new Size(text.Width + 18, 24);
                // Embaixo da selecao; sem lugar, dentro dela. Em janela, no meio.
                var at = Tint ? new Point(hole.Left + (hole.Width - box.Width) / 2, hole.Top + (hole.Height - box.Height) / 2) : new Point(hole.Left + (hole.Width - box.Width) / 2, hole.Bottom + 12 + box.Height < h ? hole.Bottom + 10 : hole.Bottom - box.Height - 10);
                Chip(dc, text, new Rect(new(Math.Clamp(at.X, 4, Math.Max(4, w - box.Width - 4)), at.Y), box));
            }
        }
        if (Aim && Mouse is { } m) Lens(dc, m, w, h);
    }

    static void Chip(DrawingContext dc, FormattedText text, Rect box)
    {
        dc.DrawRoundedRectangle(Pill, null, box, box.Height / 2, box.Height / 2);
        dc.DrawText(text, new(box.Left + (box.Width - text.Width) / 2, box.Top + (box.Height - text.Height) / 2));
    }

    void Lens(DrawingContext dc, Point m, double w, double h)
    {
        const double size = 120, gap = 22;
        double x = m.X / Ratio, y = m.Y / Ratio;
        var at = new Point(x + gap + size > w ? x - gap - size : x + gap, y + gap + size + 34 > h ? y - gap - size - 34 : y + gap);
        var box = new Rect(at, new Size(size, size));
        var round = new EllipseGeometry(box);
        const double cell = size / Cells;
        dc.PushClip(round);
        dc.DrawRectangle(Brushes.Black, null, box);
        double px = Math.Floor(Math.Min(m.X, _photo.PixelWidth - 1)), py = Math.Floor(Math.Min(m.Y, _photo.PixelHeight - 1));
        var brush = new ImageBrush(_photo) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new(px - Cells / 2, py - Cells / 2, Cells, Cells), Stretch = System.Windows.Media.Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.NearestNeighbor);
        dc.DrawRectangle(brush, null, box);
        var line = new Pen(Frozen(Color.FromArgb(0x28, 0x80, 0x80, 0x80)), 0.5);
        for (var i = 1; i < Cells; i++)
        {
            dc.DrawLine(line, new(box.Left + i * cell, box.Top), new(box.Left + i * cell, box.Bottom));
            dc.DrawLine(line, new(box.Left, box.Top + i * cell), new(box.Right, box.Top + i * cell));
        }
        var middle = new Rect(box.Left + Cells / 2 * cell, box.Top + Cells / 2 * cell, cell, cell);
        dc.DrawRectangle(null, new Pen(Brushes.Black, 2.5), middle);
        dc.DrawRectangle(null, new Pen(Brushes.White, 1.25), middle);
        dc.Pop();
        dc.DrawEllipse(null, new Pen(Frozen(Color.FromArgb(0x80, 0, 0, 0)), 4), new(box.Left + size / 2, box.Top + size / 2), size / 2, size / 2);
        dc.DrawEllipse(null, new Pen(Brushes.White, 2), new(box.Left + size / 2, box.Top + size / 2), size / 2, size / 2);
        var color = ColorAt(m);
        var text = Words(Copied ? Tr("{0} copiado", color) : Hole.IsEmpty || Hole.Width < 3 ? $"{m.X:0}, {m.Y:0}  {color}" : color, 11.5);
        var width = text.Width + 32;
        var chip = new Rect(box.Left + (size - width) / 2, box.Bottom + 8, width, 24);
        dc.DrawRoundedRectangle(Pill, null, chip, 12, 12);
        dc.DrawEllipse(Frozen((Color)ColorConverter.ConvertFromString(color)), new Pen(Brushes.White, 1), new(chip.Left + 14, chip.Top + 12), 5, 5);
        dc.DrawText(text, new(chip.Left + 24, chip.Top + (24 - text.Height) / 2));
    }
}
