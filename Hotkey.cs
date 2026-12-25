using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace MacSnap;

/// <summary>Um atalho que vale no Windows inteiro. Nos ajustes fica gravado como "modificadores,tecla".</summary>
public readonly record struct Hotkey(uint Modifiers, uint Key)
{
    const uint Alt = 1, Ctrl = 2, Shift = 4, Win = 8;

    [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint code, uint type);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetKeyNameTextW(int code, StringBuilder name, int size);

    public bool IsNone => Key == 0;

    public static Hotkey Parse(string? text) =>
        text?.Split(',') is [var m, var k] && uint.TryParse(m, out var modifiers) && uint.TryParse(k, out var key) ? new(modifiers, key) : default;

    public string Save() => $"{Modifiers},{Key}";

    /// <summary>Uma tecla de escrever sozinha pararia de funcionar em todos os programas.</summary>
    public bool IsSafe => (Modifiers & (Alt | Ctrl | Win)) != 0 || Key is (>= 0x70 and <= 0x87) or 0x13 or 0x2C or 0x91 or 0x5D or (>= 0xA6 and <= 0xB7); // F1 a F24, Pause, Print Screen, Scroll Lock, Menu e teclas de midia

    public bool Register(IntPtr window, int id)
    {
        const uint noRepeat = 0x4000;
        return !IsNone && IsSafe && Native.RegisterHotKey(window, id, Modifiers | noRepeat, Key);
    }

    public override string ToString()
    {
        if (IsNone) return Tr("Nenhum");
        var text = "";
        if ((Modifiers & Win) != 0) text += "Win+";
        if ((Modifiers & Ctrl) != 0) text += "Ctrl+";
        if ((Modifiers & Alt) != 0) text += "Alt+";
        if ((Modifiers & Shift) != 0) text += "Shift+";
        return text + NameOf(Key);
    }

    static string NameOf(uint key)
    {
        if (key == 0x20) return Tr("Espaço");
        if (key == 0x13) return "Pause";
        if (key == 0x2C) return "PrtSc";
        // Pontuacao e acentos: o simbolo da tecla, porque o Windows chama algumas de "GRAVE". O bit alto so avisa que e um acento.
        if (key is >= 0xBA and <= 0xE2 && (char)MapVirtualKeyW(key, 2) is > ' ' and var symbol) return symbol.ToString();
        var extended = key is (>= 0x21 and <= 0x2E) or 0x5D or 0x6F; // setas, Home, Insert...
        var name = new StringBuilder(64);
        return GetKeyNameTextW((int)(MapVirtualKeyW(key, 0) << 16) | (extended ? 1 << 24 : 0), name, name.Capacity) > 0 ? name.ToString() : KeyInterop.KeyFromVirtualKey((int)key).ToString();
    }
}

/// <summary>Botao que grava um atalho: clica, aperta as teclas e pronto. Esc desiste e Backspace deixa sem atalho.</summary>
public sealed class HotkeyBox : Button
{
    bool _recording;
    string _for = nameof(Settings.KeyArea);

    /// <summary>O nome do ajuste que guarda o atalho.</summary>
    public string For { get => _for; set { _for = value; Show(); } }

    string Saved
    {
        get => (string)typeof(Settings).GetProperty(_for)!.GetValue(Settings.Current)!;
        set => typeof(Settings).GetProperty(_for)!.SetValue(Settings.Current, value);
    }

    public HotkeyBox()
    {
        SetResourceReference(StyleProperty, "PlainButton");
        MinWidth = 96;
        Show();
        Click += (_, _) =>
        {
            _recording = true;
            Hotkeys.Pause(true); // senao o proprio atalho dispararia a captura
            Focus();
            Content = Tr("Aperte o atalho…");
        };
        LostKeyboardFocus += (_, _) => { if (_recording) Stop(); };
        Unloaded += (_, _) => { if (_recording) Stop(); };
    }

    public void Refresh() => Show();

    void Show()
    {
        var key = Hotkey.Parse(Saved);
        Content = key.ToString();
        ToolTip = Hotkeys.Refused.Contains(_for) ? Tr("Outro programa já usa este atalho") : null;
        if (ToolTip is not null) Content = "⚠ " + key;
    }

    void Stop()
    {
        _recording = false;
        Hotkeys.Pause(false);
        Show();
    }

