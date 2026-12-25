using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using Microsoft.Win32;

namespace MacSnap;

public partial class SettingsWindow : Window
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    /// <summary>As abas que outras telas abrem direto.</summary>
    public const int Capture = 1, Keys = 5;
    /// <summary>Abre os Ajustes na aba pedida, ou onde estavam.</summary>
    public static Action<int> Open { get; set; } = _ => { };
    readonly Capturer _capturer;

    internal SettingsWindow(Capturer capturer)
    {
        _capturer = capturer;
        InitializeComponent();
        Lang.Apply(this);
        ShowLanguage();
        DataContext = Settings.Current;
        MaxHeight = SystemParameters.WorkArea.Height;
        ShowUpdate();
        ShowFolder();
        ShowGlass();
        if (!GlassPane.Supported)
        {
            BackdropBox.IsEnabled = false;
            GlassNote.Text = Tr("Vidro e Liquid Glass precisam do Windows 11.");
        }
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey)) StartupBox.IsChecked = run?.GetValue("MacSnap") is not null;
        SourceInitialized += (_, _) => PaintTitleBar();
        Theme.Changed += PaintTitleBar;
        Settings.Changed += Preview;
        Closed += (_, _) => { Theme.Changed -= PaintTitleBar; Settings.Changed -= Preview; Settings.Current.Flush(); };
    }

    /// <summary>Quem mexe na miniatura ve a miniatura.</summary>
    void Preview(string name)
    {
        if (name == nameof(Settings.Backdrop)) ShowGlass();
        if (name is nameof(Settings.Corner) or nameof(Settings.Scale) or nameof(Settings.Rounding)) Card.Sample(_capturer);
    }

    void ShowFolder() => FolderText.ToolTip = FolderText.Text = Gallery.Folder;

    /// <summary>So os controles que valem para o fundo escolhido.</summary>
    void ShowGlass()
    {
        static Visibility On(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        GlassRows.Visibility = On(GlassPane.Active);
        LiquidRows.Visibility = On(GlassPane.Liquid);
        FrostRows.Visibility = On(!GlassPane.Liquid);
    }

    // ---- Idioma ----

    static Image Flag(string code) => new() { Source = Flags.Get(code), Width = 20, Height = 14 };

    void ShowLanguage()
    {
        var name = Lang.All.First(l => l.Code == Lang.Code).Name;
        var flag = Flag(Lang.Code);
        flag.Margin = new(0, 1, 7, 0);
        LanguageButton.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { flag, new TextBlock { Text = name } } };
        System.Windows.Automation.AutomationProperties.SetName(LanguageButton, Tr("Idioma") + ": " + name);
    }

    /// <summary>Cada lingua com o proprio nome, para quem caiu na errada achar a sua.</summary>
    void OnLanguage(object s, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = LanguageButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var (code, name, _) in Lang.All)
        {
            var item = new MenuItem { Header = name, Icon = Flag(code), InputGestureText = code == Lang.Code ? "✓" : "" };
            item.Click += (_, _) => ChangeLanguage(code);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    /// <summary>Os textos ja estao espalhados pelas janelas abertas: reabrir e o jeito seguro de trocar todos.</summary>
    void ChangeLanguage(string code)
    {
        if (code == Lang.Code) return;
        if (_capturer.Busy) { Ask.Show(this, "warn", Tr("Termine a captura ou a gravação para trocar o idioma."), "", "OK"); return; }
        try { Lang.Use(code); Lang.Save(); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Ask.Show(this, "warn", x.Message, "", "OK"); return; }
        Updater.Restart("--ajustes");
    }

    void OnResetGlass(object s, RoutedEventArgs e) => Settings.Current.ResetGlass();
    void OnSample(object s, RoutedEventArgs e) => Card.Sample(_capturer);

    void ShowUpdate(string? note = null)
    {
        VersionText.Text = Tr("Versão {0}", Updater.Current) + (note is null ? "" : " · " + note);
        UpdateButton.Content = Updater.Available is { } r ? Tr("Atualizar para {0}", r.Version) : Tr("Procurar");
    }

    async void OnUpdate(object s, RoutedEventArgs e)
    {
        UpdateButton.IsEnabled = false;
        try
        {
            if (Updater.Available is { } release)
            {
                if (await Updater.Install(release, p => VersionText.Text = Tr("Baixando… {0}", p.ToString("P0")))) Updater.Restart();
            }
            else ShowUpdate(await Updater.Check() is null ? Tr("é a mais nova") : Tr("há uma nova"));
        }
        catch (Exception x) when (Updater.IsExpected(x)) { ShowUpdate(x is InvalidDataException ? x.Message : Tr("não deu para atualizar")); }
        finally { UpdateButton.IsEnabled = true; }
    }

    void OnFolder(object s, RoutedEventArgs e)
    {
        var d = new OpenFolderDialog { Title = Tr("Onde guardar as capturas") };
        if (d.ShowDialog(this) != true) return;
        Settings.Current.Folder = d.FolderName;
        ShowFolder();
    }

    /// <summary>A escolha ja foi guardada pelo botao; aqui a tecla muda de dono no Windows.</summary>
    void OnPrint(object s, RoutedEventArgs e)
    {
        Hotkeys.TakePrint(Settings.Current.KeyPrint != PrintUse.Off);
        if (Hotkeys.Refused.Contains(nameof(Settings.KeyPrint))) Ask.Show(this, "warn", Tr("Outro programa ainda está com a tecla PrtSc. Se for o Windows, saia da sua conta e entre de novo."), "", "OK");
    }

    void OnSnip(object s, RoutedEventArgs e) => Snip.Choose();

    /// <summary>A escolha e feita fora daqui: confere na volta.</summary>
    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        SnipButton.Content = Snip.Ours ? "MacSnap ✓" : Tr("Escolher…");
    }

    void OnStartup(object s, RoutedEventArgs e)
    {
        using var run = Registry.CurrentUser.CreateSubKey(RunKey);
        if (StartupBox.IsChecked == true) run.SetValue("MacSnap", $"\"{Environment.ProcessPath}\"");
        else run.DeleteValue("MacSnap", false);
    }

    void PaintTitleBar()
    {
        const int immersiveDarkMode = 20;
        var dark = Theme.IsLight ? 0 : 1;
        DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, immersiveDarkMode, ref dark, sizeof(int));
    }

    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint h, int what, ref int value, int size);
}

/// <summary>Liga cada botao de um grupo a um valor.</summary>
public sealed class OptionConverter : IValueConverter
{
    public object Convert(object? value, Type target, object? parameter, CultureInfo culture) => value?.ToString() == parameter as string;

    public object ConvertBack(object? value, Type target, object? parameter, CultureInfo culture) =>
        value is not true ? Binding.DoNothing : target.IsEnum ? Enum.Parse(target, (string)parameter!) : System.Convert.ChangeType(parameter!, target, CultureInfo.InvariantCulture);
}
