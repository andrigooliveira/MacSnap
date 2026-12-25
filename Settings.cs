using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace MacSnap;

public enum ThemeChoice { Auto, Light, Dark }
/// <summary>O fundo da barra e dos paineis: cor lisa, vidro com desfoque ou Liquid Glass.</summary>
public enum Backdrop { Solid, Blur, Liquid }
public enum ScreenCorner { TopLeft, TopRight, BottomLeft, BottomRight }
public enum ImageFormat { Png, Jpg }
public enum MovieFormat { Mp4, Gif }
/// <summary>O que a tecla Print Screen faz sozinha, alem dos outros atalhos.</summary>
public enum PrintUse { Off, Area, Bar, Screen }

/// <summary>Ajustes da pessoa, em %USERPROFILE%\.macsnap\settings.json. Cada mudanca vale na hora.</summary>
public sealed class Settings : INotifyPropertyChanged
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    static string _file = "";

    public static Settings Current { get; private set; } = new();
    public static event Action<string>? Changed;

    ThemeChoice _theme;
    ScreenCorner _corner = ScreenCorner.BottomRight;
    ImageFormat _format;
    MovieFormat _movie;
    string _accent = "#0A84FF", _folder = "", _inkColor = "#FF453A", _scene = "";
    int _seconds = 5, _delay, _fps = 30;
    double _scale = 1, _rounding = 14, _opacity = 1, _ink = 4;
    bool _sound = true, _autoUpdate = true, _outline = true, _autoSave = true, _autoCopy = true, _showCard = true, _windowShadow = true, _cursor, _magnifier = true, _recordSound = true, _recordMic, _recordCursor = true, _welcomed;
    string _keyArea = "5,52", _keyScreen = "5,51", _keyBar = "5,53", _keyWindow = "0,0", _keyRecord = "5,54", _keyText = "5,50", _keyScroll = "0,0", _keyRepeat = "0,0";
    PrintUse _keyPrint;
    int _look;
    Backdrop _backdrop = Backdrop.Blur;
    double _glassTint = 0.2, _frost = 24, _glassBlur = 6, _glassDepth = 90, _glassBezel = 16, _glassDispersion = 0.02;
    DispatcherTimer? _save;
    bool _loaded;

    public ThemeChoice Theme { get => _theme; set => Set(ref _theme, value); }
    public string Accent { get => _accent; set { if (Regex.IsMatch(value ?? "", "^#[0-9A-Fa-f]{6}$")) Set(ref _accent, value!); } }
    /// <summary>Vazio: Imagens\MacSnap.</summary>
    public string Folder { get => _folder; set => Set(ref _folder, value ?? ""); }
    public ImageFormat Format { get => _format; set => Set(ref _format, value); }
    /// <summary>Desligado, a captura so fica nos recentes ate a pessoa salvar.</summary>
    public bool AutoSave { get => _autoSave; set => Set(ref _autoSave, value); }
    public bool AutoCopy { get => _autoCopy; set => Set(ref _autoCopy, value); }
    public bool Sound { get => _sound; set => Set(ref _sound, value); }
    public bool AutoUpdate { get => _autoUpdate; set => Set(ref _autoUpdate, value); }
    public bool Welcomed { get => _welcomed; set => Set(ref _welcomed, value); }

    public bool WindowShadow { get => _windowShadow; set => Set(ref _windowShadow, value); }
    public bool Cursor { get => _cursor; set => Set(ref _cursor, value); }
    public bool Magnifier { get => _magnifier; set => Set(ref _magnifier, value); }
    /// <summary>Segundos de espera antes de fotografar.</summary>
    public int Delay { get => _delay; set => Set(ref _delay, Math.Clamp(value, 0, 30)); }

    public MovieFormat Movie { get => _movie; set => Set(ref _movie, value); }
    public int Fps { get => _fps; set => Set(ref _fps, value >= 60 ? 60 : 30); }
    public bool RecordSound { get => _recordSound; set => Set(ref _recordSound, value); }
    public bool RecordMic { get => _recordMic; set => Set(ref _recordMic, value); }

    public bool RecordCursor { get => _recordCursor; set => Set(ref _recordCursor, value); }

    /// <summary>Os atalhos, como "modificadores,tecla". De fabrica: Alt+Shift e os numeros do Mac.</summary>
    public string KeyArea { get => _keyArea; set => Set(ref _keyArea, value ?? ""); }
    public string KeyScreen { get => _keyScreen; set => Set(ref _keyScreen, value ?? ""); }
    public string KeyBar { get => _keyBar; set => Set(ref _keyBar, value ?? ""); }
    public string KeyWindow { get => _keyWindow; set => Set(ref _keyWindow, value ?? ""); }
    public string KeyRecord { get => _keyRecord; set => Set(ref _keyRecord, value ?? ""); }
    public string KeyText { get => _keyText; set => Set(ref _keyText, value ?? ""); }
    public string KeyScroll { get => _keyScroll; set => Set(ref _keyScroll, value ?? ""); }
    public string KeyRepeat { get => _keyRepeat; set => Set(ref _keyRepeat, value ?? ""); }

    public PrintUse KeyPrint { get => _keyPrint; set => Set(ref _keyPrint, value); }

    // O que o editor lembra: a cor, a espessura e o fundo.
    public string InkColor { get => _inkColor; set { if (Regex.IsMatch(value ?? "", "^#[0-9A-Fa-f]{6}$")) Set(ref _inkColor, value!); } }
    public double Ink { get => _ink; set => Set(ref _ink, Math.Clamp(value, 1, 20)); }
    public string Scene { get => _scene; set => Set(ref _scene, value ?? ""); }

    public bool ShowCard { get => _showCard; set => Set(ref _showCard, value); }
    public ScreenCorner Corner { get => _corner; set => Set(ref _corner, value); }
    /// <summary>Zero: fica ate a pessoa fechar.</summary>
    public int Seconds { get => _seconds; set => Set(ref _seconds, Math.Clamp(value, 0, 120)); }
    public double Scale { get => _scale; set => Set(ref _scale, Math.Clamp(value, 0.7, 1.6)); }
    public double Rounding { get => _rounding; set => Set(ref _rounding, Math.Clamp(value, 0, 30)); }
    public double Opacity { get => _opacity; set => Set(ref _opacity, Math.Clamp(value, 0.6, 1)); }

    public bool Outline { get => _outline; set => Set(ref _outline, value); }
    /// <summary>A versao do visual em que o arquivo foi gravado.</summary>
    public int Look { get => _look; set => Set(ref _look, value); }
    public Backdrop Backdrop { get => _backdrop; set => Set(ref _backdrop, value); }
    public double GlassTint { get => _glassTint; set => Set(ref _glassTint, Math.Clamp(value, 0, 0.9)); }
    /// <summary>Desfoque do Vidro; o do Liquid Glass e outro, bem menor.</summary>
    public double Frost { get => _frost; set => Set(ref _frost, Math.Clamp(value, 4, 60)); }
    public double GlassBlur { get => _glassBlur; set => Set(ref _glassBlur, Math.Clamp(value, 0, 30)); }
    /// <summary>Quanto o vidro puxa o que esta em volta.</summary>
    public double GlassDepth { get => _glassDepth; set => Set(ref _glassDepth, Math.Clamp(value, 0, 160)); }
    public double GlassBezel { get => _glassBezel; set => Set(ref _glassBezel, Math.Clamp(value, 4, 40)); }
    public double GlassDispersion { get => _glassDispersion; set => Set(ref _glassDispersion, Math.Clamp(value, 0, 0.1)); }

    [JsonIgnore] public double PaneBlur => Backdrop == Backdrop.Liquid ? GlassBlur : Frost;

    public void ResetGlass()
    {
        var n = new Settings();
        (GlassTint, Frost, GlassBlur, GlassDepth, GlassBezel, GlassDispersion) = (n.GlassTint, n.Frost, n.GlassBlur, n.GlassDepth, n.GlassBezel, n.GlassDispersion);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    void Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        if (!_loaded) return;
        PropertyChanged?.Invoke(this, new(name));
        Changed?.Invoke(name);
        // Espera o controle deslizante parar antes de gravar.
        if (_save is null)
        {
            _save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _save.Tick += (_, _) => Flush();
        }
        _save.Stop();
        _save.Start();
    }

    /// <summary>Grava o que estiver pendente.</summary>
    public void Flush()
    {
        if (_save is not { IsEnabled: true }) return;
        _save.Stop();
        File.WriteAllText(_file + ".tmp", JsonSerializer.Serialize(this, Options));
        File.Move(_file + ".tmp", _file, true);
    }

    public static void Load(string folder)
    {
        Directory.CreateDirectory(folder);
        _file = Path.Combine(folder, "settings.json");
        try { if (File.Exists(_file)) Current = JsonSerializer.Deserialize<Settings>(File.ReadAllText(_file), Options) ?? new(); }
        catch (JsonException) { File.Copy(_file, _file + ".invalido", true); }
        // A cor lisa era so o padrao ate a 0.1.1, nao uma escolha: passa uma vez para o vidro.
        var plain = File.Exists(_file) && Current.Look == 0 && Current.Backdrop == Backdrop.Solid;
        // O mesmo com os 8 segundos da miniatura, o padrao ate a 0.1.3.
        var slow = File.Exists(_file) && Current.Look < 2 && Current.Seconds == 8;
        Current._loaded = true;
        if (plain) Current.Backdrop = Backdrop.Blur;
        if (slow) Current.Seconds = 5;
        Current.Look = 2;
    }
}
