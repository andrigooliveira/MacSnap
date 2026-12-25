using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MacSnap;

/// <summary>A pergunta do Mac: icone em cima, texto no meio e os botoes empilhados.</summary>
sealed class Ask : Window
{
    int _answer;

    Ask(Window owner, string icon, string title, string note, string[] buttons)
    {
        Title = "MacSnap";
        Owner = owner;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _answer = buttons.Length - 1; // Esc vale o ultimo
        var head = Ui.Text(14, bold: true);
        (head.Text, head.TextWrapping, head.TextAlignment, head.Margin) = (title, TextWrapping.Wrap, TextAlignment.Center, new(0, 12, 0, 4));
        var words = Ui.Text(12, dim: true);
        (words.Text, words.TextWrapping, words.TextAlignment, words.Margin) = (note, TextWrapping.Wrap, TextAlignment.Center, new(0, 0, 0, 14));
        if (note == "") words.Visibility = Visibility.Collapsed;
        var body = new StackPanel { Width = 236, Children = { Glyphs.Show(icon, 52), head, words } };
        for (var i = 0; i < buttons.Length; i++)
        {
            var which = i;
            var b = new Button { Content = buttons[i], Margin = new(0, 6, 0, 0), IsDefault = i == 0, FontSize = 13 };
            b.SetResourceReference(StyleProperty, "BarButton");
            b.SetResourceReference(BackgroundProperty, i == 0 ? "Accent" : "CircleBrush");
            if (i == 0) b.Foreground = Brushes.White;
            AutomationProperties.SetName(b, buttons[i]);
            b.Click += (_, _) => { _answer = which; Close(); };
            body.Children.Add(b);
        }
        Ui.Surface(this, body, 18, 22);
        MouseLeftButtonDown += (_, _) => DragMove();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    /// <summary>Espera a resposta e diz qual botao foi, a partir de zero.</summary>
    public static int Show(Window owner, string icon, string title, string note, params string[] buttons)
    {
        var w = new Ask(owner, icon, title, note, buttons);
        w.ShowDialog();
        return w._answer;
    }
}
