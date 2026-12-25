using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MacSnap;

/// <summary>Os icones coloridos nas telas feitas em codigo, com o nome que cada botao usa.</summary>
static class Glyphs
{
    static readonly Dictionary<string, string> Same = new() { ["window"] = "shotwindow", ["screen"] = "desktop", ["bar"] = "tray", ["repeat"] = "restart", ["pointer"] = "cursor" };

    public static FrameworkElement Show(string name, double size = 20) => new Image
    {
        Source = Icons.Get(Same.GetValueOrDefault(name, name)), Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    /// <summary>O triangulo branco por cima da miniatura de um video.</summary>
    public static Path Play(double size) => new()
    {
        Data = Geometry.Parse("M8,5.5L18.5,12L8,18.5Z"), Fill = Brushes.White, Stroke = Brushes.White, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round, Width = 24, Height = 24,
        LayoutTransform = new ScaleTransform(size / 24, size / 24), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
}
