using System.Windows.Threading;
using RegionLightOverlay.Models;
using RegionLightOverlay.Native;
using RegionLightOverlay.Services;

namespace RegionLightOverlay.Overlay;

internal sealed class OverlayService : IDisposable
{
    // 定时器只做兜底：跟随由窗口事件驱动，找回离线目标也走这里
    private const int FallbackTickMilliseconds = 500;
    private const int FollowThrottleMilliseconds = 16;
    private const int GammaThrottleMilliseconds = 25;
    private const int ReconnectIntervalTicks = 4;

    private readonly Dictionary<string, TargetOverlay> _overlays = new();
    private readonly Dictionary<string, LightTarget> _targets = new();
    private readonly Dictionary<IntPtr, LightTarget> _byHandle = new();
    private readonly WindowEventHook _hook = new();
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _followTimer;
    private readonly DispatcherTimer _gammaTimer;

    private bool _followPending;
    private int _reconnectCountdown;
    private string? _gammaTargetId;
    private double _gammaGain = 1;
    private double _gammaPending = 1;
    private uint[] _watchedPids = Array.Empty<uint>();

    public OverlayService()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(FallbackTickMilliseconds)
        };
        _timer.Tick += (_, _) => FallbackTick();

        _followTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(FollowThrottleMilliseconds)
        };
        _followTimer.Tick += (_, _) => FlushFollow();

        _gammaTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(GammaThrottleMilliseconds)
        };
        _gammaTimer.Tick += (_, _) => FlushGamma();

        _hook.BoundsChanged += OnWindowMoved;
        _hook.Destroyed += OnWindowDestroyed;
    }

    public void Apply(LightTarget target)
    {
        _targets[target.Id] = target;

        if (!_overlays.ContainsKey(target.Id))
        {
            _overlays[target.Id] = new TargetOverlay();
        }

        if (target.Kind == TargetKind.Window)
        {
            var handle = new IntPtr(target.WindowHandle);
            SetHandle(target, NativeMethods.IsWindow(handle) ? handle : IntPtr.Zero);

            if (!_timer.IsEnabled)
            {
                _timer.Start();
            }

            // 新加的目标下一拍就尝试接回窗口，不用等节流周期
            _reconnectCountdown = 0;
        }

        var previousGammaOwner = RefreshGamma();
        ApplyNow(target);

        if (previousGammaOwner != null && previousGammaOwner != target.Id &&
            _targets.TryGetValue(previousGammaOwner, out var previous))
        {
            ApplyNow(previous);
        }
    }

    public void Remove(LightTarget target)
    {
        _targets.Remove(target.Id);

        if (target.WindowHandle != 0)
        {
            DropHandle(new IntPtr(target.WindowHandle), target);
        }

        if (_overlays.Remove(target.Id, out var overlay))
        {
            overlay.Dispose();
        }

        var previousGammaOwner = RefreshGamma();
        if (previousGammaOwner != null && _targets.TryGetValue(previousGammaOwner, out var previous))
        {
            ApplyNow(previous);
        }

        ApplyFullScreenTargets();

        if (!_targets.Values.Any(t => t.Kind == TargetKind.Window))
        {
            _timer.Stop();
        }

        RefreshHookScope();
    }

    // 窗口移动/缩放立即跟随，多次事件合并到一帧
    private void OnWindowMoved(IntPtr hwnd)
    {
        if (!_byHandle.ContainsKey(hwnd) || _followPending) return;

        _followPending = true;
        _followTimer.Start();
    }

    private void FlushFollow()
    {
        _followTimer.Stop();
        _followPending = false;

        foreach (var target in _targets.Values)
        {
            if (target.Kind == TargetKind.Window && target.WindowHandle != 0)
            {
                ApplyNow(target);
            }
        }
    }

    private void OnWindowDestroyed(IntPtr hwnd)
    {
        if (!_byHandle.TryGetValue(hwnd, out var target)) return;

        // 目标窗口关掉了：保留配置，等它重新出现再自动接上
        SetHandle(target, IntPtr.Zero);
        ApplyNow(target);
    }

    private void FallbackTick()
    {
        // 找回离线目标要枚举所有窗口并逐个查进程，不必每 500ms 做一次
        if (_reconnectCountdown > 0)
        {
            _reconnectCountdown--;
        }

        var reconnect = _reconnectCountdown <= 0;
        if (reconnect)
        {
            _reconnectCountdown = ReconnectIntervalTicks;
        }

        foreach (var target in _targets.Values.ToArray())
        {
            if (target.Kind != TargetKind.Window) continue;

            if (target.WindowHandle == 0)
            {
                if (!reconnect) continue;

                var hwnd = WindowEnumerator.FindFor(target);
                if (hwnd != IntPtr.Zero)
                {
                    SetHandle(target, hwnd);
                    ApplyNow(target);
                }

                continue;
            }

            if (!NativeMethods.IsWindow(new IntPtr(target.WindowHandle)))
            {
                SetHandle(target, IntPtr.Zero);
            }

            ApplyNow(target);
        }
    }

    private void SetHandle(LightTarget target, IntPtr handle)
    {
        if (target.WindowHandle != 0)
        {
            DropHandle(new IntPtr(target.WindowHandle), target);
        }

        target.WindowHandle = handle.ToInt64();
        target.IsOnline = handle != IntPtr.Zero;

        if (handle != IntPtr.Zero)
        {
            _byHandle[handle] = target;
        }

        RefreshHookScope();
    }

    // 两个目标可能重连到同一个窗口，只清掉属于自己的那条映射
    private void DropHandle(IntPtr handle, LightTarget target)
    {
        if (_byHandle.TryGetValue(handle, out var owner) && ReferenceEquals(owner, target))
        {
            _byHandle.Remove(handle);
        }
    }

    // 窗口事件钩子只挂到有目标窗口的进程上
    private void RefreshHookScope()
    {
        var pids = new List<uint>();

        foreach (var target in _targets.Values)
        {
            if (target.Kind != TargetKind.Window || target.WindowHandle == 0) continue;

            NativeMethods.GetWindowThreadProcessId(new IntPtr(target.WindowHandle), out var pid);
            if (pid != 0) pids.Add(pid);
        }

        var distinct = pids.Distinct().OrderBy(pid => pid).ToArray();
        if (distinct.SequenceEqual(_watchedPids)) return;

        _watchedPids = distinct;
        _hook.Watch(distinct);
    }

    private void ApplyNow(LightTarget target)
    {
        if (!_overlays.TryGetValue(target.Id, out var overlay)) return;

        var brightness = target.Brightness / 100.0;
        var gammaHandles = _gammaTargetId == target.Id && _gammaPending > 1;
        overlay.Apply(GetBounds(target), brightness, gammaHandles);
    }

    // 全屏提亮共用一条显示曲线，集中在这里仲裁；增益变化合并后再写入
    private string? RefreshGamma()
    {
        var previous = _gammaTargetId;

        LightTarget? owner = null;
        foreach (var candidate in _targets.Values)
        {
            if (candidate.Kind == TargetKind.FullScreen && candidate.Brightness / 100.0 > 1.001)
            {
                owner = candidate;
                break;
            }
        }

        _gammaTargetId = owner?.Id;
        _gammaPending = owner != null ? owner.Brightness / 100.0 : 1;

        if (Math.Abs(_gammaPending - _gammaGain) > 0.001 && !_gammaTimer.IsEnabled)
        {
            _gammaTimer.Start();
        }

        return previous;
    }

    private void FlushGamma()
    {
        _gammaTimer.Stop();

        if (_gammaPending <= 1.001)
        {
            if (_gammaGain > 1)
            {
                GammaBrightness.Restore();
            }

            _gammaGain = 1;
            return;
        }

        if (Math.Abs(_gammaPending - _gammaGain) < 0.001) return;

        if (GammaBrightness.Apply(_gammaPending))
        {
            _gammaGain = _gammaPending;
            return;
        }

        // 显卡不接受曲线时交回放大镜方案
        _gammaTargetId = null;
        _gammaPending = 1;
        _gammaGain = 1;
        ApplyFullScreenTargets();
    }

    private void ApplyFullScreenTargets()
    {
        foreach (var target in _targets.Values)
        {
            if (target.Kind == TargetKind.FullScreen)
            {
                ApplyNow(target);
            }
        }
    }

    private static RECT GetBounds(LightTarget target)
    {
        if (target.Kind == TargetKind.FullScreen)
        {
            var left = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
            var top = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
            var width = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
            var height = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);
            return new RECT(left, top, left + width, top + height);
        }

        if (target.Kind == TargetKind.Region)
        {
            return target.Bounds;
        }

        if (target.WindowHandle == 0) return default;

        var hwnd = new IntPtr(target.WindowHandle);
        if (!NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
        {
            return default;
        }

        if (WindowEnumerator.IsCloaked(hwnd))
        {
            return default;
        }

        NativeMethods.GetWindowRect(hwnd, out var bounds);
        return bounds;
    }

    public void Dispose()
    {
        _timer.Stop();
        _followTimer.Stop();
        _gammaTimer.Stop();

        _hook.BoundsChanged -= OnWindowMoved;
        _hook.Destroyed -= OnWindowDestroyed;
        _hook.Dispose();

        foreach (var overlay in _overlays.Values)
        {
            overlay.Dispose();
        }

        _overlays.Clear();
        _targets.Clear();
        _byHandle.Clear();
        GammaBrightness.Restore();
    }
}
