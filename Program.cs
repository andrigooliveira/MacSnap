using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace MacSnap;

public static class Program
{
    /// <summary>"--depois-de numero": espera esse processo sair (atualizacao). "--teste pasta passos": guarda tudo na pasta dada, segue os passos e sai.</summary>
    [STAThread]
    public static void Main(string[] args)
    {
        // Antes de carregar o resto, para a barra abrir logo.
        if (args.Contains(Snip.Argument) && Snip.Tell(args.Contains("--teste"))) return;
        Open(args);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void Open(string[] args)
    {
        string? After(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
        if (int.TryParse(After("--depois-de"), out var old))
            try { using var p = Process.GetProcessById(old); p.WaitForExit(15000); }
            catch (ArgumentException) { } // ja saiu
        var test = After("--teste") is { } dir ? Path.GetFullPath(dir) : null;
        EventWaitHandle Claim(out bool mine) => new(false, EventResetMode.AutoReset, "MacSnap.Abrir" + (test is null ? "" : ".Teste"), out mine);
        var claim = Claim(out var first);
        // O Windows da o processo antigo como encerrado um pouco antes de soltar o que ele usava. Sem esperar, os dois sairiam.
        for (var i = 0; !first && old > 0 && i < 100; i++)
        {
            claim.Dispose();
            Thread.Sleep(100);
            claim = Claim(out first);
        }
        using var wake = claim;
        if (!first) { wake.Set(); return; } // ja esta aberto: so mostra a tela inicial

        Lean.Start();
        var home = test ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".macsnap");
        Settings.Load(home);
        Lang.Folder = home;
        Lang.Start();
        Lang.Everywhere();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Theme.Start(app);
        if (test is not null) { Pasteboard.Off = true; Gallery.DefaultFolder = Path.Combine(test, "capturas"); }
        var capturer = new Capturer(new Gallery(home));

        // Do menu ou da tela inicial: espera os dois sumirem antes de congelar a tela.
        async void Later(Mode mode) { await Task.Delay(180); capturer.Run(mode); }
        SettingsWindow? settings = null;
        void Adjust() => AdjustAt(-1);
        void AdjustAt(int tab)
        {
            if (settings is null)
            {
                settings = new SettingsWindow(capturer);
                settings.Closed += (_, _) => { settings = null; Lean.Soon(); };
                settings.Show();
            }
            if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal;
            if (tab >= 0) settings.Tabs.SelectedIndex = tab;
            settings.Activate();
        }
        SettingsWindow.Open = AdjustAt;
        HomeWindow? front = null;
        var left = 0L;
        void Home()
        {
            // Clicar no icone com a tela aberta ja a fechou, ao tirar o foco dela: nao abre de novo.
            if (front is null && Environment.TickCount64 - left < 300) return;
            if (front is null)
            {
                front = new HomeWindow(capturer, Later, Adjust);
                front.Closed += (_, _) => (front, left) = (null, Environment.TickCount64);
                front.Show();
            }
            front.Activate();
        }
        // Sair no meio de uma gravacao a encerra direito, em vez de perder o video.
        async void Quit()
        {
            capturer.Recorder?.Finish();
            for (var i = 0; i < 100 && capturer.Recorder is not null; i++) await Task.Delay(100);
            foreach (var s in capturer.Gallery.All) await s.Ready;
            app.Shutdown();
        }
        using var tray = new Tray(capturer, Home, Later, Adjust, Quit);
        using var snip = Snip.Listen(test is not null, () => app.Dispatcher.BeginInvoke(() => capturer.Run(Mode.Bar)));
        if (test is not null && args.Contains("--passos"))
        {
            app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, async () =>
            {
                try { await Snapshots.Run(test, args[(Array.IndexOf(args, "--passos") + 1)..], capturer, () => { Adjust(); return settings!; }, () => { Home(); return front!; }, tray); }
                catch (Exception e) { File.AppendAllText(Path.Combine(test, "passos.txt"), "ERRO " + e + "\n"); }
                app.Shutdown();
            });
            app.Run();
            return;
        }
        Hotkeys.Start(capturer.Run);
        if (args.Contains(Snip.Argument)) app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => capturer.Run(Mode.Bar));
        ThreadPool.RegisterWaitForSingleObject(wake, (_, _) => app.Dispatcher.BeginInvoke(Home), null, -1, false);
        // O instalador fecha o app por aqui.
        using var leave = new EventWaitHandle(false, EventResetMode.AutoReset, "MacSnap.Sair" + (test is null ? "" : ".Teste"));
        ThreadPool.RegisterWaitForSingleObject(leave, (_, _) => app.Dispatcher.BeginInvoke(Quit), null, -1, true);
        Updater.Start(test is null ? [] : ["--teste", test], () => !capturer.Busy && !Card.AnyOpen && !app.Windows.OfType<Window>().Any(w => w.IsVisible), test is null ? null : Environment.GetEnvironmentVariable("MACSNAP_ATUALIZAR_DE"));
        if (args.Contains("--ajustes")) app.Dispatcher.BeginInvoke(Adjust); // reabriu para trocar de idioma
        else if (!args.Contains(Snip.Argument) && !Settings.Current.Welcomed && test is null) { Settings.Current.Welcomed = true; app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, Home); }
        Warm(app);
        app.Run();
        Settings.Current.Flush();
    }

    /// <summary>Prepara em silencio o que a primeira captura usaria, para ela abrir tao rapido quanto as outras.</summary>
    static void Warm(Application app) => app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
    {
        Screens.Grab(new RECT { Right = 8, Bottom = 8 });
        Screens.Windows();
        foreach (var g in new[] { "ToolToggle", "ToolButton", "BarButton", "CardDot", "CardPill" }) app.TryFindResource(g);
        Lean.Soon();
    });
}
