using System.Runtime.InteropServices;

namespace MacSnap;

/// <summary>Ouve o som do computador ou o microfone e guarda cada trecho no tempo certo da gravacao.</summary>
sealed class SoundTap : IDisposable
{
    public const int Rate = 48000;
    const int Ring = Rate * 4; // quatro segundos

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator { void EnumAudioEndpoints(); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice { void Activate(ref Guid id, int context, nint options, [MarshalAs(UnmanagedType.IUnknown)] out object client); }
    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        void Initialize(int share, uint flags, long buffer, long period, ref WAVE format, nint session);
        void GetBufferSize(out uint frames); void GetStreamLatency(out long t); void GetCurrentPadding(out uint frames); void IsFormatSupported(); void GetMixFormat(out nint format); void GetDevicePeriod(out long a, out long b);
        void Start(); void Stop(); void Reset(); void SetEventHandle(nint h);
        void GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }
    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient { void GetBuffer(out nint data, out uint frames, out uint flags, out long at, out long clock); void ReleaseBuffer(uint frames); void GetNextPacketSize(out uint frames); }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct WAVE { public short Tag, Channels; public int Rate, Bytes; public short Block, Bits, Extra; }

    readonly short[] _ring = new short[Ring * 2];
    readonly Lock _gate = new();
    readonly Func<double> _clock; // segundos de gravacao, ou negativo se parada
    readonly bool _loopback;
    long _written; // quadros desde o inicio
    volatile bool _closed;

    public SoundTap(bool loopback, Func<double> clock)
    {
        (_loopback, _clock) = (loopback, clock);
        new Thread(Listen) { IsBackground = true, Name = "som", Priority = ThreadPriority.AboveNormal }.Start();
    }

    void Listen()
    {
        try
        {
            const uint loop = 0x00020000, convert = 0x80000000, quality = 0x08000000;
            var devices = (IMMDeviceEnumerator)new Enumerator();
            if (devices.GetDefaultAudioEndpoint(_loopback ? 0 : 1, 0, out var device) != 0) return; // sem aparelho
            var id = typeof(IAudioClient).GUID;
            device.Activate(ref id, 1, 0, out var raw);
            var client = (IAudioClient)raw;
            var format = new WAVE { Tag = 1, Channels = 2, Rate = Rate, Bytes = Rate * 4, Block = 4, Bits = 16 };
            client.Initialize(0, (_loopback ? loop : 0) | convert | quality, 2_000_000, 0, ref format, 0);
            id = typeof(IAudioCaptureClient).GUID;
            client.GetService(ref id, out raw);
            var capture = (IAudioCaptureClient)raw;
            client.Start();
            while (!_closed)
            {
                Thread.Sleep(8);
                for (capture.GetNextPacketSize(out var size); size > 0; capture.GetNextPacketSize(out size))
                {
                    capture.GetBuffer(out var data, out var frames, out var flags, out _, out _);
                    Put(data, (int)frames, (flags & 2) != 0);
                    capture.ReleaseBuffer(frames);
                }
            }
            client.Stop();
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or InvalidCastException) { } // aparelho tirado ou microfone negado: segue sem ele
    }

    unsafe void Put(nint data, int frames, bool silent)
    {
        var now = _clock();
        if (now < 0) return;
        lock (_gate)
        {
            // Sem nada tocando o Windows nao manda trechos: quando volta, pula para o tempo certo.
            var start = (long)(now * Rate) - frames;
            if (start > _written + Rate / 20)
            {
                for (var i = Math.Max(_written, start - Ring); i < start; i++) _ring[i % Ring * 2] = _ring[i % Ring * 2 + 1] = 0;
                _written = start;
            }
            else if (_written > start + Rate / 5) return;
            var from = (short*)data;
            for (var i = 0; i < frames; i++, _written++)
            {
                var at = _written % Ring * 2;
                _ring[at] = silent ? (short)0 : from[i * 2];
                _ring[at + 1] = silent ? (short)0 : from[i * 2 + 1];
            }
        }
    }

    /// <summary>Soma o trecho ao que ja esta em to.</summary>
    public void Mix(long from, short[] to)
    {
        lock (_gate)
            for (var i = 0; i < to.Length / 2; i++)
            {
                var at = from + i;
                if (at >= _written || at < _written - Ring) continue;
                to[i * 2] = (short)Math.Clamp(to[i * 2] + _ring[at % Ring * 2], short.MinValue, short.MaxValue);
                to[i * 2 + 1] = (short)Math.Clamp(to[i * 2 + 1] + _ring[at % Ring * 2 + 1], short.MinValue, short.MaxValue);
            }
    }

    public void Dispose() => _closed = true;
}
