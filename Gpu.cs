using System.Runtime.InteropServices;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace MacSnap;

/// <summary>O pouco de Direct3D 11 que a gravacao usa: recortar o quadro na propria placa e, so para GIF, ler os pixels.</summary>
sealed unsafe class Gpu : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct TEXTURE { public int Width, Height, Mips, Array, Format, Samples, Quality, Usage, Bind, Cpu, Misc; }
    [StructLayout(LayoutKind.Sequential)] struct BOX { public int Left, Top, Front, Right, Bottom, Back; }
    [StructLayout(LayoutKind.Sequential)] struct MAPPED { public byte* Data; public int Row, Depth; }
    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAccess { nint GetInterface(ref Guid id); }
    [DllImport("d3d11")] static extern int CreateDirect3D11SurfaceFromDXGISurface(nint dxgi, out nint surface);

    static readonly Guid TextureId = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c"), DeviceId = new("db6f6ddb-ac77-4e88-8253-819df9bbf140"), SurfaceId = new("cafcb56c-6ac3-4889-bf47-9e23bbd260ec"), GuardId = new("9B7E4E00-342C-4106-A19F-4F2704F689F0");
    const int Bgra = 87;

    readonly nint _device, _context;
    readonly Lock _gate = new();
    nint _staging;

    public IDirect3DDevice Device { get; }

    public Gpu()
    {
        Device = GlassDevice.CreateDevice(video: true);
        _device = Inside(Device, DeviceId);
        nint context;
        ((delegate* unmanaged<nint, nint*, void>)Slot(_device, 40))(_device, &context);
        _context = context;
        // O codificador usa a mesma placa em outra thread.
        if (Marshal.QueryInterface(_device, GuardId, out var guard) == 0)
        {
            ((delegate* unmanaged<nint, int, int>)Slot(guard, 5))(guard, 1);
            Marshal.Release(guard);
        }
    }

    static nint Slot(nint com, int index) => (*(nint**)com)[index];

    static nint Inside(object winrt, Guid id)
    {
        var raw = ((IWinRTObject)winrt).NativeObject.ThisPtr;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(raw, typeof(IAccess).GUID, out var access));
        try
        {
            nint found;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged<nint, Guid*, nint*, int>)Slot(access, 3))(access, &id, &found));
            return found;
        }
        finally { Marshal.Release(access); }
    }

    nint Texture(int w, int h, bool readable)
    {
        const int shared = 8 | 32, staging = 3, read = 0x20000; // recurso de sombreador e alvo de desenho
        var d = new TEXTURE { Width = w, Height = h, Mips = 1, Array = 1, Format = Bgra, Samples = 1, Usage = readable ? staging : 0, Bind = readable ? 0 : shared, Cpu = readable ? read : 0 };
        nint t;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged<nint, TEXTURE*, void*, nint*, int>)Slot(_device, 5))(_device, &d, null, &t));
        return t;
    }

    void Copy(nint to, nint from, int x, int y, int w, int h)
    {
        var box = new BOX { Left = x, Top = y, Right = x + w, Bottom = y + h, Back = 1 };
        ((delegate* unmanaged<nint, nint, int, int, int, int, nint, int, BOX*, void>)Slot(_context, 46))(_context, to, 0, 0, 0, 0, from, 0, &box);
    }

    /// <summary>Uma copia so do pedaco pedido, pronta para o codificador.</summary>
    public IDirect3DSurface Crop(IDirect3DSurface frame, int x, int y, int w, int h)
    {
        nint from = Inside(frame, TextureId), to = 0, dxgi = 0, surface = 0;
        try
        {
            to = Texture(w, h, false);
            lock (_gate) Copy(to, from, x, y, w, h);
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(to, SurfaceId, out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11SurfaceFromDXGISurface(dxgi, out surface));
            return MarshalInterface<IDirect3DSurface>.FromAbi(surface);
        }
        finally { foreach (var p in new[] { surface, dxgi, to, from }) if (p != 0) Marshal.Release(p); }
    }

    /// <summary>Os pixels de um recorte, em BGRA. Sempre do mesmo tamanho.</summary>
    public byte[] Read(IDirect3DSurface crop, int w, int h)
    {
        const int read = 1;
        var from = Inside(crop, TextureId);
        try
        {
            lock (_gate)
            {
                if (_staging == 0) _staging = Texture(w, h, true);
                Copy(_staging, from, 0, 0, w, h);
                MAPPED m;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged<nint, nint, int, int, int, MAPPED*, int>)Slot(_context, 14))(_context, _staging, 0, read, 0, &m));
                var pixels = GC.AllocateUninitializedArray<byte>(w * h * 4);
                for (var y = 0; y < h; y++) new Span<byte>(m.Data + (long)y * m.Row, w * 4).CopyTo(pixels.AsSpan(y * w * 4));
                ((delegate* unmanaged<nint, nint, int, void>)Slot(_context, 15))(_context, _staging, 0);
                return pixels;
            }
        }
        finally { Marshal.Release(from); }
    }

    public void Dispose()
    {
        if (_staging != 0) Marshal.Release(_staging);
        _staging = 0;
        Marshal.Release(_context);
        Marshal.Release(_device);
        GlassDevice.Trim(Device);
        Device.Dispose();
    }
}
