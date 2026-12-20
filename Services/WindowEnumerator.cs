using System.Diagnostics;
using System.Text;
using RegionLightOverlay.Models;
using RegionLightOverlay.Native;

namespace RegionLightOverlay.Services;

public sealed class WindowInfo
{
    public IntPtr Handle { get; init; }
    public string Title { get; init; } = "";
    public string ProcessName { get; init; } = "";
    public string ClassName { get; init; } = "";
}

internal static class WindowEnumerator
{
    private const string FrameHostProcess = "ApplicationFrameHost.exe";

    public static List<WindowInfo> EnumerateVisible()
    {
        var selfPid = (uint)Environment.ProcessId;
        var result = new List<WindowInfo>();

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd)) return true;
            if (NativeMethods.GetWindowTextLength(hwnd) == 0) return true;

            var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0) return true;
            if (IsCloaked(hwnd)) return true;

            var className = GetClassName(hwnd);
            if (className is "Progman" or "WorkerW" or "Shell_TrayWnd") return true;

            NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0 || pid == selfPid) return true;

            var title = GetWindowText(hwnd);
            if (string.IsNullOrWhiteSpace(title)) return true;

            result.Add(new WindowInfo
            {
                Handle = hwnd,
                Title = title,
                ProcessName = ResolveProcessName(hwnd, pid),
                ClassName = className
            });
            return true;
        }, IntPtr.Zero);

        return result
            .OrderBy(w => w.ProcessName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(w => w.Title, StringComparer.CurrentCulture)
            .ToList();
    }

    public static IntPtr Find(string processName, string title)
    {
        return FindMatch(hwnd =>
            string.Equals(GetWindowText(hwnd), title, StringComparison.Ordinal) &&
            MatchesProcess(hwnd, processName));
    }

    // 标题经常变化（网页、文档），重连时退一步按进程找主窗口
    public static IntPtr FindByProcess(string processName)
    {
        var found = IntPtr.Zero;

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!IsCandidate(hwnd)) return true;
            if (!MatchesProcess(hwnd, processName)) return true;

            found = hwnd;
            return false;
        }, IntPtr.Zero);

        return found;
    }

    // 同一个软件可能开了多个窗口，用窗口类名区分更稳
    public static IntPtr FindByProcessAndClass(string processName, string className)
    {
        if (string.IsNullOrEmpty(className)) return IntPtr.Zero;

        return FindMatch(hwnd =>
            string.Equals(GetClassName(hwnd), className, StringComparison.Ordinal) &&
            MatchesProcess(hwnd, processName));
    }

    // 按标题、类名、进程逐级放宽地找同一个目标窗口
    public static IntPtr FindFor(LightTarget target)
    {
        var hwnd = Find(target.ProcessName, target.WindowTitle);
        if (hwnd == IntPtr.Zero)
        {
            hwnd = FindByProcessAndClass(target.ProcessName, target.WindowClassName);
        }

        return hwnd != IntPtr.Zero ? hwnd : FindByProcess(target.ProcessName);
    }

    private static IntPtr FindMatch(Func<IntPtr, bool> predicate)
    {
        var found = IntPtr.Zero;

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!IsCandidate(hwnd)) return true;
            if (!predicate(hwnd)) return true;

            found = hwnd;
            return false;
        }, IntPtr.Zero);

        return found;
    }

    private static bool IsCandidate(IntPtr hwnd)
    {
        return NativeMethods.IsWindowVisible(hwnd)
               && !NativeMethods.IsIconic(hwnd)
               && NativeMethods.GetWindowTextLength(hwnd) > 0
               && !IsCloaked(hwnd);
    }

    private static bool MatchesProcess(IntPtr hwnd, string processName)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        return pid != 0 && string.Equals(ResolveProcessName(hwnd, pid), processName, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsCloaked(IntPtr hwnd)
    {
        return NativeMethods.DwmGetWindowAttributeInt(hwnd, NativeMethods.DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0
               && cloaked != 0;
    }

    // UWP 应用的顶层窗口属于 ApplicationFrameHost，真实进程在子窗口里
    private static string ResolveProcessName(IntPtr hwnd, uint pid)
    {
        var name = GetProcessName(pid);
        if (!string.Equals(name, FrameHostProcess, StringComparison.OrdinalIgnoreCase)) return name;

        var realPid = 0u;
        NativeMethods.EnumChildWindows(hwnd, (child, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(child, out var childPid);
            if (childPid == 0 || childPid == pid) return true;

            if (string.Equals(GetProcessName(childPid), FrameHostProcess, StringComparison.OrdinalIgnoreCase)) return true;

            realPid = childPid;
            return false;
        }, IntPtr.Zero);

        return realPid == 0 ? name : GetProcessName(realPid);
    }

    private static string GetWindowText(IntPtr hwnd)
    {
        var length = NativeMethods.GetWindowTextLength(hwnd);
        if (length <= 0) return "";
        var buffer = new StringBuilder(length + 1);
        NativeMethods.GetWindowText(hwnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    private static string GetClassName(IntPtr hwnd)
    {
        var buffer = new StringBuilder(256);
        NativeMethods.GetClassName(hwnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    private static string GetProcessName(uint pid)
    {
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName + ".exe";
        }
        catch
        {
            return "unknown";
        }
    }
}
