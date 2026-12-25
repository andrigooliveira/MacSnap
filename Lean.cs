using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace MacSnap;

/// <summary>O que mantem o app leve parado. Veio do MacBar.</summary>
static class Lean
{
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool SetDllDirectoryW(string folder);
    [DllImport("kernel32")] static extern bool SetProcessWorkingSetSize(nint process, nint least, nint most);
    static DispatcherTimer? _rest;

    /// <summary>Nenhuma biblioteca e procurada na pasta de onde o app foi aberto.</summary>
    public static void Start() { SetDllDirectoryW(""); Environment.CurrentDirectory = Environment.SystemDirectory; }

    /// <summary>Uma foto da tela ocupa dezenas de megabytes: pouco depois do uso, tudo volta para o Windows.</summary>
    public static void Soon()
    {
        if (_rest is null)
        {
            _rest = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(12) };
            _rest.Tick += (_, _) =>
            {
                _rest.Stop();
                Task.Run(() =>
                {
                    GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                    GC.Collect(2, GCCollectionMode.Aggressive, true, true);
                    GC.WaitForPendingFinalizers(); // as imagens do WPF so sao soltas aqui
                    GC.Collect(2, GCCollectionMode.Aggressive, true, true);
                    SetProcessWorkingSetSize(-1, -1, -1);
                });
            };
        }
        _rest.Stop();
        _rest.Start();
    }
}
