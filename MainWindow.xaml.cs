using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using RegionLightOverlay.Models;
using RegionLightOverlay.Native;
using RegionLightOverlay.Overlay;
using RegionLightOverlay.Selection;
using RegionLightOverlay.Services;

namespace RegionLightOverlay;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<LightTarget> _targets = new();
    private readonly TargetStore _store = new();
    private readonly OverlayService _overlays = new();
    private readonly TrayIcon _tray;
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _statusTimer;
    private AppSettings _settings = new();
    private bool _allowExit;

    // 加载完成前不响应界面事件，否则会把还没装进列表的目标存成空配置
    private bool _loaded;

    public MainWindow()
    {
        InitializeComponent();

        _tray = new TrayIcon(this);

        // 拖动过程中不落盘，停手一会儿再写，避免高频 IO 又不丢最新亮度
        _saveTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(600)
        };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveTargets();
        };

        _statusTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(4)
        };
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            StatusHint.Visibility = Visibility.Collapsed;
        };

        // 曲线被夜间模式等外部因素改回去时，给用户一句说明
        GammaBrightness.ResetDetected += OnGammaReset;

        TargetList.ItemsSource = _targets;
        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    public void ShowPanel()
    {
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = _settings.PanelTopmost;
    }

    public void ExitFromTray()
    {
        _allowExit = true;
        Close();
        System.Windows.Application.Current.Shutdown();
    }

    public void PrepareExit()
    {
        _allowExit = true;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var loaded = _store.Load();
        if (loaded.Warning is { } warning)
        {
            System.Windows.MessageBox.Show(this, warning, "Region Light 提示",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        _settings = loaded.Settings;
        Topmost = _settings.PanelTopmost;
        TopmostToggle.IsChecked = _settings.PanelTopmost;

        foreach (var target in loaded.Targets)
        {
            if (target.Kind == TargetKind.Window)
            {
                var hwnd = WindowEnumerator.FindFor(target);
                target.WindowHandle = hwnd.ToInt64();
                // 没找到时保留目标，交给后台定时器在软件启动后自动接回
                target.IsOnline = hwnd != IntPtr.Zero;
            }

            _targets.Add(target);
            _overlays.Apply(target);
        }

        UpdateEmptyHint();
        _loaded = true;
    }

    private void AddFullScreen_Click(object sender, RoutedEventArgs e)
    {
        if (_targets.Any(t => t.Kind == TargetKind.FullScreen)) return;

        var target = new LightTarget
        {
            Kind = TargetKind.FullScreen,
            Name = "全屏"
        };

        _targets.Add(target);
        _overlays.Apply(target);
        UpdateEmptyHint();
        SaveTargets();
    }

    private void AddRegion_Click(object sender, RoutedEventArgs e)
    {
        Hide();

        var started = RegionSelector.Start(rect =>
        {
            Show();
            Activate();

            if (rect is not { } r) return;

            var target = new LightTarget
            {
                Kind = TargetKind.Region,
                Name = $"区域 {_targets.Count(t => t.Kind == TargetKind.Region) + 1}",
                Left = r.Left,
                Top = r.Top,
                Width = r.Width,
                Height = r.Height,
                ScreenWidth = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN),
                ScreenHeight = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN)
            };

            _targets.Add(target);
            _overlays.Apply(target);
            UpdateEmptyHint();
            SaveTargets();
        });

        if (!started)
        {
            Show();
        }
    }

    private void AddWindow_Click(object sender, RoutedEventArgs e)
    {
        var picker = new WindowPickerWindow { Owner = this };
        if (picker.ShowDialog() != true || picker.Selected is not { } info) return;

        if (_targets.Any(t => t.Kind == TargetKind.Window && t.WindowHandle == info.Handle.ToInt64()))
        {
            return;
        }

        var target = new LightTarget
        {
            Kind = TargetKind.Window,
            Name = info.Title,
            WindowHandle = info.Handle.ToInt64(),
            ProcessName = info.ProcessName,
            WindowTitle = info.Title,
            WindowClassName = info.ClassName
        };

        _targets.Add(target);
        _overlays.Apply(target);
        UpdateEmptyHint();
        SaveTargets();
    }

    private void BrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (sender is Slider { DataContext: LightTarget target })
        {
            target.Brightness = e.NewValue;
            _overlays.Apply(target);

            _saveTimer.Stop();
            _saveTimer.Start();
        }
    }

    private void RemoveTarget_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not LightTarget target) return;

        _overlays.Remove(target);
        _targets.Remove(target);
        UpdateEmptyHint();
        SaveTargets();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _saveTimer.Stop();
        SaveTargets();

        if (!_allowExit)
        {
            e.Cancel = true;
            Hide();

            // 收回托盘时释放整屏框选位图，避免常驻十几 MB
            LayeredSurface.ReleaseCache();

            // 首次收回托盘时提示一下，避免以为程序已退出
            if (!_settings.CloseHintShown)
            {
                _settings.CloseHintShown = true;
                SaveTargets();
                _tray.ShowCloseHint();
            }

            TrimWorkingSetLater();
            return;
        }

        _overlays.Dispose();
        _tray.Dispose();
    }

    private void TopmostToggle_Changed(object sender, RoutedEventArgs e)
    {
        // 加载过程中设置初始值也会触发这里，此时列表还是空的，不能落盘
        if (!_loaded) return;

        _settings.PanelTopmost = TopmostToggle.IsChecked == true;
        Topmost = _settings.PanelTopmost;
        SaveTargets();
    }

    private void OnGammaReset()
    {
        StatusHint.Text = "显示曲线被系统重置（夜间模式或显卡服务），已重新应用亮度";
        StatusHint.Visibility = Visibility.Visible;
        _statusTimer.Stop();
        _statusTimer.Start();
    }

    private void SaveTargets()
    {
        _store.Save(_targets, _settings);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void UpdateEmptyHint()
    {
        EmptyHint.Visibility = _targets.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void TrimWorkingSetLater()
    {
        // 等窗口隐藏和 WPF 收尾完成后再回收，否则会被立即重新拉回内存
        _ = Task.Run(async () =>
        {
            await Task.Delay(2500);
            NativeMethods.EmptyWorkingSet(NativeMethods.GetCurrentProcess());
        });
    }
}
