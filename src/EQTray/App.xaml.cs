using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using EQTray.Audio;
using EQTray.Models;

namespace EQTray;

public partial class App : Application
{
    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private Thread? _showListener;
    private volatile bool _exiting;

    private AppSettings _settings = null!;
    private SettingsStore _store = null!;
    private ThemeService _theme = null!;
    private AudioRouter _router = null!;
    private TrayController _tray = null!;
    private FlyoutWindow _flyout = null!;
    private DateTime _lastToggleAt = DateTime.MinValue;
    private HwndSource? _powerSource;
    private static bool _startLogged;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                LogException(exception);
            }
        };
        DispatcherUnhandledException += (_, args) => LogException(args.Exception);

        if (e.Args.Any(arg => arg.Equals("--restore", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                RestoreHelper.RestoreSavedDefaultDevice();
            }
            catch
            {
                // Uninstall-time cleanup is best effort.
            }

            try
            {
                RestoreHelper.RestoreHiddenCableEndpoints();
            }
            catch
            {
                // Uninstall-time cleanup is best effort.
            }

            Shutdown(0);
            return;
        }

        if (e.Args.Any(arg => arg.Equals("--audio-info", StringComparison.OrdinalIgnoreCase)))
        {
            WriteAudioInfo();
            Shutdown(0);
            return;
        }

        if (e.Args.Any(arg => arg.Equals("--theme-info", StringComparison.OrdinalIgnoreCase)))
        {
            WriteThemeInfo();
            Shutdown(0);
            return;
        }

        if (e.Args.Any(arg => arg.Equals("--rename-cable", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var store = new SettingsStore();
                var settings = store.Load();
                var cableId = PolicyConfig.FindCableInputEndpointId(settings.CableEndpointId);
                if (cableId is not null)
                {
                    settings.CableEndpointId = cableId;
                    store.Save(settings);
                    PolicyConfig.RenameRenderEndpoint(cableId, PolicyConfig.EqTrayCableName);

                    // Setup runs as admin, so the spare cable endpoints can be hidden here.
                    foreach (var id in PolicyConfig.HideUnusedCableEndpoints(cableId))
                    {
                        if (!settings.HiddenCableEndpointIds.Contains(id, StringComparer.OrdinalIgnoreCase))
                        {
                            settings.HiddenCableEndpointIds.Add(id);
                        }
                    }

                    store.Save(settings);
                }
            }
            catch
            {
                // Naming is cosmetic; never fail setup or exit because of it.
            }

            Shutdown(0);
            return;
        }

        var minimized = e.Args.Any(arg => arg.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        var preview = e.Args.Any(arg => arg.Equals("--preview", StringComparison.OrdinalIgnoreCase));

        _mutex = new Mutex(true, @"Local\EQTray.SingleInstance", out var createdNew);
        if (!createdNew)
        {
            try
            {
                EventWaitHandle.OpenExisting(@"Local\EQTray.ShowFlyout").Set();
            }
            catch
            {
                // The other instance is still starting; nothing else to do.
            }

            _mutex.Dispose();
            _mutex = null;
            Shutdown(0);
            return;
        }

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\EQTray.ShowFlyout");
        _showListener = new Thread(() =>
        {
            while (!_exiting)
            {
                if (_showEvent.WaitOne(500) && !_exiting)
                {
                    Dispatcher.BeginInvoke(new Action(ShowFlyout));
                }
            }
        })
        {
            IsBackground = true,
            Name = "EQTray.ShowListener"
        };
        _showListener.Start();

        var versionInfo = typeof(App).Assembly.GetName().Version;
        var version = versionInfo is null ? "1.2.4" : versionInfo.Build > 0 ? versionInfo.ToString(3) : versionInfo.ToString(2);
        _startLogged = true;
        Log.Info($"EQ Tray {version} started (pid {Environment.ProcessId}, args '{string.Join(' ', e.Args)}')");

        // High priority keeps the WinMM audio buffers fed when the CPU is busy.
        try
        {
            using var self = Process.GetCurrentProcess();
            self.PriorityClass = ProcessPriorityClass.High;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }

        _store = new SettingsStore();
        _settings = _store.Load();

        _theme = new ThemeService();
        _theme.Refresh();

        _router = new AudioRouter(_settings, _store);
        _router.RecoverPreviousDefault();
        _router.PrepareCableEndpoint();
        InputGuard.EnsureMicrophoneDefault(_settings, _store);

        _tray = new TrayController(_router, _theme, ShowFlyout, ToggleFlyout, ToggleRouting, ShowAbout, ExitApp);
        _flyout = new FlyoutWindow(_settings, _store, _router, _theme, ToggleRouting, ExitApp);

        _theme.Attach(_flyout);
        _theme.Changed += (_, _) =>
        {
            _tray.Refresh();
            _flyout.RefreshTheme();
        };

        _router.StatusChanged += (_, _) => OnRouterChanged();
        _router.BypassChanged += (_, _) => OnRouterChanged();
        AttachPowerListener();

        AppDomain.CurrentDomain.ProcessExit += (_, _) => SafeStop();
        SessionEnding += (_, _) => SafeStop();

        _tray.Refresh();

        if (_settings.RoutingEnabled)
        {
            // At logon the audio devices may not be ready yet, so retry for a while.
            _ = _router.StartWithRetryAsync();
        }

        if (!minimized || preview)
        {
            ShowFlyout();
        }
    }

    /// <summary>
    /// Watches sleep and wake. Windows resets the audio streams on resume, so routing
    /// is paused before sleep and started again after wake. The flyout window receives
    /// the power messages, so no extra window is created and nothing shows in the taskbar.
    /// </summary>
    private void AttachPowerListener()
    {
        try
        {
            var handle = new WindowInteropHelper(_flyout).EnsureHandle();
            _powerSource = HwndSource.FromHwnd(handle);
            _powerSource?.AddHook(PowerWndProc);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private IntPtr PowerWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmPowerBroadcast = 0x0218;
        if (msg != WmPowerBroadcast)
        {
            return IntPtr.Zero;
        }

        var mode = wParam.ToInt32();
        switch (mode)
        {
            case 0x0004: // PBT_APMSUSPEND
                Log.Info("System suspend: pausing audio routing");
                _router.PauseForSystemSuspend();
                break;
            case 0x0012: // PBT_APMRESUMEAUTOMATIC
            case 0x0007: // PBT_APMRESUMESUSPEND
                Log.Info($"System resume ({mode}): restarting audio routing");
                _ = _router.ResumeFromSystemSuspendAsync();
                break;
        }

        return IntPtr.Zero;
    }

    private void ShowAbout()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(ShowAbout));
            return;
        }

        try
        {
            if (_flyout is { IsVisible: true })
            {
                _flyout.Hide();
            }

            var about = new AboutWindow();
            about.Show();
            about.Activate();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private void ShowFlyout()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(ShowFlyout));
            return;
        }

        if (_exiting)
        {
            return;
        }

        // Clicking the tray icon while the panel is open closes the panel through the focus
        // change. Do not open it again on that same click.
        if (_flyout.JustClosed())
        {
            return;
        }

        _flyout.ShowAndActivate();
        _tray.Refresh();
    }

    /// <summary>
    /// Tray icon click: opens the panel, or slides it away when it is already open.
    /// </summary>
    private void ToggleFlyout()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(ToggleFlyout));
            return;
        }

        if (_exiting)
        {
            return;
        }

        // A fast double tap sends two clicks. Treat it as one click, so the panel does
        // not close and open again in the same moment.
        if ((DateTime.UtcNow - _lastToggleAt).TotalMilliseconds < 300)
        {
            Log.Info("Tray toggle: second click of a double tap, ignored");
            return;
        }

        _lastToggleAt = DateTime.UtcNow;

        if (_flyout.IsVisible)
        {
            Log.Info("Tray toggle: panel is open, closing it");
            _flyout.HideAnimated();
            return;
        }

        // The click may have closed the panel through the focus change just before it
        // reached the tray icon. Do not open it again on that same click.
        if (_flyout.JustClosed())
        {
            Log.Info("Tray toggle: click that closed the panel, ignored");
            return;
        }

        Log.Info("Tray toggle: panel is closed, opening it");
        _flyout.ShowAndActivate();
        _tray.Refresh();
    }

    private async void ToggleRouting()
    {
        try
        {
            if (_router.IsUserStopped)
            {
                await _router.StartAsync();
            }
            else
            {
                _router.Suspend();
            }
        }
        catch
        {
            // AudioRouter reports its own errors through StatusText.
        }

        _flyout.RefreshState();
        _tray.Refresh();
    }

    private void OnRouterChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(OnRouterChanged));
            return;
        }

        _flyout.RefreshState();
        _tray.Refresh();
    }

    private void ExitApp()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;

        try
        {
            _router.StopForExit();
        }
        catch
        {
            // Never block shutdown.
        }

        try
        {
            _tray.Dispose();
        }
        catch
        {
            // Never block shutdown.
        }

        try
        {
            _flyout.CloseForExit();
        }
        catch
        {
            // Never block shutdown.
        }

        try
        {
            _showEvent?.Set();
        }
        catch
        {
            // The listener is going away.
        }

        try
        {
            _mutex?.ReleaseMutex();
        }
        catch
        {
            // Not owned (second instance) or already released.
        }

        Shutdown(0);
    }

    private void SafeStop()
    {
        try
        {
            _router?.StopForExit();
        }
        catch
        {
            // Shutting down.
        }
    }

    private static void WriteAudioInfo()
    {
        try
        {
            var lines = new List<string>();
            foreach (var endpoint in PolicyConfig.GetRenderEndpoints())
            {
                lines.Add($"render|{endpoint.Name}|{endpoint.Id}");
            }

            foreach (var device in DeviceManager.GetPlaybackDevices())
            {
                lines.Add($"playback|{device.Index}|{device.Name}|{device.Channels}ch");
            }

            foreach (var device in DeviceManager.GetRecordingDevices())
            {
                lines.Add($"capture|{device.Index}|{device.Name}");
            }

            var defaultId = PolicyConfig.GetDefaultRenderEndpointId();
            lines.Add("default-id|" + defaultId);
            lines.Add("default-name|" + (defaultId is null ? null : PolicyConfig.GetRenderEndpointName(defaultId)));
            foreach (var endpoint in PolicyConfig.GetCaptureEndpoints())
            {
                lines.Add($"capture-endpoint|{endpoint.Name}|{endpoint.Id}");
            }

            var defaultInputId = PolicyConfig.GetDefaultCaptureEndpointId();
            var defaultInputName = PolicyConfig.GetCaptureEndpoints()
                .FirstOrDefault(endpoint => string.Equals(endpoint.Id, defaultInputId, StringComparison.OrdinalIgnoreCase))
                .Name;
            lines.Add("default-input-id|" + defaultInputId);
            lines.Add("default-input|" + defaultInputName);
            lines.Add("cable-input-id|" + PolicyConfig.FindCableInputEndpointId());
            lines.Add("wave-default|" + DeviceManager.GetDefaultPlaybackName());
            if (!string.IsNullOrWhiteSpace(defaultId))
            {
                // Safe check: set the already-default device again.
                lines.Add("test-set-same|" + PolicyConfig.SetDefaultRender(defaultId));
            }
            File.WriteAllLines(Path.Combine(Path.GetTempPath(), "EQTray-audio-info.txt"), lines);
        }
        catch (Exception ex)
        {
            LogException(ex);
        }
    }

    private static void WriteThemeInfo()
    {
        try
        {
            var theme = new ThemeService();
            theme.Refresh();
            var lines = new List<string>
            {
                "accent|" + theme.AccentColor,
                "tint|" + theme.WindowTint,
                "light|" + theme.IsLight,
                "accent-on-taskbar|" + theme.AccentOnTaskbar,
                "socket|" + BrushColor("HaloBrush"),
                "track|" + BrushColor("TrackBrush")
            };

            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                       @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent"))
            {
                if (key?.GetValue("AccentPalette") is byte[] palette)
                {
                    lines.Add("palette-length|" + palette.Length);
                    for (var i = 0; i + 3 < palette.Length; i += 4)
                    {
                        lines.Add($"palette{i / 4}|#{palette[i]:X2}{palette[i + 1]:X2}{palette[i + 2]:X2}");
                    }
                }
            }

            File.WriteAllLines(Path.Combine(Path.GetTempPath(), "EQTray-theme-info.txt"), lines);
        }
        catch (Exception ex)
        {
            LogException(ex);
        }
    }

    private static string BrushColor(string key)
    {
        return Application.Current?.Resources[key] is System.Windows.Media.SolidColorBrush brush
            ? brush.Color.ToString()
            : "none";
    }

    private static void LogException(Exception exception)
    {
        Log.Error(exception);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _exiting = true;
        SafeStop();
        try
        {
            _powerSource?.RemoveHook(PowerWndProc);
            _powerSource = null;
        }
        catch
        {
            // Shutting down.
        }
        if (_startLogged)
        {
            Log.Info("EQ Tray stopped");
        }
        try
        {
            _tray?.Dispose();
        }
        catch
        {
            // Shutting down.
        }

        _showEvent?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
