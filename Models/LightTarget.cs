using System.ComponentModel;
using System.Text.Json.Serialization;
using RegionLightOverlay.Native;

namespace RegionLightOverlay.Models;

public enum TargetKind
{
    // 数值要固定住：配置若被写成数字，含义不会随后续调整顺序而改变
    Region = 0,
    Window = 1,
    FullScreen = 2
}

public sealed class LightTarget : INotifyPropertyChanged
{
    private bool _isOnline = true;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public TargetKind Kind { get; set; }
    public string Name { get; set; } = "";
    public double Brightness { get; set; } = 100;
    public int Left { get; set; }
    public int Top { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string ProcessName { get; set; } = "";
    public string WindowTitle { get; set; } = "";
    public string WindowClassName { get; set; } = "";

    // 记录框选时的虚拟屏幕尺寸，换分辨率或缩放后按比例还原
    public int ScreenWidth { get; set; }
    public int ScreenHeight { get; set; }

    [JsonIgnore]
    public long WindowHandle { get; set; }

    [JsonIgnore]
    public bool IsOnline
    {
        get => _isOnline;
        set
        {
            if (_isOnline == value) return;

            _isOnline = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsOnline)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusText)));
        }
    }

    [JsonIgnore]
    public string StatusText => Kind == TargetKind.Window && !_isOnline ? "未找到" : "";

    [JsonIgnore]
    public string KindLabel => Kind switch
    {
        TargetKind.Region => "区域",
        TargetKind.Window => "窗口",
        _ => "全屏"
    };

    internal RECT Bounds => new(Left, Top, Left + Width, Top + Height);

    public event PropertyChangedEventHandler? PropertyChanged;
}
