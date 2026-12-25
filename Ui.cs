using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace MacSnap;

static class Ui
{
    public static readonly Thickness Halo = new(28, 22, 28, 34); // espaco da sombra

    /// <summary>Janela sem moldura, com sombra e cantos do MacBar. A sombra fica em uma camada separada para nao borrar o texto.</summary>
    public static (Border Back, GlassPane Glass, Border Frame) Surface(Window w, FrameworkElement content, double padding, double corner = 18, bool live = true)
    {
        w.WindowStyle = WindowStyle.None;
        w.ResizeMode = ResizeMode.NoResize;
        w.AllowsTransparency = true;
        w.Background = Brushes.Transparent;
        w.FontFamily = new("Segoe UI Variable Text");
        w.FontSize = 13;
        w.SizeToContent = SizeToContent.WidthAndHeight;
        w.UseLayoutRounding = true;
        w.SetResourceReference(Control.ForegroundProperty, "Fg");
        var back = new Border { CornerRadius = new(corner), Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 6, Direction = 270, Opacity = 0.4 } };
        back.SetResourceReference(Border.BackgroundProperty, "FlyoutBrush");
        var frame = new Border { CornerRadius = new(corner), BorderThickness = new(1), Padding = new(padding), Child = content };
        frame.SetResourceReference(Border.BorderBrushProperty, "PanelRim");
        var glass = new GlassPane { Corner = corner };
        // Dois andares: quem aumenta o de fora nao corta a sombra, que mora na margem do de dentro.
        w.Content = new Grid { Children = { new Grid { Margin = Halo, Children = { back, frame } } } };
        if (live) ((Grid)frame.Parent).Children.Insert(1, glass); // o vidro ao vivo custa: a gravacao fica sem ele
        return (back, glass, frame);
    }

    public static TextBlock Text(double size = 13, bool dim = false, bool bold = false)
    {
        var t = new TextBlock { FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis };
        if (bold) t.FontWeight = FontWeights.SemiBold;
        t.SetResourceReference(TextBlock.ForegroundProperty, dim ? "PaneDim" : "Fg");
        return t;
    }

    /// <summary>Um grupo de botoes sobre um cartao, como na Central de Controle do Mac.</summary>
    public static Border Group(UIElement content, double corner = 12, double padding = 3)
    {
        var b = new Border { CornerRadius = new(corner), Padding = new(padding), BorderThickness = new(1), Child = content };
        b.SetResourceReference(Border.BackgroundProperty, "CardBrush");
        b.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        return b;
    }

    /// <summary>A capsula do MacBar ou, com round, o botao redondo de um simbolo.</summary>
    public static Button Button(object content, string name, Action click, bool round = false)
    {
        var b = new Button { Content = content };
        b.SetResourceReference(FrameworkElement.StyleProperty, round ? "RoundButton" : "PlainButton");
        if (round) { b.Width = b.Height = 28; b.FontSize = 11; b.ToolTip = name; }
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }
}
