using System.Runtime.InteropServices;

namespace RegionLightOverlay.Native;

internal static class NativeWindowClass
{
    private static readonly List<WndProcDelegate> KeepAlive = new();

    public static bool Register(string className, WndProcDelegate proc, bool blackBackground, IntPtr cursorName)
    {
        KeepAlive.Add(proc);

        var wc = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = proc,
            hInstance = NativeMethods.GetModuleHandle(null),
            hCursor = NativeMethods.LoadCursor(IntPtr.Zero, cursorName),
            hbrBackground = blackBackground ? NativeMethods.GetStockObject(NativeMethods.BLACK_BRUSH) : IntPtr.Zero,
            lpszClassName = className
        };

        return NativeMethods.RegisterClassEx(ref wc) != 0;
    }
}
