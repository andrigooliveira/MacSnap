using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.Imaging;

namespace MacSnap;

/// <param name="Scale">Pixels por unidade do WPF: 1,5 em um monitor de 150%.</param>
public sealed record Screen(nint Handle, RECT Bounds, RECT Work, double Scale);

public sealed record OpenWindow(nint Handle, RECT Bounds, string Title, bool Maximized);

/// <summary>Os monitores, as janelas e a copia da imagem deles. Tudo em pixels reais, sem a escala do Windows.</summary>
static class Screens
{
    delegate bool MonitorProc(nint monitor, nint dc, nint rect, nint data);
    delegate bool WindowProc(nint h, nint data);
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFO { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, X, Y, Used, Important, Color; }
    [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int Size, Flags; public nint Cursor; public POINT At; }
    [StructLayout(LayoutKind.Sequential)] struct ICONINFO { public int Icon, X, Y; public nint Mask, Color; }

    [DllImport("user32")] static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorProc each, nint data);
    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(nint h, ref MONITORINFO i);
    [DllImport("shcore")] static extern int GetDpiForMonitor(nint h, int type, out uint x, out uint y);
    [DllImport("user32")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] static extern bool EnumWindows(WindowProc each, nint data);
    [DllImport("user32")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] static extern bool IsIconic(nint h);
    [DllImport("user32")] static extern bool IsZoomed(nint h);
    [DllImport("user32")] static extern bool GetWindowRect(nint h, out RECT r);
    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextW")] static extern int GetWindowText(nint h, StringBuilder s, int n);
    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")] static extern int GetClassName(nint h, StringBuilder s, int n);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] static extern nint GetWindowLongPtr(nint h, int i);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint h, int what, out int value, int size);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint h, int what, out RECT value, int size);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint h, int what, ref int value, int size);
    [DllImport("user32")] static extern bool SetWindowDisplayAffinity(nint h, uint how);
    [DllImport("user32")] static extern nint GetDC(nint h);
    [DllImport("user32")] static extern int ReleaseDC(nint h, nint dc);
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32")] static extern bool DeleteObject(nint o);
    [DllImport("gdi32")] static extern nint CreateDIBSection(nint dc, ref BITMAPINFO info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32")] static extern bool BitBlt(nint to, int x, int y, int w, int h, nint from, int sx, int sy, uint op);
    [DllImport("user32")] static extern bool GetCursorInfo(ref CURSORINFO i);
    [DllImport("user32")] static extern bool GetIconInfo(nint h, out ICONINFO i);
    [DllImport("user32")] static extern bool DrawIconEx(nint dc, int x, int y, nint icon, int w, int h, uint step, nint brush, uint flags);

    public static List<Screen> All()
    {
        List<Screen> found = [];
        EnumDisplayMonitors(0, 0, (h, _, _, _) =>
        {
            var i = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
            GetMonitorInfo(h, ref i);
            GetDpiForMonitor(h, 0, out var dpi, out _);
            found.Add(new(h, i.Monitor, i.Work, dpi / 96.0));
            return true;
        }, 0);
        return found;
    }

    public static bool Has(this RECT r, int x, int y) => x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;

    public static Screen At(int x, int y) { var all = All(); return all.Find(s => s.Bounds.Has(x, y)) ?? all[0]; }

    public static Screen UnderMouse() { GetCursorPos(out var p); return At(p.X, p.Y); }

    /// <summary>As janelas que da para fotografar, da frente para o fundo.</summary>
    public static List<OpenWindow> Windows()
    {
        List<OpenWindow> found = [];
        var name = new StringBuilder(256);
        EnumWindows((h, _) =>
        {
            const int cloaked = 14, frame = 9, transparent = 0x20;
            if (!IsWindowVisible(h) || IsIconic(h) || (GetWindowLongPtr(h, -20) & transparent) != 0) return true;
            GetWindowThreadProcessId(h, out var pid);
            GetClassName(h, name.Clear(), name.Capacity);
            // As nossas janelas comuns podem ser fotografadas; a selecao e a miniatura, nao.
            if (name.ToString() is "Progman" or "WorkerW" || pid == Environment.ProcessId && !Application.Current.Windows.OfType<Window>().Any(w => w.WindowStyle != WindowStyle.None && new WindowInteropHelper(w).Handle == h)) return true;
            if (DwmGetWindowAttribute(h, cloaked, out int hidden, 4) == 0 && hidden != 0) return true;
            if (DwmGetWindowAttribute(h, frame, out RECT r, Marshal.SizeOf<RECT>()) != 0 && !GetWindowRect(h, out r)) return true;
            if (r.Width < 24 || r.Height < 24) return true;
            GetWindowText(h, name.Clear(), name.Capacity);
            found.Add(new(h, r, name.ToString(), IsZoomed(h)));
            return true;
        }, 0);
        return found;
    }

    /// <summary>Some das capturas e gravacoes, mas continua a vista. No Windows antigo nao faz nada.</summary>
    public static void ShowInCapture(Window w) => SetWindowDisplayAffinity(new WindowInteropHelper(w).Handle, 0);

    public static void HideFromCapture(Window w) => SetWindowDisplayAffinity(new WindowInteropHelper(w).Handle, 0x11);

    public static void NoTransition(nint h) { var on = 1; DwmSetWindowAttribute(h, 3, ref on, 4); }

    /// <summary>Copia um pedaco da tela, ja sem a transparencia.</summary>
    public static BitmapSource Grab(RECT r, bool cursor = false)
    {
        BitmapSource? image = null;
        Copy(r, cursor, bits => image = BitmapSource.Create(r.Width, r.Height, 96, 96, PixelFormats.Bgr32, null, bits, r.Width * r.Height * 4, r.Width * 4));
        image!.Freeze();
        return image;
    }

    public static void Grab(RECT r, bool cursor, byte[] to) => Copy(r, cursor, bits => Marshal.Copy(bits, to, 0, r.Width * r.Height * 4));

    static void Copy(RECT r, bool cursor, Action<nint> use)
    {
        const uint copy = 0x00CC0020, layered = 0x40000000;
        var screen = GetDC(0);
        var dc = CreateCompatibleDC(screen);
        var info = new BITMAPINFO { Size = 40, Width = r.Width, Height = -r.Height, Planes = 1, Bits = 32 };
        var bitmap = CreateDIBSection(dc, ref info, 0, out var bits, 0, 0);
        if (bitmap == 0) { DeleteDC(dc); ReleaseDC(0, screen); throw new OutOfMemoryException(); }
        var old = SelectObject(dc, bitmap);
        try
        {
            BitBlt(dc, 0, 0, r.Width, r.Height, screen, r.Left, r.Top, copy | layered);
            if (cursor) DrawCursor(dc, r);
            use(bits);
        }
        finally { SelectObject(dc, old); DeleteObject(bitmap); DeleteDC(dc); ReleaseDC(0, screen); }
    }

    static void DrawCursor(nint dc, RECT r)
    {
        var c = new CURSORINFO { Size = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref c) || c.Flags != 1 || !GetIconInfo(c.Cursor, out var i)) return;
        DrawIconEx(dc, c.At.X - i.X - r.Left, c.At.Y - i.Y - r.Top, c.Cursor, 0, 0, 0, 0, 3);
        if (i.Mask != 0) DeleteObject(i.Mask);
        if (i.Color != 0) DeleteObject(i.Color);
    }

    /// <summary>A janela inteira, mesmo com outra por cima, com os cantos transparentes. null se o Windows nao entregar a imagem.</summary>
    public static async Task<BitmapSource?> Grab(OpenWindow window)
    {
        if (!GlassDevice.Supported) return null;
        try
        {
            using var device = GlassDevice.CreateDevice();
            var item = GlassDevice.ItemFor(window.Handle);
            using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, item.Size);
            using var session = pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled = false;
#pragma warning disable CA1416 // so roda no Windows 11: ver GlassDevice.Supported
            session.IsBorderRequired = false;
#pragma warning restore CA1416
            var arrived = new TaskCompletionSource<Direct3D11CaptureFrame?>(TaskCreationOptions.RunContinuationsAsynchronously);
            pool.FrameArrived += (p, _) => { if (!arrived.Task.IsCompleted && p.TryGetNextFrame() is { } f && !arrived.TrySetResult(f)) f.Dispose(); };
            session.StartCapture();
            if (await Task.WhenAny(arrived.Task, Task.Delay(1200)) != arrived.Task) { arrived.TrySetResult(null); return null; }
            using var frame = arrived.Task.Result;
            if (frame is null) return null;
            using var surface = frame.Surface;
            using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(surface, BitmapAlphaMode.Premultiplied);
            int w = Math.Min(bitmap.PixelWidth, frame.ContentSize.Width), h = Math.Min(bitmap.PixelHeight, frame.ContentSize.Height), stride = bitmap.PixelWidth * 4;
            var raw = new byte[stride * bitmap.PixelHeight];
            bitmap.CopyToBuffer(raw.AsBuffer());
            var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, raw, stride);
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is ExternalException or ArgumentException or InvalidOperationException) { return null; }
    }
}
