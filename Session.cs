using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MacSnap;

/// <summary>O que cada atalho pede.</summary>
public enum Mode { Area, Window, Screen, Bar, Record, Text, Scroll, Repeat }

/// <summary>O que se esta escolhendo na tela, na ordem dos botoes da barra.</summary>
public enum Pick { Screen, Window, Area, RecordScreen, RecordArea, Scroll, Text }

/// <param name="Area">Em pixels da area de trabalho inteira.</param>
public sealed record Choice(Pick Pick, Screen Screen, RECT Area, OpenWindow? Window, BitmapSource Frozen);

/// <summary>Uma escolha em andamento: a tela congela, um veu cobre cada monitor e a pessoa aponta o que quer.</summary>
sealed class Session
{
    readonly List<Overlay> _veils = [];
    readonly TaskCompletionSource<Choice?> _done = new();
    static RECT _last; // a selecao da barra volta onde estava

    public Pick Pick { get; private set; }
    public bool Bar { get; }
    /// <summary>So a area de gravar fica na tela com alcas, ate a pessoa confirmar. As outras valem ao soltar o mouse.</summary>
    public bool Adjusts => Bar && Pick == Pick.RecordArea;
    public IReadOnlyList<OpenWindow> Windows { get; }
    public IReadOnlyList<Overlay> Veils => _veils;
    public Task<Choice?> Result => _done.Task;
    public static RECT LastArea { get => _last; set => _last = value; }

    public bool PicksArea => Pick is Pick.Area or Pick.RecordArea or Pick.Scroll or Pick.Text;

    public Session(Pick pick, bool bar)
    {
        (Pick, Bar) = (pick, bar);
        Windows = Screens.Windows();
        var all = Screens.All();
        // Todos os monitores no mesmo instante, antes de qualquer janela nossa abrir.
        var frozen = all.Select(s => Screens.Grab(s.Bounds)).ToList();
        for (var i = 0; i < all.Count; i++) _veils.Add(new Overlay(this, all[i], frozen[i]));
        var here = Screens.UnderMouse().Handle;
        foreach (var v in _veils) v.Open(v.Screen.Handle == here);
    }

    public void Use(Pick pick)
    {
        var before = Adjusts;
        Pick = pick;
        foreach (var v in _veils) { if (Adjusts != before) v.Preset(); v.Refresh(); }
    }

    /// <summary>So um monitor tem selecao por vez.</summary>
    public void Claim(Overlay mine) { foreach (var v in _veils) if (v != mine) v.Clear(); }

    /// <summary>O botao da barra: usa a selecao feita ou o monitor da barra.</summary>
    public void Confirm(Overlay from)
    {
        if (Pick is Pick.Screen or Pick.RecordScreen) { Finish(new(Pick, from.Screen, from.Screen.Bounds, null, from.Frozen)); return; }
        if (PicksArea && _veils.Find(v => v.HasArea) is { } v2) Finish(new(Pick, v2.Screen, v2.Area, null, v2.Frozen));
    }

    public void Finish(Choice? choice)
    {
        if (_done.Task.IsCompleted) return;
        if (choice is not null && PicksArea) _last = choice.Area;
        foreach (var v in _veils) v.Close();
        _done.SetResult(choice);
    }

    /// <summary>A pessoa foi para outro programa: sem o teclado, Esc nao funcionaria e o veu ficaria preso.</summary>
    public void Left() => Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
    {
        if (!_done.Task.IsCompleted && !_veils.Any(v => v.IsActive || v.MenuOpen)) Finish(null);
    });
}

/// <summary>O veu de um monitor: a foto congelada, a parte escura e, em um deles, a barra.</summary>
sealed class Overlay : Window
{
    readonly Session _session;
    readonly Veil _veil;
    readonly Grid _root = new();
    CaptureBar? _bar;
    Point _start, _mouse; // em pixels do monitor
    Rect _area = Rect.Empty, _before;
    int _grip = -1; // 0 a 7: alca; 8: mover; 9: nova
    bool _spaced, _main;

    public Screen Screen { get; }
    public BitmapSource Frozen { get; }
    public CaptureBar? Bar => _bar;
    public bool MenuOpen => _bar?.MenuOpen == true;
    public bool HasArea => !_area.IsEmpty && _area.Width >= 3 && _area.Height >= 3;
    public RECT Area => new() { Left = Screen.Bounds.Left + (int)_area.Left, Top = Screen.Bounds.Top + (int)_area.Top, Right = Screen.Bounds.Left + (int)_area.Right, Bottom = Screen.Bounds.Top + (int)_area.Bottom };
    int W => Screen.Bounds.Width;
    int H => Screen.Bounds.Height;

