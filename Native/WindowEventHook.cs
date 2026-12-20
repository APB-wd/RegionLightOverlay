namespace RegionLightOverlay.Native;

internal sealed class WindowEventHook : IDisposable
{
    // 回调委托必须由本对象持有，否则会被 GC 回收导致进程崩溃
    private readonly NativeMethods.WinEventDelegate _callback;
    private readonly Dictionary<uint, HookPair> _hooks = new();

    private readonly record struct HookPair(IntPtr Location, IntPtr Destroy);

    public event Action<IntPtr>? BoundsChanged;
    public event Action<IntPtr>? Destroyed;

    public WindowEventHook()
    {
        _callback = OnEvent;
    }

    // 只给真正有目标窗口的进程挂钩子，减少无关窗口拖拽带来的跨进程回调
    public void Watch(IEnumerable<uint> processIds)
    {
        var desired = new HashSet<uint>(processIds);
        desired.Remove(0);

        foreach (var pid in _hooks.Keys.Where(p => !desired.Contains(p)).ToArray())
        {
            var pair = _hooks[pid];
            if (pair.Location != IntPtr.Zero) NativeMethods.UnhookWinEvent(pair.Location);
            if (pair.Destroy != IntPtr.Zero) NativeMethods.UnhookWinEvent(pair.Destroy);
            _hooks.Remove(pid);
        }

        foreach (var pid in desired.Where(p => !_hooks.ContainsKey(p)))
        {
            _hooks[pid] = new HookPair(
                Install(NativeMethods.EVENT_OBJECT_LOCATIONCHANGE, pid),
                Install(NativeMethods.EVENT_OBJECT_DESTROY, pid));
        }
    }

    public void Clear()
    {
        Watch(Array.Empty<uint>());
    }

    private IntPtr Install(uint eventType, uint processId)
    {
        return NativeMethods.SetWinEventHook(
            eventType, eventType, IntPtr.Zero, _callback, processId, 0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
    }

    private void OnEvent(
        IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        // 只关心顶层窗口本身，忽略控件级和光标事件
        if (idObject != 0 || idChild != 0) return;

        if (eventType == NativeMethods.EVENT_OBJECT_LOCATIONCHANGE)
        {
            BoundsChanged?.Invoke(hwnd);
        }
        else if (eventType == NativeMethods.EVENT_OBJECT_DESTROY)
        {
            Destroyed?.Invoke(hwnd);
        }
    }

    public void Dispose()
    {
        Clear();
    }
}
