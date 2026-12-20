using RegionLightOverlay.Native;

namespace RegionLightOverlay.Overlay;

internal sealed class DimOverlay : IDisposable
{
    private const string ClassName = "RLO_DimOverlay";
    private static bool _registered;

    private IntPtr _hwnd;
    private byte _alpha = 255;

    public void Show(RECT rect, double brightness)
    {
        EnsureCreated();
        if (_hwnd == IntPtr.Zero) return;

        var alpha = (byte)Math.Clamp((int)Math.Round((1 - brightness) * 255), 0, 255);
        if (alpha != _alpha)
        {
            // 透明度没变就不用重设，避免拖滑块时反复调用
            _alpha = alpha;
            NativeMethods.SetLayeredWindowAttributes(_hwnd, 0, alpha, NativeMethods.LWA_ALPHA);
        }

        NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_TOPMOST,
            rect.Left, rect.Top, rect.Width, rect.Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_SHOWNOACTIVATE);
    }

    public void Hide()
    {
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_HIDE);
        }
    }

    private void EnsureCreated()
    {
        if (_hwnd != IntPtr.Zero) return;

        if (!_registered)
        {
            _registered = NativeWindowClass.Register(ClassName, NativeMethods.DefWindowProc, true, NativeMethods.IDC_ARROW);
        }

        // 置顶 + 分层 + 鼠标穿透：只负责压暗，不拦截任何操作
        _hwnd = NativeMethods.CreateWindowEx(
            NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOPMOST |
            NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE,
            ClassName, "", NativeMethods.WS_POPUP,
            0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandle(null), IntPtr.Zero);

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetLayeredWindowAttributes(_hwnd, 0, 255, NativeMethods.LWA_ALPHA);
        }
    }

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
    }
}