    public Overlay(Session session, Screen screen, BitmapSource frozen)
    {
        (_session, Screen, Frozen) = (session, screen, frozen);
        Title = "MacSnap";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Background = System.Windows.Media.Brushes.Black;
        FontFamily = new("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;
        SetResourceReference(ForegroundProperty, "Fg");
        _veil = new Veil(frozen);
        _root.Children.Add(_veil);
        Content = _root;
        SourceInitialized += (_, _) => { var h = new WindowInteropHelper(this).Handle; Native.Cloak(h); Screens.NoTransition(h); Screens.HideFromCapture(this); Fit(); };
        Loaded += (_, _) => Fit();
        ContentRendered += (_, _) => Native.Cloak(new WindowInteropHelper(this).Handle, false);
        Deactivated += (_, _) => _session.Left();
        MouseLeave += (_, _) => { _veil.Mouse = null; Refresh(); };
    }

    void Fit()
    {
        var b = Screen.Bounds;
        Native.SetWindowPos(new WindowInteropHelper(this).Handle, -1, b.Left, b.Top, b.Width, b.Height, Native.SWP_NOACTIVATE);
    }

    public void Open(bool main)
    {
        if (main && _session.Bar)
        {
            _bar = new CaptureBar(_session, this) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 0, 86) };
            _root.Children.Add(_bar);
        }
        _main = main;
        Preset();
        Screens.GetCursorPos(out var p);
        if (main) _veil.Mouse = _mouse = new(p.X - Screen.Bounds.Left, p.Y - Screen.Bounds.Top);
        Show();
        if (main) { Activate(); Focus(); }
        Refresh();
    }

    /// <summary>A area de gravar ja comeca com a ultima selecao; as outras, sem nenhuma.</summary>
    public void Preset()
    {
        _area = Rect.Empty;
        if (!_session.Adjusts) return;
        var last = Session.LastArea;
        if (last.Width > 0 && Screen.Bounds.Has(last.Left, last.Top) && last.Right <= Screen.Bounds.Right && last.Bottom <= Screen.Bounds.Bottom)
            _area = new(last.Left - Screen.Bounds.Left, last.Top - Screen.Bounds.Top, last.Width, last.Height);
        else if (_main && last.Width == 0) _area = Whole(new(W * 0.25, H * 0.25, W * 0.5, H * 0.4));
    }

    public void Clear() { if (_area.IsEmpty) return; _area = Rect.Empty; Refresh(); }

    static Rect Whole(Rect r) => new(new Point(Math.Round(r.Left), Math.Round(r.Top)), new Point(Math.Round(r.Right), Math.Round(r.Bottom)));

    // ---- O que aparece ----

    OpenWindow? Hovered => _veil.Mouse is null ? null : _session.Windows.FirstOrDefault(w => w.Bounds.Has(Screen.Bounds.Left + (int)_mouse.X, Screen.Bounds.Top + (int)_mouse.Y));

    public void Refresh()
    {
        var drags = _grip == 9;
        if (_bar is not null) _bar.Visibility = drags ? Visibility.Hidden : Visibility.Visible; // a selecao pode passar por baixo dela
        var onBar = _bar?.IsMouseOver == true;
        _veil.Handles = _session.Adjusts && !drags;
        _veil.Ratio = Screen.Scale;
        _veil.Tint = false;
        _veil.Hole = Rect.Empty;
        _veil.Label = "";
        _veil.Aim = false;
        if (_session.PicksArea)
        {
            _veil.Hole = _area;
            if (HasArea) _veil.Label = $"{_area.Width:0} × {_area.Height:0}";
            _veil.Aim = Settings.Current.Magnifier && !onBar && _veil.Mouse is not null && (drags || !_session.Adjusts) && !_spaced;
        }
        else if (_session.Pick == Pick.Window)
        {
            if (!onBar && Hovered is { } w)
            {
                var r = Rect.Intersect(new(w.Bounds.Left - Screen.Bounds.Left, w.Bounds.Top - Screen.Bounds.Top, w.Bounds.Width, w.Bounds.Height), new(0, 0, W, H));
                (_veil.Hole, _veil.Tint, _veil.Label) = (r, true, w.Title);
            }
        }
        else if (_veil.Mouse is not null && !onBar) (_veil.Hole, _veil.Tint) = (new(0, 0, W, H), true);
        _veil.Dim = _session.Bar || _session.Pick is not Pick.Area || HasArea ? 0.42 : 0.18;
        Cursor = onBar ? Cursors.Arrow : !_session.PicksArea ? Cursors.Hand : Grip(_mouse) switch { 0 or 7 => Cursors.SizeNWSE, 2 or 5 => Cursors.SizeNESW, 1 or 6 => Cursors.SizeNS, 3 or 4 => Cursors.SizeWE, 8 => Cursors.SizeAll, _ => Cursors.Cross };
        _bar?.Sync(HasArea || _session.Veils.Any(v => v.HasArea));
        _veil.InvalidateVisual();
    }

    /// <summary>A alca sob o mouse: so existe ao gravar uma area, quando a selecao fica na tela.</summary>
    int Grip(Point p)
    {
        if (!_session.Adjusts || !HasArea || _grip == 9) return -1;
        var near = 9 * Screen.Scale;
        var spots = Veil.Spots(_area);
        for (var i = 0; i < 8; i++) if (Math.Abs(p.X - spots[i].X) <= near && Math.Abs(p.Y - spots[i].Y) <= near) return i;
        return _area.Contains(p) ? 8 : -1;
    }

    // ---- Mouse ----

    Point At(MouseEventArgs e)
    {
        var p = e.GetPosition(_root);
        return new(Math.Clamp(Math.Round(p.X * Screen.Scale), 0, W), Math.Clamp(Math.Round(p.Y * Screen.Scale), 0, H));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_bar?.IsMouseOver == true) return;
        if (!IsActive) Activate();
        Press(At(e), e.ClickCount);
        CaptureMouse();
    }

    internal void Press(Point p, int clicks = 1)
    {
        _mouse = p;
        _veil.Mouse = p;
        if (_session.Pick == Pick.Window)
        {
            if (Hovered is { } w) _session.Finish(new(Pick.Window, Screen, w.Bounds, w, Frozen));
            return;
        }
        if (!_session.PicksArea) { _session.Finish(new(_session.Pick, Screen, Screen.Bounds, null, Frozen)); return; }
        if (clicks == 2 && _session.Adjusts && HasArea && _area.Contains(p)) { _session.Confirm(this); return; }
        _grip = Grip(p) is >= 0 and var g ? g : 9;
        (_start, _before) = (p, _area);
        if (_grip == 9) { _session.Claim(this); _area = Rect.Empty; }
        Refresh();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Drag(At(e));
    }

    internal void Drag(Point p)
    {
        var moved = p - _mouse;
        _mouse = p;
        _veil.Mouse = p;
        var keys = Keyboard.Modifiers;
        if (_grip == 9)
        {
            if (_spaced) { _start += moved; _area = Inside(new Rect(_area.Location + moved, _area.Size)); }
            else
            {
                var d = p - _start;
                if ((keys & ModifierKeys.Shift) != 0) { var side = Math.Max(Math.Abs(d.X), Math.Abs(d.Y)); d = new(d.X < 0 ? -side : side, d.Y < 0 ? -side : side); }
                _area = (keys & ModifierKeys.Alt) != 0 ? new Rect(_start - d, _start + d) : new Rect(_start, _start + d);
                _area = Whole(Rect.Intersect(_area, new(0, 0, W, H)));
            }
        }
        else if (_grip == 8) _area = Inside(new Rect(_before.Location + (p - _start), _before.Size));
        else if (_grip >= 0) _area = Whole(Veil.Stretch(_before, _grip, p - _start, 8));
        Refresh();
    }

    Rect Inside(Rect r) => Whole(new(Math.Clamp(r.X, 0, Math.Max(0, W - r.Width)), Math.Clamp(r.Y, 0, Math.Max(0, H - r.Height)), r.Width, r.Height));

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
        Release();
    }

    internal void Release()
    {
        if (_grip < 0) return;
        var fresh = _grip == 9;
        _grip = -1;
        _spaced = false;
        if (!HasArea && fresh) _area = _session.Adjusts ? _before : Rect.Empty; // foi so um clique
        else if (fresh && !_session.Adjusts) { _session.Confirm(this); return; }
        Refresh();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (_bar?.IsMouseOver != true) _session.Finish(null);
    }

    // ---- Teclado ----

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : 1;
        var push = key switch { Key.Left => new Vector(-step, 0), Key.Right => new Vector(step, 0), Key.Up => new Vector(0, -step), Key.Down => new Vector(0, step), _ => default };
        if (key == Key.Escape) _session.Finish(null);
        else if (key == Key.Return) _session.Confirm(this);
        else if (key == Key.Space)
        {
            if (_grip == 9) _spaced = true;
            else if (_session.Pick is Pick.Area or Pick.Window) _session.Use(_session.Pick == Pick.Area ? Pick.Window : Pick.Area);
        }
        else if (key == Key.C && _veil.Mouse is not null) { Pasteboard.Text(_veil.ColorAt(_mouse)); _veil.Copied = true; _veil.InvalidateVisual(); }
        else if (push != default)
        {
            if (_session.Adjusts && HasArea) { _area = Inside(new Rect(_area.Location + push, _area.Size)); Refresh(); }
            else Screens.SetCursorPos(Screen.Bounds.Left + (int)(_mouse.X + push.X), Screen.Bounds.Top + (int)(_mouse.Y + push.Y));
        }
        else return;
        e.Handled = true;
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        if (e.Key == Key.Space) _spaced = false;
    }
}