    // O Windows so avisa o Print Screen ao soltar a tecla.
    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        if (_recording && e.Key == Key.Snapshot) Take(Key.Snapshot);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!_recording) return;
        e.Handled = true;
        var key = e.Key switch { Key.System => e.SystemKey, Key.DeadCharProcessed => e.DeadCharProcessedKey, Key.ImeProcessed => e.ImeProcessedKey, _ => e.Key };
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None) return; // ainda montando o atalho
        Take(key);
    }

    void Take(Key key)
    {
        var modifiers = (uint)Keyboard.Modifiers; // os valores sao os mesmos do Windows
        if (modifiers == 0 && key == Key.Escape) { Stop(); return; }
        if (modifiers == 0 && key == Key.Back) { Saved = default(Hotkey).Save(); Stop(); return; }
        var hotkey = new Hotkey(modifiers, (uint)KeyInterop.VirtualKeyFromKey(key));
        if (hotkey.Save() == Saved) { Stop(); return; }
        if (hotkey == Hotkeys.PrintKey) Hotkeys.TakePrint(true);
        if (!hotkey.IsSafe) { Content = Tr("Junte com Ctrl, Alt ou Win"); return; }
        const int testId = 100;
        var window = new WindowInteropHelper(Window.GetWindow(this)!).Handle;
        if (Hotkeys.Used(hotkey) || !hotkey.Register(window, testId)) { Content = Tr("{0} já está em uso. Tente outro", hotkey); return; }
        Native.UnregisterHotKey(window, testId);
        Saved = hotkey.Save();
        Stop();
    }
}

/// <summary>Os atalhos registrados no Windows. Sem gancho de teclado: o app so fica sabendo das teclas que registrou.</summary>
static class Hotkeys
{
    static readonly (string Name, Mode Mode)[] All =
    [
        (nameof(Settings.KeyArea), Mode.Area), (nameof(Settings.KeyWindow), Mode.Window), (nameof(Settings.KeyScreen), Mode.Screen), (nameof(Settings.KeyBar), Mode.Bar),
        (nameof(Settings.KeyRecord), Mode.Record), (nameof(Settings.KeyText), Mode.Text), (nameof(Settings.KeyScroll), Mode.Scroll), (nameof(Settings.KeyRepeat), Mode.Repeat)
    ];
    [DllImport("user32")] static extern bool SendNotifyMessageW(nint h, int message, nint w, nint l);
    public static readonly Hotkey PrintKey = new(0, 0x2C);
    static HwndSource? _window;
    static Action<Mode>? _run;
    static bool _paused;

    /// <summary>Os ajustes cujo atalho o Windows recusou, porque outro programa ja o usa.</summary>
    public static HashSet<string> Refused { get; } = [];

    static string Value(string name) => (string)typeof(Settings).GetProperty(name)!.GetValue(Settings.Current)!;

    public static string Text(Mode mode) => All.FirstOrDefault(a => a.Mode == mode) is { Name: { } name } && Hotkey.Parse(Value(name)) is { IsNone: false } key && !Refused.Contains(name) ? key.ToString() : "";

    public static bool Used(Hotkey key) => key == PrintKey && Settings.Current.KeyPrint != PrintUse.Off || All.Any(a => Hotkey.Parse(Value(a.Name)) == key);

    /// <summary>A mesma chave que as Configuracoes do Windows mudam em Acessibilidade, Teclado: com ela ligada, a Ferramenta de Captura fica com a tecla e o atalho registrado aqui nem e avisado.</summary>
    public static void TakePrint(bool ours)
    {
        const int everyone = 0xFFFF, settingChange = 0x1A;
        using (var keys = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Control Panel\Keyboard"))
            keys.SetValue("PrintScreenKeyForSnippingEnabled", ours ? 0 : 1, Microsoft.Win32.RegistryValueKind.DWord);
        SendNotifyMessageW(everyone, settingChange, 0, 0); // para o Windows reler sem precisar sair da conta
    }

    public static void Start(Action<Mode> run)
    {
        const int hotkey = 0x312, messageOnly = -3;
        _run = run;
        _window = new HwndSource(new HwndSourceParameters("MacSnap Atalhos", 0, 0) { ParentWindow = messageOnly, WindowStyle = 0 });
        _window.AddHook((nint _, int message, nint id, nint _, ref bool handled) =>
        {
            if (message != hotkey || id < 1 || id > All.Length + 1) return 0;
            handled = true;
            if (id == All.Length + 1) { _run(Settings.Current.KeyPrint switch { PrintUse.Bar => Mode.Bar, PrintUse.Screen => Mode.Screen, _ => Mode.Area }); return 0; }
            _run(All[(int)id - 1].Mode);
            return 0;
        });
        Register();
        Settings.Changed += name => { if (name.StartsWith("Key")) Register(); };
    }

    public static void Pause(bool on) { _paused = on; Register(); }

    static void Register()
    {
        if (_window is null) return;
        Refused.Clear();
        for (var i = 0; i < All.Length; i++)
        {
            Native.UnregisterHotKey(_window.Handle, i + 1);
            var key = Hotkey.Parse(Value(All[i].Name));
            if (!_paused && !key.IsNone && !key.Register(_window.Handle, i + 1)) Refused.Add(All[i].Name);
        }
        Native.UnregisterHotKey(_window.Handle, All.Length + 1);
        if (!_paused && Settings.Current.KeyPrint != PrintUse.Off && !PrintKey.Register(_window.Handle, All.Length + 1)) Refused.Add(nameof(Settings.KeyPrint));
    }
}
