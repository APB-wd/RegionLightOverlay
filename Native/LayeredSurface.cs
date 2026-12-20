using System.Runtime.InteropServices;

namespace RegionLightOverlay.Native;

[StructLayout(LayoutKind.Sequential)]
internal struct SIZE
{
    public int Cx;
    public int Cy;
}

[StructLayout(LayoutKind.Sequential)]
internal struct BLENDFUNCTION
{
    public byte BlendOp;
    public byte BlendFlags;
    public byte SourceConstantAlpha;
    public byte AlphaFormat;
}

[StructLayout(LayoutKind.Sequential)]
internal struct BITMAPINFOHEADER
{
    public uint BiSize;
    public int BiWidth;
    public int BiHeight;
    public ushort BiPlanes;
    public ushort BiBitCount;
    public uint BiCompression;
    public uint BiSizeImage;
    public int BiXPelsPerMeter;
    public int BiYPelsPerMeter;
    public uint BiClrUsed;
    public uint BiClrImportant;
}

[StructLayout(LayoutKind.Sequential)]
internal struct BITMAPINFO
{
    public BITMAPINFOHEADER Header;
    public uint Colors;
}

internal sealed class LayeredSurface : IDisposable
{
    private const uint DimPixel = 0x6E000000;   // A=110, 预乘后 RGB=0
    private const uint WhitePixel = 0xFFFFFFFF;
    private const uint BlackPixel = 0xFF000000;

    private IntPtr _memDc;
    private IntPtr _dib;
    private IntPtr _bits;
    private int _width;
    private int _height;

    private static LayeredSurface? _cached;

    // 框选每次都要一张全屏位图，尺寸不变时复用同一块，避免反复分配十几 MB
    public static LayeredSurface Rent(int width, int height)
    {
        _cached ??= new LayeredSurface();
        _cached.Create(width, height);
        return _cached;
    }

    // 收进托盘时释放整屏位图，避免常驻十几 MB
    public static void ReleaseCache()
    {
        _cached?.Dispose();
        _cached = null;
    }

    public void Create(int width, int height)
    {
        if (_dib == IntPtr.Zero || _memDc == IntPtr.Zero || _bits == IntPtr.Zero ||
            _width != width || _height != height)
        {
            Release();
            Allocate(width, height);
        }

        FillBackground();
    }

    private void Allocate(int width, int height)
    {
        _width = width;
        _height = height;

        var info = new BITMAPINFO
        {
            Header = new BITMAPINFOHEADER
            {
                BiSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                BiWidth = width,
                BiHeight = -height,
                BiPlanes = 1,
                BiBitCount = 32,
                BiCompression = 0
            }
        };

        _dib = NativeMethods.CreateDIBSection(IntPtr.Zero, ref info, 0, out _bits, IntPtr.Zero, 0);
        _memDc = NativeMethods.CreateCompatibleDC(IntPtr.Zero);

        if (_dib != IntPtr.Zero)
        {
            NativeMethods.SelectObject(_memDc, _dib);
        }
    }

    private unsafe void FillBackground()
    {
        if (_bits == IntPtr.Zero || _width <= 0 || _height <= 0) return;

        // 按 32 位整像素填充，比逐字节写 alpha 快得多，也顺带清掉上一次的边框
        new Span<uint>((void*)_bits, _width * _height).Fill(DimPixel);
    }

    public void ClearBorder(RECT rect)    {
        PaintBorder(rect, DimPixel, 0);
        PaintBorder(rect, DimPixel, 1);
    }

    public void DrawBorder(RECT rect)
    {
        PaintBorder(rect, WhitePixel, 0);
        PaintBorder(rect, BlackPixel, 1);
    }

    // 在遮罩上画一行操作提示，用不透明底色避免半透明像素和预乘 alpha 冲突
    public void DrawHint(string text)
    {
        if (_memDc == IntPtr.Zero || _bits == IntPtr.Zero || string.IsNullOrEmpty(text)) return;

        using var graphics = System.Drawing.Graphics.FromHdc(_memDc);
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        using var font = new System.Drawing.Font("Microsoft YaHei UI", 15f);
        var size = graphics.MeasureString(text, font);
        var x = (_width - size.Width) / 2f;
        var y = Math.Max(24f, _height * 0.05f);

        using var back = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 16, 19, 26));
        using var brush = new System.Drawing.SolidBrush(System.Drawing.Color.White);

        graphics.FillRectangle(back, x - 22, y - 12, size.Width + 44, size.Height + 22);
        graphics.DrawString(text, font, brush, x, y);
    }

    public void Present(IntPtr hwnd, int screenX, int screenY)
    {
        if (_memDc == IntPtr.Zero) return;

        var dst = new POINT { X = screenX, Y = screenY };
        var size = new SIZE { Cx = _width, Cy = _height };
        var src = new POINT();
        var blend = new BLENDFUNCTION
        {
            BlendOp = 0,
            SourceConstantAlpha = 255,
            AlphaFormat = 1
        };

        NativeMethods.UpdateLayeredWindow(hwnd, IntPtr.Zero, ref dst, ref size, _memDc, ref src, 0, ref blend, 2);
    }

    private void PaintBorder(RECT rect, uint color, int inset)
    {
        var left = Math.Max(0, rect.Left + inset);
        var top = Math.Max(0, rect.Top + inset);
        var right = Math.Min(_width - 1, rect.Right - 1 - inset);
        var bottom = Math.Min(_height - 1, rect.Bottom - 1 - inset);
        if (left > right || top > bottom) return;

        for (var x = left; x <= right; x++)
        {
            WritePixel(x, top, color);
            WritePixel(x, bottom, color);
        }

        for (var y = top; y <= bottom; y++)
        {
            WritePixel(left, y, color);
            WritePixel(right, y, color);
        }
    }

    private void WritePixel(int x, int y, uint color)
    {
        if (_bits == IntPtr.Zero) return;
        if (x < 0 || y < 0 || x >= _width || y >= _height) return;
        Marshal.WriteInt32(_bits, (y * _width + x) * 4, unchecked((int)color));
    }

    public void Dispose()
    {
        Release();
    }

    private void Release()
    {
        if (_memDc != IntPtr.Zero)
        {
            NativeMethods.DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
        }

        if (_dib != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(_dib);
            _dib = IntPtr.Zero;
        }

        _bits = IntPtr.Zero;
    }
}
