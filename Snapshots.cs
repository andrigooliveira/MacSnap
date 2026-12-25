using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MacSnap;

/// <summary>So no modo de teste: segue passos escritos na linha de comando e fotografa as janelas. Ex.: "arrastar:100,100,500,400".</summary>
static class Snapshots
{
    public static async Task Run(string folder, string[] steps, Capturer c, Func<SettingsWindow> settings, Func<HomeWindow> home, Tray tray)
    {
        var app = Application.Current;
        void Log(string text) => File.AppendAllText(Path.Combine(folder, "passos.txt"), text + "\n");
        Editor Edit() => app.Windows.OfType<Editor>().Last();
        foreach (var step in steps)
        {
            var cut = step.Split(':', 2);
            var rest = cut.Length > 1 ? cut[1] : "";
            double[] n = [.. rest.Split(',').Select(v => double.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0)];
            var clock = Stopwatch.StartNew();
            var main = c.Session?.Veils.FirstOrDefault(v => v.Screen.Bounds is { Left: 0, Top: 0 });
            switch (cut[0])
            {
                case "mudar": var p = typeof(Settings).GetProperty(rest.Split('=')[0])!; p.SetValue(Settings.Current, System.ComponentModel.TypeDescriptor.GetConverter(p.PropertyType).ConvertFromInvariantString(rest.Split('=')[1])); break;
                case "modo":
                    c.Run(Enum.Parse<Mode>(rest));
                    await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                    Log($"{step} abriu em {clock.ElapsedMilliseconds} ms");
                    break;
                // Sem o veu, para nao cobrir a tela de quem esta usando o computador. "direto:RecordArea,l,t,r,b" ou "janela:parte do titulo".
                case "direto":
                {
                    var r = new RECT { Left = (int)n[1], Top = (int)n[2], Right = (int)n[3], Bottom = (int)n[4] };
                    var s = Screens.All().First(x => x.Bounds.Has(r.Left, r.Top));
                    c.Run(new Choice(Enum.Parse<Pick>(rest.Split(',')[0]), s, r, null, Screens.Grab(s.Bounds)));
                    break;
                }
                case "janela":
                {
                    if (Screens.Windows().FirstOrDefault(x => x.Title.Contains(rest, StringComparison.OrdinalIgnoreCase)) is not { } w) { Log("sem janela " + rest); break; }
                    var s = Screens.All().First(x => x.Bounds.Has((w.Bounds.Left + w.Bounds.Right) / 2, (w.Bounds.Top + w.Bounds.Bottom) / 2));
                    c.Run(new Choice(Pick.Window, s, w.Bounds, w, Screens.Grab(s.Bounds)));
                    break;
                }
                // Uma pagina de mentira, com cabecalho fixo, para provar a rolagem: "pagina:x,y,largura,altura".
                case "pagina":
                {
                    var rows = new System.Windows.Controls.StackPanel();
                    for (var i = 1; i <= 90; i++) rows.Children.Add(new System.Windows.Controls.TextBlock { Text = $"Linha {i}: {string.Concat(Enumerable.Repeat("captura ", 1 + i * 7 % 5))}", FontSize = 15, Margin = new(16, 6, 16, 6), Foreground = i % 3 == 0 ? Brushes.SteelBlue : Brushes.Black });
                    var head = new System.Windows.Controls.TextBlock { Text = "Cabecalho fixo", FontSize = 18, Padding = new(16, 10, 0, 10), Background = Brushes.Gold };
                    System.Windows.Controls.DockPanel.SetDock(head, System.Windows.Controls.Dock.Top);
                    var w = new Window { Title = "Pagina", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false, Topmost = true, Background = Brushes.White, Content = new System.Windows.Controls.DockPanel { Children = { head, new System.Windows.Controls.ScrollViewer { Content = rows } } } };
                    w.SourceInitialized += (_, _) => Native.SetWindowPos(new System.Windows.Interop.WindowInteropHelper(w).Handle, -1, (int)n[0], (int)n[1], (int)n[2], (int)n[3], Native.SWP_NOACTIVATE);
                    w.Loaded += (_, _) => Native.SetWindowPos(new System.Windows.Interop.WindowInteropHelper(w).Handle, -1, (int)n[0], (int)n[1], (int)n[2], (int)n[3], Native.SWP_NOACTIVATE);
                    w.Show();
                    break;
                }
                case "fechar": app.Windows.OfType<Window>().FirstOrDefault(w => w.Title == rest)?.Close(); break;
                case "telas": foreach (var s in Screens.All()) Log($"{s.Bounds.Left},{s.Bounds.Top} {s.Bounds.Width}x{s.Bounds.Height} escala {s.Scale}"); break;
                case "arrastar": main!.Press(new(n[0], n[1])); main.Drag(new((n[0] + n[2]) / 2, n[3])); main.Drag(new(n[2], n[3])); if (n.Length < 5) main.Release(); break;
                case "soltar": main!.Release(); break;
                case "mouse": main!.Drag(new(n[0], n[1])); break;
                case "clicar": main!.Press(new(n[0], n[1])); break;
                case "usar": c.Session!.Use(Enum.Parse<Pick>(rest)); break;
                case "confirmar": c.Session!.Confirm(main!); break;
                case "cancelar": c.Session?.Finish(null); break;
                case "esperar": await Task.Delay((int)n[0]); break;
                case "pausar": c.Recorder?.Pause(); break;
                case "parar": c.Recorder?.Finish(); for (var i = 0; i < 200 && c.Recorder is not null; i++) await Task.Delay(50); break;
                case "terminar": for (var i = 0; i < 1200 && c.Busy; i++) await Task.Delay(50); break;
                case "editar": c.Edit(c.Gallery.All[0]); break;
                case "abrir": c.Edit(new Shot { Path = rest, Saved = true, Scale = 1 }); break;
                case "ferramenta": Edit().Use(Enum.Parse<Tool>(rest)); break;
                case "tracar": { var b = Edit().Board; b.Press(b.View(new(n[0], n[1]))); b.Drag(b.View(new((n[0] + n[2]) / 2, (n[1] + n[3]) / 2))); b.Drag(b.View(new(n[2], n[3]))); b.Release(); break; }
                case "escrever": { var b = Edit().Board; b.Typed(new Mark { Kind = Tool.Text, Points = [new(n[0], n[1])], Color = b.Ink, Size = b.InkSize, Text = "" }, rest.Split(',', 3)[2], true); break; }
                case "cor": Edit().Board.Restyle((Color)ColorConverter.ConvertFromString(rest)); break;
                case "cobrir": Edit().Board.Restyle(cover: Enum.Parse<Cover>(rest)); break;
                case "desfazer": Edit().Board.Undo(); break;
                case "refazer": Edit().Board.Redo(); break;
                case "exportar": Gallery.Encode(Edit().Board.Render(), Path.Combine(folder, rest + ".png")); break;
                case "ler": Log("texto: " + await Reader.Read(Gallery.Open(rest)!)); break;
                // Uma imagem do disco entra como se fosse uma captura, para fotos sem nada da tela.
                case "exemplo": c.Deliver(Gallery.Open(rest)!, Screens.UnderMouse()); break;
                case "fixar": Pin.Show(c, c.Gallery.All[0]); break;
                case "miniatura": Log($"miniatura na tela: {Card.AnyOpen}, tempo {Settings.Current.Seconds} s"); break;
                case "acoes": Card.Latest!.ShowActions(); break;
                case "ajustes": settings().Tabs.SelectedIndex = (int)n[0]; break;
                case "inicio": home(); break;
                // Deixa as janelas aparecerem em "tela:", com o vidro de verdade.
                case "mostrar": foreach (Window w in app.Windows) Screens.ShowInCapture(w); await Task.Delay(300); break;
                // Fotografa so o lugar da janela na tela.
                case "retrato": { var w = app.Windows.OfType<Window>().First(x => x.IsVisible && x.GetType().Name == rest); Native.GetWindowRect(new System.Windows.Interop.WindowInteropHelper(w).Handle, out var r); Gallery.Encode(Screens.Grab(r), Path.Combine(folder, rest + ".png")); break; }
                // Outro processo pede a barra, como o Windows faz no Win+Shift+S.
                case "recorte":
                    using (Process.Start(Environment.ProcessPath!, ["--teste", folder, Snip.Argument])) { }
                    while (c.Session is null && clock.ElapsedMilliseconds < 5000) await Task.Delay(10);
                    Log($"recorte: barra {c.Session?.Bar} em {clock.ElapsedMilliseconds} ms"); await Task.Delay(300);
                    Log($"com o teclado: {c.Session?.Veils.Any(v => v.IsActive)}"); break;
                case "salvar": Edit().SaveAndClose(); await Task.Delay(300); Log($"editores abertos: {app.Windows.OfType<Editor>().Count()}"); break;
                case "estado": Log($"escolhendo {c.Session is not null}, capturas {c.Gallery.All.Count}, area {main?.HasArea}"); break;
                case "aumentar": Edit().WindowState = WindowState.Maximized; await Task.Delay(400); break;
                case "perguntar": _ = app.Dispatcher.BeginInvoke(() => Ask.Show(Edit(), "picture", Tr("Quer salvar o que você mudou?"), "Captura.png", Tr("Salvar"), Tr("Não salvar"), Tr("Cancelar"))); await Task.Delay(400); break;
                case "opcoes": c.Session!.Veils.First(v => v.Bar is not null).Bar!.ShowOptions(); break;
                case "menu": tray.Menu.IsOpen = true; break;
                case "memoria": { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); using var me = Process.GetCurrentProcess(); Log($"memoria {me.PrivateMemorySize64 >> 20} MB privada, {me.WorkingSet64 >> 20} MB em uso"); break; }
                // Uma janela nossa, desenhada pelo WPF: sem copiar a tela.
                case "foto":
                    await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    var (what, name) = (rest.Split(',')[0], rest.Split(',')[1]);
                    FrameworkElement? e = what switch { "veu" => main, "barra" => c.Session!.Veils.First(v => v.Bar is not null).Bar, "cartao" => Card.Latest, "aviso" => Toast.Open, "ajustes" => settings(), "menu" => tray.Menu, "opcoes" => c.Session!.Veils.First(v => v.Bar is not null).Bar!.Menu, "pergunta" => app.Windows.OfType<Ask>().FirstOrDefault(), "inicio" => app.Windows.OfType<HomeWindow>().Last(), "editor" => Edit(), "fixado" => app.Windows.OfType<Pin>().Last(), "faixa" => app.Windows.OfType<Strip>().Last(), _ => null };
                    if (e is null) { Log("sem " + what); break; }
                    var zoom = n.Length > 2 && n[2] > 0 ? n[2] : 1; // "foto:inicio,nome,2" sai no dobro do tamanho
                    var image = new RenderTargetBitmap((int)(e.ActualWidth * zoom), (int)(e.ActualHeight * zoom), 96 * zoom, 96 * zoom, PixelFormats.Pbgra32);
                    // Pelo pincel, sai certo mesmo o que esta deslocado dentro da janela, como a barra.
                    var paint = new DrawingVisual();
                    using (var dc = paint.RenderOpen()) dc.DrawRectangle(new VisualBrush(e) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect((Point)VisualTreeHelper.GetOffset(e), new Size(e.ActualWidth, e.ActualHeight)) }, null, new Rect(0, 0, e.ActualWidth, e.ActualHeight));
                    image.Render(e is Window ? e : paint);
                    Gallery.Encode(image, Path.Combine(folder, name + ".png"));
                    break;
                // Como a pessoa ve, com o vidro e tudo.
                case "tela": Gallery.Encode(Screens.Grab(new RECT { Left = (int)n[0], Top = (int)n[1], Right = (int)n[2], Bottom = (int)n[3] }), Path.Combine(folder, rest.Split(',')[4] + ".png")); break;
                default: Log("passo desconhecido: " + step); break;
            }
        }
        if (c.Failed is { } f) Log("FALHOU " + f);
        foreach (var s in c.Gallery.All) await s.Ready;
        Log("fim");
    }
}
