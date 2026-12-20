using RegionLightOverlay.Native;

namespace RegionLightOverlay.Overlay;

internal sealed class TargetOverlay : IDisposable
{
    private readonly DimOverlay _dim = new();
    private readonly BrightOverlay _bright = new();

    private RECT _rect;
    private double _brightness = 1;
    private bool _gammaHandles = true;
    private bool _hasState;

    public void Apply(RECT rect, double brightness, bool gammaHandles)
    {
        brightness = Math.Clamp(brightness, 0, 2);

        if (_hasState && rect.Equals(_rect) &&
            Math.Abs(brightness - _brightness) < 0.0001 &&
            gammaHandles == _gammaHandles)
        {
            return;
        }

        _rect = rect;
        _brightness = brightness;
        _gammaHandles = gammaHandles;
        _hasState = true;

        // 提亮已由显卡曲线接管，或本来就无需处理
        if (rect.IsEmpty || Math.Abs(brightness - 1) < 0.001 || (brightness > 1 && gammaHandles))
        {
            _dim.Hide();
            _bright.Hide();
            return;
        }

        if (brightness < 1)
        {
            _bright.Hide();
            _dim.Show(rect, brightness);
            return;
        }

        _dim.Hide();
        _bright.Show(rect, brightness);
    }

    public void Dispose()
    {
        _dim.Dispose();
        _bright.Dispose();
    }
}
