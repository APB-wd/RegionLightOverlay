using System.Diagnostics;
using System.Runtime.InteropServices;
using RegionLightOverlay.Models;
using RegionLightOverlay.Services;

namespace RegionLightOverlay.Tests;

public sealed class WindowEnumeratorTests
{
    private const int WS_POPUP = unchecked((int)0x80000000);
    private const int WS_VISIBLE = 0x10000000;
    private const int SW_SHOW = 5;

    private static readonly string ProcessName = Process.GetCurrentProcess().ProcessName + ".exe";

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        int exStyle, string className, string windowName, int style,
        int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hwnd);

    private static IntPtr CreateTestWindow(string title)
    {
        var hwnd = CreateWindowEx(0, "STATIC", title, WS_POPUP | WS_VISIBLE,
            120, 120, 320, 160, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        ShowWindow(hwnd, SW_SHOW);
        return hwnd;
    }

    [Fact]
    public void Find_MatchesProcessAndExactTitle()
    {
        var hwnd = CreateTestWindow("RLO 单元测试窗口");
        try
        {
            Assert.NotEqual(IntPtr.Zero, hwnd);
            Assert.Equal(hwnd, WindowEnumerator.Find(ProcessName, "RLO 单元测试窗口"));
            Assert.Equal(IntPtr.Zero, WindowEnumerator.Find(ProcessName, "标题不匹配"));
        }
        finally
        {
            if (hwnd != IntPtr.Zero) DestroyWindow(hwnd);
        }
    }

    [Fact]
    public void FindFor_FallsBackToClassWhenTitleChanged()
    {
        var hwnd = CreateTestWindow("RLO 单元测试窗口");
        try
        {
            var target = new LightTarget
            {
                Kind = TargetKind.Window,
                ProcessName = ProcessName,
                WindowTitle = "旧标题已经变了",
                WindowClassName = "STATIC"
            };

            Assert.Equal(hwnd, WindowEnumerator.FindFor(target));
        }
        finally
        {
            if (hwnd != IntPtr.Zero) DestroyWindow(hwnd);
        }
    }

    [Fact]
    public void FindFor_FallsBackToProcessOnly()
    {
        var hwnd = CreateTestWindow("RLO 单元测试窗口");
        try
        {
            var target = new LightTarget
            {
                Kind = TargetKind.Window,
                ProcessName = ProcessName,
                WindowTitle = "旧标题已经变了",
                WindowClassName = ""
            };

            Assert.NotEqual(IntPtr.Zero, WindowEnumerator.FindFor(target));
        }
        finally
        {
            if (hwnd != IntPtr.Zero) DestroyWindow(hwnd);
        }
    }

    [Fact]
    public void FindByProcess_StillMatchesAfterTitleChange()
    {
        var hwnd = CreateTestWindow("RLO 进程匹配窗口");
        try
        {
            Assert.NotEqual(IntPtr.Zero, hwnd);

            // EnumerateVisible 会排除本进程自己的窗口，这里直接验证按进程查找
            Assert.Equal(hwnd, WindowEnumerator.FindByProcess(ProcessName));
        }
        finally
        {
            if (hwnd != IntPtr.Zero) DestroyWindow(hwnd);
        }
    }
}
