using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using RegionLightOverlay.Native;
using RegionLightOverlay.Services;

namespace RegionLightOverlay.Models;

internal sealed class TargetStore
{
    private const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _directory;

    public TargetStore()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RegionLightOverlay"))
    {
    }

    // 测试时指定独立目录，避免碰真实配置
    internal TargetStore(string directory)
    {
        _directory = directory;
    }

    private string FilePath => Path.Combine(_directory, "targets.json");

    internal sealed class LoadResult
    {
        public List<LightTarget> Targets { get; init; } = new();
        public AppSettings Settings { get; init; } = new();
        public string? Warning { get; init; }
    }

    private sealed class ConfigFile
    {
        public int Version { get; set; } = CurrentVersion;
        public AppSettings Settings { get; set; } = new();
        public List<LightTarget> Targets { get; set; } = new();
    }

    public LoadResult Load()
    {
        if (!File.Exists(FilePath)) return new LoadResult();

        string json;
        try
        {
            json = File.ReadAllText(FilePath);
        }
        catch (Exception ex)
        {
            return new LoadResult { Warning = $"配置文件读取失败：{ex.Message}" };
        }

        if (string.IsNullOrWhiteSpace(json)) return new LoadResult();

        try
        {
            // 旧版本直接存的是目标数组，继续兼容读取
            if (json.TrimStart().StartsWith('['))
            {
                var legacy = JsonSerializer.Deserialize<List<LightTarget>>(json, Options);
                return new LoadResult { Targets = Normalize(legacy) };
            }

            var file = JsonSerializer.Deserialize<ConfigFile>(json, Options);
            if (file == null) return new LoadResult();

            if (file.Version > CurrentVersion)
            {
                return new LoadResult
                {
                    Warning = $"配置由更新版本的程序写入（版本 {file.Version}），本次不加载，以免覆盖。"
                };
            }

            return new LoadResult { Targets = Normalize(file.Targets), Settings = file.Settings ?? new AppSettings() };
        }
        catch (JsonException)
        {
            // 保留坏文件，别让下一次保存把它覆盖成空
            var backup = Quarantine();
            return new LoadResult
            {
                Warning = backup == null
                    ? "配置文件已损坏，本次以空配置启动。"
                    : $"配置文件已损坏，已备份为 {backup}，本次以空配置启动。"
            };
        }
    }

    public void Save(IEnumerable<LightTarget> targets, AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(_directory);

            var file = new ConfigFile
            {
                Version = CurrentVersion,
                Settings = settings,
                Targets = targets.ToList()
            };
            var json = JsonSerializer.Serialize(file, Options);
            var temp = FilePath + ".tmp";

            File.WriteAllText(temp, json);

            // 先写临时文件再替换，写一半中断也不会破坏原配置
            if (File.Exists(FilePath))
            {
                File.Replace(temp, FilePath, null);
            }
            else
            {
                File.Move(temp, FilePath);
            }
        }
        catch (Exception ex)
        {
            // 保存失败要说清楚，否则用户会以为设置已经存下了
            ErrorLog.Write($"保存配置失败：{ex}");
        }
    }

    internal static List<LightTarget> Normalize(List<LightTarget>? targets)
    {
        var result = new List<LightTarget>();
        if (targets == null) return result;

        var hasFullScreen = false;

        foreach (var target in targets)
        {
            if (string.IsNullOrWhiteSpace(target.Id))
            {
                target.Id = Guid.NewGuid().ToString("N");
            }

            target.Brightness = Math.Clamp(target.Brightness, 0, 200);

            if (target.Kind == TargetKind.Region)
            {
                // 尺寸非法就直接丢弃，别让 FitToScreen 把它兜成 1×1 的小区域
                if (target.Width <= 0 || target.Height <= 0)
                {
                    continue;
                }

                FitToScreen(target);
            }

            if (target.Kind == TargetKind.Window && string.IsNullOrWhiteSpace(target.ProcessName))
            {
                continue;
            }

            if (target.Kind == TargetKind.FullScreen)
            {
                // 全屏提亮共用一条显示曲线，重复条目只会互相抢占，保留一个
                if (hasFullScreen) continue;

                hasFullScreen = true;
                target.Name = "全屏";
            }

            if (string.IsNullOrWhiteSpace(target.Name))
            {
                target.Name = "目标";
            }

            result.Add(target);
        }

        return result;
    }

    // 换分辨率、缩放或拔插显示器后，把旧的物理像素矩形按比例缩放并钳制回可视范围
    private static void FitToScreen(LightTarget target)
    {
        var left = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        var top = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        var width = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
        var height = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);
        if (width <= 0 || height <= 0) return;

        if (target.ScreenWidth > 0 && target.ScreenHeight > 0 &&
            (target.ScreenWidth != width || target.ScreenHeight != height))
        {
            var scaleX = width / (double)target.ScreenWidth;
            var scaleY = height / (double)target.ScreenHeight;

            target.Left = (int)Math.Round(target.Left * scaleX);
            target.Top = (int)Math.Round(target.Top * scaleY);
            target.Width = (int)Math.Round(target.Width * scaleX);
            target.Height = (int)Math.Round(target.Height * scaleY);
        }

        target.Left = Math.Clamp(target.Left, left, left + width - 1);
        target.Top = Math.Clamp(target.Top, top, top + height - 1);
        target.Width = Math.Clamp(target.Width, 1, left + width - target.Left);
        target.Height = Math.Clamp(target.Height, 1, top + height - target.Top);
    }

    private string? Quarantine()
    {
        try
        {
            var name = $"targets.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json";
            File.Move(FilePath, Path.Combine(_directory, name), true);
            return name;
        }
        catch
        {
            return null;
        }
    }
}
