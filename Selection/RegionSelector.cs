using RegionLightOverlay.Native;

namespace RegionLightOverlay.Selection;

internal sealed class RegionSelector
{
    private const string ClassName = "RLO_RegionSelector";
    private const int VK_ESCAPE = 0x1B;
    private const int EscHotKeyId = 0x524C;

    private static bool _registered;
    private static RegionSelector? _active;
    private static readonly WndProcDelegate WindowProc = StaticWindowProc;

    private readonly Action<RECT?> _completed;
    private LayeredSurface? _surface;

    private IntPtr _hwnd;
    private int _virtualLeft;
    private int _virtualTop;
    private POINT _origin;
    private RECT _selection;
    private RECT _drawn;
    private bool _dragging;
    private bool _escHotKey;
    private bool _finished;

    private RegionSelector(Action<RECT?> completed)
    {
        _completed = completed;
    }

    public static bool Start(Action<RECT?> completed)
    {
        if (_active != null) return false;

        var selector = new RegionSelector(completed);
        _active = selector;
        selector.Create();
        return true;
    }

    private void Create()
    {
        if (!_registered)
        {
            _registered = NativeWindowClass.Register(ClassName, WindowProc, false, NativeMethods.IDC_CROSS);
        }

        _virtualLeft = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        _virtualTop = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        var width = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
        var height = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);

        _hwnd = NativeMethods.CreateWindowEx(
            NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_TOOLWINDOW,
            ClassName, "Region Light 选区", NativeMethods.WS_POPUP,
            0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandle(null), IntPtr.Zero);

        if (_hwnd == IntPtr.Zero)
        {
            Finish(null);
            return;
        }

        _surface = LayeredSurface.Rent(width, height);
        _surface.DrawHint("拖动鼠标选择区域 · 右键或 Esc 取消");
        _surface.Present(_hwnd, _virtualLeft, _virtualTop);
        NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_SHOW);
        NativeMethods.SetForegroundWindow(_hwnd);
        NativeMethods.SetFocus(_hwnd);

        // 窗口没拿到前台焦点时 Esc 收不到，注册热键作为兜底
        _escHotKey = NativeMethods.RegisterHotKey(_hwnd, EscHotKeyId, 0, VK_ESCAPE);
    }

    private static IntPtr StaticWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        return _active?.HandleMessage(hwnd, msg, wParam, lParam)
               ?? NativeMethods.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private IntPtr HandleMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case NativeMethods.WM_LBUTTONDOWN:
                NativeMethods.GetCursorPos(out _origin);
                _dragging = true;
                _selection = default;
                _drawn = default;
                NativeMethods.SetCapture(hwnd);
                Render();
                return IntPtr.Zero;

            case NativeMethods.WM_MOUSEMOVE:
                if (_dragging)
                {
                    NativeMethods.GetCursorPos(out var current);
                    _selection = Normalize(_origin, current);
                    Render();
                }
                return IntPtr.Zero;

            case NativeMethods.WM_LBUTTONUP:
                if (_dragging)
                {
                    _dragging = false;
                    NativeMethods.ReleaseCapture();
                    NativeMethods.GetCursorPos(out var end);
                    var rect = Normalize(_origin, end);
                    Finish(rect.Width >= 8 && rect.Height >= 8 ? rect : null);
                }
                return IntPtr.Zero;

            case NativeMethods.WM_RBUTTONDOWN:
                Finish(null);
                return IntPtr.Zero;

            case NativeMethods.WM_HOTKEY:
                if ((int)wParam == EscHotKeyId) Finish(null);
                return IntPtr.Zero;

            case NativeMethods.WM_KEYDOWN:
                if ((int)wParam == VK_ESCAPE) Finish(null);
                return IntPtr.Zero;

            case NativeMethods.WM_ERASEBKGND:
                return new IntPtr(1);

            default:
                return NativeMethods.DefWindowProc(hwnd, msg, wParam, lParam);
        }
    }

    private void Render()
    {
        if (_hwnd == IntPtr.Zero || _surface == null) return;

        if (!_drawn.IsEmpty)
        {
            _surface.ClearBorder(ToClient(_drawn));
        }

        _surface.DrawBorder(ToClient(_selection));
        _drawn = _selection;
        _surface.Present(_hwnd, _virtualLeft, _virtualTop);
    }

    private RECT ToClient(RECT screen)
    {
        return new RECT(
            screen.Left - _virtualLeft,
            screen.Top - _virtualTop,
            screen.Right - _virtualLeft,
            screen.Bottom - _virtualTop);
    }

    internal static RECT Normalize(POINT a, POINT b)
    {
        return new RECT(
            Math.Min(a.X, b.X),
            Math.Min(a.Y, b.Y),
            Math.Max(a.X, b.X),
            Math.Max(a.Y, b.Y));
    }

    private void Finish(RECT? result)
    {
        if (_finished) return;
        _finished = true;

        var hwnd = _hwnd;
        _hwnd = IntPtr.Zero;
        _surface = null;

        if (hwnd != IntPtr.Zero)
        {
            if (_escHotKey)
            {
                NativeMethods.UnregisterHotKey(hwnd, EscHotKeyId);
                _escHotKey = false;
            }

            NativeMethods.ReleaseCapture();
            NativeMethods.DestroyWindow(hwnd);
        }

        _active = null;
        _completed(result);
    }
}
