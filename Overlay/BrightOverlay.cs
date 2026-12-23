using System.Text;
using System.Windows.Threading;
using RegionLightOverlay.Native;

namespace RegionLightOverlay.Overlay;

internal sealed class BrightOverlay : IDisposable
{
    private const string HostClass = "RLO_BrightOverlay";
    private const string MagnifierClass = "Magnifier";

    private static bool _registered;
    private static readonly List<BrightOverlay> Active = new();

    // 只在显示或尺寸变化后补设一次采样；持续轮询会不断触发整屏重采样，导致视频卡顿
    private readonly DispatcherTimer _refresh;

    private IntPtr _host;
    private IntPtr _mag;
    private RECT _placed;
    private RECT _source;
    private float _gain;
    private bool _visible;

    public BrightOverlay()
    {
        Active.Add(this);

        _refresh = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };
        _refresh.Tick += (_, _) =>
        {
            _refresh.Stop();
            RefreshSampling();
        };
    }

    public void Show(RECT rect, double gain)
    {
        var newGain = (float)Math.Clamp(gain, 1, 2);

        if (_host == IntPtr.Zero && !Create(rect))
        {
            return;
        }

        var sizeChanged = rect.Width != _placed.Width || rect.Height != _placed.Height;

        if (!rect.Equals(_placed))
        {
            _placed = rect;
            NativeMethods.SetWindowPos(_host, NativeMethods.HWND_TOPMOST,
                rect.Left, rect.Top, rect.Width, rect.Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            NativeMethods.MoveWindow(_mag, 0, 0, rect.Width, rect.Height, true);
        }

        if (!rect.Equals(_source))
        {
            _source = rect;
            Magnification.MagSetWindowSource(_mag, rect);
        }

        if (Math.Abs(newGain - _gain) > 0.0001f)
        {
            _gain = newGain;
            var effect = Magnification.GainEffect(_gain);
            Magnification.MagSetColorEffect(_mag, ref effect);
        }

        if (!_visible)
        {
            _visible = true;
            NativeMethods.ShowWindow(_host, NativeMethods.SW_SHOWNOACTIVATE);
            ScheduleRefresh();
        }
        else if (sizeChanged)
        {
            ScheduleRefresh();
        }
    }

    private void ScheduleRefresh()
    {
        _refresh.Stop();
        _refresh.Start();
    }

    private void RefreshSampling()
    {
        if (_host == IntPtr.Zero || _mag == IntPtr.Zero || !_visible) return;

        Magnification.MagSetWindowSource(_mag, _source);
        var effect = Magnification.GainEffect(_gain);
        Magnification.MagSetColorEffect(_mag, ref effect);
    }

    public void Hide()
    {
        _refresh.Stop();
        _visible = false;

        if (_host != IntPtr.Zero)
        {
            NativeMethods.ShowWindow(_host, NativeMethods.SW_HIDE);
        }
    }

    private bool Create(RECT rect)
    {
        Magnification.Initialize();

        if (!_registered)
        {
            _registered = NativeWindowClass.Register(HostClass, NativeMethods.DefWindowProc, false, NativeMethods.IDC_ARROW);
        }

        // 宿主窗口必须分层，才能承载放大镜控件并让点击穿透（见 Magnification API 文档）
        _host = NativeMethods.CreateWindowEx(
            NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOPMOST |
            NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE,
            HostClass, "", NativeMethods.WS_POPUP | NativeMethods.WS_CLIPCHILDREN,
            0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandle(null), IntPtr.Zero);
        if (_host == IntPtr.Zero) return false;

        NativeMethods.SetLayeredWindowAttributes(_host, 0, 255, NativeMethods.LWA_ALPHA);
        NativeMethods.SetWindowPos(_host, NativeMethods.HWND_TOPMOST,
            rect.Left, rect.Top, rect.Width, rect.Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);

        // 放大镜控件按实际尺寸创建，0x0 会导致内容不渲染
        _mag = NativeMethods.CreateWindowEx(0, MagnifierClass, "MagnifierWindow",
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE,
            0, 0, rect.Width, rect.Height,
            _host, IntPtr.Zero, NativeMethods.GetModuleHandle(null), IntPtr.Zero);
        if (_mag == IntPtr.Zero)
        {
            // 建不出来就彻底销毁宿主，否则下次不会再尝试创建，只会留下一个空的置顶窗口
            NativeMethods.DestroyWindow(_host);
            _host = IntPtr.Zero;
            return false;
        }

        var transform = Magnification.IdentityTransform();
        Magnification.MagSetWindowTransform(_mag, ref transform);

        // 新窗口没有内容，必须重新设一次采样源和色彩矩阵
        _source = default;
        _gain = 0;

        _placed = rect;
        RefreshAllFilters();
        return true;
    }

    private void RefreshFilterList()
    {
        if (_mag == IntPtr.Zero) return;

        // 排除所有提亮宿主（含其它实例的），避免放大镜互相采样形成递归
        var hosts = new List<IntPtr>();
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            var name = new StringBuilder(64);
            NativeMethods.GetClassName(hwnd, name, name.Capacity);
            if (name.ToString() == HostClass)
            {
                hosts.Add(hwnd);
            }

            return true;
        }, IntPtr.Zero);

        var array = hosts.ToArray();
        Magnification.MagSetWindowFilterList(_mag, Magnification.MW_FILTERMODE_EXCLUDE, array.Length, array);
    }

    private static void RefreshAllFilters()
    {
        foreach (var overlay in Active)
        {
            overlay.RefreshFilterList();
        }
    }

    public void Dispose()
    {
        Active.Remove(this);
        _refresh.Stop();
        _visible = false;

        if (_host != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_host);
            _host = IntPtr.Zero;
            _mag = IntPtr.Zero;
        }

        RefreshAllFilters();
    }
}
