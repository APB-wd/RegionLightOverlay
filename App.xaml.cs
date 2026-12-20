using System.Threading;
using System.Windows;
using RegionLightOverlay.Native;
using RegionLightOverlay.Overlay;
using RegionLightOverlay.Services;

namespace RegionLightOverlay;

public partial class App : System.Windows.Application
{
    private const string InstanceMutexName = @"Local\RegionLightOverlay.Instance";
    private const string ShowPanelEventName = @"Local\RegionLightOverlay.ShowPanel";

    private Mutex? _instanceMutex;
    private bool _ownsInstance;
    private EventWaitHandle? _showPanelSignal;
    private RegisteredWaitHandle? _showPanelWait;
    private MainWindow? _panel;

    protected override void OnStartup(StartupEventArgs e)
    {
        _instanceMutex = new Mutex(true, InstanceMutexName, out var ownsInstance);
        _ownsInstance = ownsInstance;

        if (!ownsInstance)
        {
            // 已有实例在运行：让它的面板显示出来，本进程直接退出，避免两个覆盖层互相采样卡死
            if (EventWaitHandle.TryOpenExisting(ShowPanelEventName, out var signal))
            {
                signal.Set();
                signal.Dispose();
            }

            Shutdown();
            return;
        }

        // UI 线程或后台线程崩溃时也尽量把显示曲线还原，避免屏幕停在调亮状态
        DispatcherUnhandledException += (_, args) =>
        {
            CrashLog(args.Exception);
            GammaBrightness.Restore();
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                CrashLog(exception);
            }

            GammaBrightness.Restore();
        };

        // 上次若是被强制结束，先按备份把显示曲线还原，再重新应用亮度
        GammaBrightness.RecoverLeftover();

        _showPanelSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowPanelEventName);
        _showPanelWait = ThreadPool.RegisterWaitForSingleObject(
            _showPanelSignal, OnShowPanelRequested, null, Timeout.Infinite, false);

        _panel = new MainWindow();
        MainWindow = _panel;
        _panel.Show();

        // 进程被强制结束前的兜底：把显示曲线还原，避免屏幕停留在调亮状态
        AppDomain.CurrentDomain.ProcessExit += (_, _) => GammaBrightness.Restore();

        base.OnStartup(e);
    }

    private void OnShowPanelRequested(object? state, bool timedOut)
    {
        if (timedOut || Dispatcher.HasShutdownStarted) return;

        Dispatcher.BeginInvoke(new Action(() => _panel?.ShowPanel()));
    }

    private static void CrashLog(Exception exception)
    {
        ErrorLog.Write(exception.ToString());
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _panel?.PrepareExit();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _showPanelWait?.Unregister(null);
        _showPanelSignal?.Dispose();

        if (_ownsInstance)
        {
            _instanceMutex?.ReleaseMutex();
        }

        _instanceMutex?.Dispose();
        GammaBrightness.Restore();
        Magnification.Uninitialize();
        base.OnExit(e);
    }
}
