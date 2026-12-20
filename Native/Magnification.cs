using System.Runtime.InteropServices;

namespace RegionLightOverlay.Native;

[StructLayout(LayoutKind.Sequential)]
internal struct MAGTRANSFORM
{
    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 9)]
    public float[] V;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MAGCOLOREFFECT
{
    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 25)]
    public float[] Transform;
}

internal static class Magnification
{
    public const int MW_FILTERMODE_EXCLUDE = 0;

    private static bool _initialized;

    public static void Initialize()
    {
        if (!_initialized)
        {
            _initialized = MagInitialize();
        }
    }

    public static void Uninitialize()
    {
        if (_initialized)
        {
            MagUninitialize();
            _initialized = false;
        }
    }

    public static MAGTRANSFORM IdentityTransform()
    {
        return new MAGTRANSFORM { V = new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 } };
    }

    public static MAGCOLOREFFECT GainEffect(float gain)
    {
        return new MAGCOLOREFFECT
        {
            Transform = new float[]
            {
                gain, 0, 0, 0, 0,
                0, gain, 0, 0, 0,
                0, 0, gain, 0, 0,
                0, 0, 0, 1, 0,
                0, 0, 0, 0, 1
            }
        };
    }

    [DllImport("Magnification.dll", SetLastError = true)]
    private static extern bool MagInitialize();

    [DllImport("Magnification.dll", SetLastError = true)]
    private static extern bool MagUninitialize();

    [DllImport("Magnification.dll", SetLastError = true)]
    internal static extern bool MagSetWindowSource(IntPtr hwnd, RECT source);

    [DllImport("Magnification.dll", SetLastError = true)]
    internal static extern bool MagSetColorEffect(IntPtr hwnd, ref MAGCOLOREFFECT pEffect);

    [DllImport("Magnification.dll", SetLastError = true)]
    internal static extern bool MagSetWindowTransform(IntPtr hwnd, ref MAGTRANSFORM pTransform);

    [DllImport("Magnification.dll", SetLastError = true)]
    internal static extern bool MagSetWindowFilterList(
        IntPtr hwnd, int dwFilterMode, int count,
        [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] IntPtr[]? pHWND);
}
