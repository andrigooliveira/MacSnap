using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace MacSnap;

/// <summary>
/// O Win+Shift+S. O Windows nao deixa registrar essa combinacao: ele abre o endereco "ms-screenclip", e quem atende e o programa
/// padrao para ele. O MacSnap se oferece aqui, e so a pessoa pode escolhe-lo, nas Configuracoes.
/// </summary>
static class Snip
{
    /// <summary>Com isto na linha de comando, o MacSnap abre a barra de captura.</summary>
    public const string Argument = "--recorte";
    // Os mesmos nomes estao em instalador\Places.cs, que os apaga.
    const string Id = "MacSnap.Recorte", Scheme = "ms-screenclip", Home = @"Software\MacSnap\Capabilities";

    [DllImport("shlwapi", CharSet = CharSet.Unicode)] static extern int AssocQueryStringW(int flags, int what, string scheme, string? verb, StringBuilder text, ref int size);
    [DllImport("shell32")] static extern void SHChangeNotify(int what, uint flags, nint a, nint b);
    [DllImport("user32")] static extern bool AllowSetForegroundWindow(int process);

    /// <summary>O MacSnap e o escolhido para o Win+Shift+S.</summary>
    public static bool Ours
    {
        get
        {
            const int progId = 20;
            var text = new StringBuilder(260);
            var size = text.Capacity;
            return AssocQueryStringW(0, progId, Scheme, null, text, ref size) == 0 && text.ToString() == Id;
        }
    }

    /// <summary>Poe o MacSnap na lista de programas padrao e abre a pagina dele nas Configuracoes.</summary>
    public static void Choose()
    {
        const int changed = 0x08000000;
        var exe = Environment.ProcessPath!;
        using (var id = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + Id))
        {
            id.SetValue("", "MacSnap");
            id.SetValue("URL Protocol", "");
            using var icon = id.CreateSubKey("DefaultIcon");
            icon.SetValue("", $"\"{exe}\",0");
            // O endereco nao vem junto: qualquer pagina poderia escreve-lo.
            using var command = id.CreateSubKey(@"shell\open\command");
            command.SetValue("", $"\"{exe}\" {Argument}");
        }
        using (var home = Registry.CurrentUser.CreateSubKey(Home))
        {
            home.SetValue("ApplicationName", "MacSnap");
            home.SetValue("ApplicationDescription", "MacSnap");
            home.SetValue("ApplicationIcon", $"\"{exe}\",0");
            using var links = home.CreateSubKey("URLAssociations");
            links.SetValue(Scheme, Id);
        }
        using (var list = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications")) list.SetValue("MacSnap", Home);
        SHChangeNotify(changed, 0, 0, 0);
        using (Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=MacSnap") { UseShellExecute = true })) { }
    }

    static string Name(bool test) => "MacSnap.Recortar" + (test ? ".Teste" : "");

    /// <summary>Avisa o MacSnap que ja esta aberto. Falso se nao ha nenhum.</summary>
    public static bool Tell(bool test)
    {
        const int anyone = -1;
        if (!EventWaitHandle.TryOpenExisting(Name(test), out var bell)) return false;
        AllowSetForegroundWindow(anyone); // quem o Windows acabou de abrir passa a vez, senao a barra ficaria sem o teclado
        using (bell) return bell.Set();
    }

    public static EventWaitHandle Listen(bool test, Action run)
    {
        var bell = new EventWaitHandle(false, EventResetMode.AutoReset, Name(test));
        ThreadPool.RegisterWaitForSingleObject(bell, (_, _) => run(), null, -1, false);
        return bell;
    }
}
