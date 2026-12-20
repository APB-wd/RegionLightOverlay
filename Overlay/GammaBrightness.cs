using System.IO;
using System.Text.Json;
using RegionLightOverlay.Native;

namespace RegionLightOverlay.Overlay;

internal static class GammaBrightness
{
    private const int RampSize = 256 * 3;
    private const int AttachedToDesktop = 0x1;
    private const int SampleStep = 16;
    private const int SampleTolerance = 2048;
    private const int GainEstimateFloor = 4096;
    private const double MinDetectableGain = 1.02;

    private static readonly Dictionary<string, ushort[]> BaseRamps = new();

    // 显卡是否已确认接受过曲线；确认后不再每次回读
    private static readonly HashSet<string> VerifiedDevices = new();

    // 上一次真正写下去的曲线，用来发现被系统或显卡服务重置
    private static readonly Dictionary<string, ushort[]> LastApplied = new();

    public static event Action? ResetDetected;

    private static readonly string BackupFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "RegionLightOverlay", "gamma-backup.json");

    public static bool IsActive => BaseRamps.Count > 0;

    public static bool Apply(double gain)
    {
        var applied = false;

        foreach (var device in DisplayDevices())
        {
            if (TryApply(device, gain))
            {
                applied = true;
            }
        }

        return applied;
    }

    public static void Restore()
    {
        if (BaseRamps.Count == 0) return;

        foreach (var (device, ramp) in BaseRamps)
        {
            var hdc = OpenDevice(device);
            if (hdc == IntPtr.Zero) continue;

            try
            {
                NativeMethods.SetDeviceGammaRamp(hdc, ramp);
                LastApplied[device] = ramp;
            }
            finally
            {
                NativeMethods.DeleteDC(hdc);
            }
        }

        BaseRamps.Clear();
        DeleteBackup();
    }

    // 上次若是被强制结束，曲线会留在显示器上；确认确实是本程序放大的曲线后再还原
    public static void RecoverLeftover()
    {
        if (!File.Exists(BackupFile)) return;

        Dictionary<string, string>? saved = null;
        try
        {
            saved = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(BackupFile));
        }
        catch
        {
            saved = null;
        }

        if (saved == null || saved.Count == 0)
        {
            DeleteBackup();
            return;
        }

        // 逐块显示器处理：只有确认恢复成功（或确认不需要恢复）才丢弃对应备份
        var remaining = new Dictionary<string, string>();
        foreach (var (device, encoded) in saved)
        {
            if (!TryRecover(device, encoded))
            {
                remaining[device] = encoded;
            }
        }

        if (remaining.Count == 0)
        {
            DeleteBackup();
        }
        else
        {
            WriteBackup(remaining);
        }
    }

    private static bool TryApply(string device, double gain)
    {
        var hdc = OpenDevice(device);
        if (hdc == IntPtr.Zero) return false;

        try
        {
            var current = new ushort[RampSize];
            if (!NativeMethods.GetDeviceGammaRamp(hdc, current)) return false;

            if (LastApplied.TryGetValue(device, out var written) && !Matches(written, current))
            {
                // 曲线被夜间模式或显卡服务改回去了，重新应用一次并提示
                LastApplied.Remove(device);
                ResetDetected?.Invoke();
            }

            // 首次接管时记住原始曲线，退出或恢复 100% 时原样写回
            if (!BaseRamps.TryGetValue(device, out var baseRamp))
            {
                baseRamp = (ushort[])current.Clone();
                BaseRamps[device] = baseRamp;
                WriteBackup(BaseRamps);
            }

            var scaled = new ushort[RampSize];
            for (var i = 0; i < RampSize; i++)
            {
                scaled[i] = (ushort)Math.Clamp(baseRamp[i] * gain, 0, 65535);
            }

            if (!NativeMethods.SetDeviceGammaRamp(hdc, scaled))
            {
                VerifiedDevices.Remove(device);
                return false;
            }

            if (VerifiedDevices.Contains(device))
            {
                LastApplied[device] = scaled;
                return true;
            }

            // 首次写入后回读确认显卡真的接受了这条曲线，否则退回放大镜方案
            var verify = new ushort[RampSize];
            if (!NativeMethods.GetDeviceGammaRamp(hdc, verify) ||
                Math.Abs(verify[128] - scaled[128]) > SampleTolerance)
            {
                return false;
            }

            VerifiedDevices.Add(device);
            LastApplied[device] = scaled;
            return true;
        }
        finally
        {
            NativeMethods.DeleteDC(hdc);
        }
    }

    // 返回 true 表示这条备份已经处理完（已还原、无需还原、或数据不可用），可以丢弃
    private static bool TryRecover(string device, string encoded)
    {
        ushort[] original;
        try
        {
            original = ToRamp(Convert.FromBase64String(encoded));
        }
        catch
        {
            return true;
        }

        if (original.Length != RampSize) return true;

        var hdc = OpenDevice(device);
        // 显示器暂时不在（拔掉或换了设备名）时保留备份，等下次启动再试
        if (hdc == IntPtr.Zero) return false;

        try
        {
            var current = new ushort[RampSize];
            if (!NativeMethods.GetDeviceGammaRamp(hdc, current)) return false;

            var gain = EstimateGain(original, current);
            if (gain < MinDetectableGain) return true;

            for (var i = 0; i < RampSize; i += SampleStep)
            {
                var expected = Math.Min(65535, original[i] * gain);
                if (Math.Abs(current[i] - expected) > SampleTolerance)
                {
                    // 曲线不是本程序写的，别动它
                    return true;
                }
            }

            return NativeMethods.SetDeviceGammaRamp(hdc, original);
        }
        finally
        {
            NativeMethods.DeleteDC(hdc);
        }
    }

    // 多点比例取中位数，避免单点接近 0 或已触顶时估偏
    internal static double EstimateGain(ushort[] original, ushort[] current)
    {
        var ratios = new List<double>();

        for (var i = 0; i < RampSize; i += SampleStep)
        {
            if (original[i] < GainEstimateFloor || current[i] >= 65535) continue;
            ratios.Add(current[i] / (double)original[i]);
        }

        if (ratios.Count == 0) return 1;

        ratios.Sort();
        return ratios[ratios.Count / 2];
    }

    private static bool Matches(ushort[] a, ushort[] b)
    {
        for (var i = 0; i < RampSize; i += SampleStep)
        {
            if (Math.Abs(a[i] - b[i]) > SampleTolerance) return false;
        }

        return true;
    }

    private static void WriteBackup(Dictionary<string, ushort[]> ramps)
    {
        try
        {
            var data = new Dictionary<string, string>();
            foreach (var (device, ramp) in ramps)
            {
                data[device] = Convert.ToBase64String(ToBytes(ramp));
            }

            WriteBackup(data);
        }
        catch
        {
            // 备份失败只影响异常退出后的还原，不影响调亮
        }
    }

    private static void WriteBackup(Dictionary<string, string> data)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(BackupFile)!);
            File.WriteAllText(BackupFile, JsonSerializer.Serialize(data));
        }
        catch
        {
            // 备份失败只影响异常退出后的还原，不影响调亮
        }
    }

    private static void DeleteBackup()
    {
        try
        {
            if (File.Exists(BackupFile))
            {
                File.Delete(BackupFile);
            }
        }
        catch
        {
            // 删除失败留到下次启动再处理
        }
    }

    private static byte[] ToBytes(ushort[] ramp)
    {
        var bytes = new byte[ramp.Length * 2];
        Buffer.BlockCopy(ramp, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private static ushort[] ToRamp(byte[] bytes)
    {
        var ramp = new ushort[bytes.Length / 2];
        Buffer.BlockCopy(bytes, 0, ramp, 0, bytes.Length);
        return ramp;
    }

    private static IntPtr OpenDevice(string device)
    {
        var hdc = NativeMethods.CreateDC("DISPLAY", device, null, IntPtr.Zero);
        return hdc != IntPtr.Zero ? hdc : NativeMethods.CreateDC(null, device, null, IntPtr.Zero);
    }

    private static List<string> DisplayDevices()
    {
        var devices = new List<string>();

        for (uint index = 0; ; index++)
        {
            var info = new DISPLAY_DEVICE { cb = System.Runtime.InteropServices.Marshal.SizeOf<DISPLAY_DEVICE>() };
            if (!NativeMethods.EnumDisplayDevices(null, index, ref info, 0)) break;

            if ((info.StateFlags & AttachedToDesktop) != 0 && !string.IsNullOrEmpty(info.DeviceName))
            {
                devices.Add(info.DeviceName);
            }
        }

        return devices;
    }
}
