using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using EQTray.Audio;
using EQTray.Models;

namespace EQTray;

public partial class FlyoutWindow : Window
{
    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly AudioRouter _router;
    private readonly ThemeService _theme;
    private readonly Action _toggleRouting;
    private readonly Action _exit;
    private bool _syncing;
    private bool _allowClose;
    private bool _hiding;
    private bool _closedByFocusLoss;
    private DateTime _menuClosedAt = DateTime.MinValue;
    private DateTime _hiddenAt = DateTime.MinValue;

    /// <summary>Moves the panel up from the taskbar when the flyout opens.</summary>
    private readonly TranslateTransform _slide = new();

    private DispatcherTimer? _timer;
    private DispatcherTimer? _trayCloseTimer;
    private DateTime _started;
    private TimeSpan _length;
    private TimeSpan _leadIn;
    private double _fromY;
    private double _toY;
    private double _fromOpacity;
    private double _toOpacity;
    private Action? _done;

    /// <summary>How far the panel travels. It matches the shadow margin, so nothing clips.</summary>
    private const double SlideDistance = 16;

    /// <summary>Height of the shared sliders / preset-tiles viewport.</summary>
    private const double SurfaceHeight = 228;
    private const double PageAnimationMs = 180;

    private readonly List<(AudioPreset Preset, Button Button)> _presetTiles = new();
    private int _surfacePage;
    private string? _activePresetName;
    private DispatcherTimer? _pageTimer;
    private DateTime _pageStarted;
    private double _pageFrom;
    private double _pageTo;

    private static readonly TimeSpan ShowDuration = TimeSpan.FromMilliseconds(340);
    private static readonly TimeSpan HideDuration = TimeSpan.FromMilliseconds(260);

    public FlyoutWindow(
        AppSettings settings,
        SettingsStore store,
        AudioRouter router,
        ThemeService theme,
        Action toggleRouting,
        Action exit)
    {
        InitializeComponent();
        _settings = settings;
        _store = store;
        _router = router;
        _theme = theme;
        _toggleRouting = toggleRouting;
        _exit = exit;
        Root.RenderTransform = _slide;

        _syncing = true;
        ClaritySlider.Value = settings.GetValue("Clarity");
        AmbienceSlider.Value = settings.GetValue("Ambience");
        SurroundSlider.Value = settings.GetValue("Surround Sound");
        DynamicSlider.Value = settings.GetValue("Dynamic Boost");
        BassSlider.Value = settings.GetValue("Bass Boost");
        DspToggle.IsChecked = !router.IsUserStopped;
        _syncing = false;

        WireSlider(ClaritySlider, "Clarity");
        WireSlider(AmbienceSlider, "Ambience");
        WireSlider(SurroundSlider, "Surround Sound");
        WireSlider(DynamicSlider, "Dynamic Boost");
        WireSlider(BassSlider, "Bass Boost");

        BuildPresetTiles();
        UpdateActivePreset();

        _router.StatusChanged += (_, _) => RefreshState();
        _router.BypassChanged += (_, _) => RefreshState();
        _theme.Changed += (_, _) => RefreshTheme();
        GearMenu.Closed += (_, _) => _menuClosedAt = DateTime.UtcNow;

        RefreshState();
    }

    public void ShowAndActivate()
    {
        if (!IsVisible)
        {
            Show();
        }

        // Clear the slide left over from the last hide, so the window is measured in place.
        ResetSlide();
        SetSurfacePage(0, animate: false);
        UpdateLayout();
        PositionWindow();
        PlayShowAnimation();
        Activate();

        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            SetForegroundWindow(handle);
        }

        RefreshState();
    }

    /// <summary>
    /// True when the panel just closed because it lost focus. A click on the tray icon closes
    /// the panel first and then reaches the tray, so that click must not open it again.
    /// </summary>
    public bool JustClosed()
    {
        return _closedByFocusLoss
               && (_hiding || (DateTime.UtcNow - _hiddenAt).TotalMilliseconds < 400);
    }

    /// <summary>Slides the panel away. Used when the tray icon is clicked again.</summary>
    public void HideAnimated()
    {
        // The tray icon is doing the close, so the waiting close is no longer needed.
        _trayCloseTimer?.Stop();

        if (!IsVisible)
        {
            return;
        }

        // The tray icon closed the panel on purpose, so the next click may open it again.
        _closedByFocusLoss = false;
        HideWithAnimation();
    }

    public void RefreshState()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(RefreshState));
            return;
        }

        var stopped = _router.IsUserStopped;
        _syncing = true;
        DspToggle.IsChecked = !stopped;
        _syncing = false;

        SlidersPanel.IsEnabled = !stopped;
        DspToggle.IsEnabled = true;
        SlidersPanel.Opacity = stopped ? 0.5 : 1;
        PresetTilesPage.IsEnabled = !stopped;
        PresetTilesPage.Opacity = stopped ? 0.5 : 1;
        PowerMenuText.Text = stopped ? "Turn on EQ Tray" : "Turn off EQ Tray";
        System.Windows.Automation.AutomationProperties.SetName(
            PowerMenuItem, stopped ? "Turn on EQ Tray" : "Turn off EQ Tray");
        StartupCheck.Visibility = StartupManager.IsEnabled() ? Visibility.Visible : Visibility.Collapsed;
        LevelMatchCheck.Visibility = _settings.LevelMatch ? Visibility.Visible : Visibility.Collapsed;

        UpdateStatus();
    }

    public void RefreshTheme()
    {
        UpdateStatus();
    }

    public void CloseForExit()
    {
        _allowClose = true;
        Close();
    }

    private void WireSlider(Slider slider, string key)
    {
        slider.ValueChanged += (_, e) =>
        {
            if (_syncing)
            {
                return;
            }

            var value = (int)Math.Round(e.NewValue);
            _settings.SetValue(key, value);
            _store.Save(_settings);
            _router.SetSlider(key, value);
        };

        slider.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                slider.Value = 0;
                e.Handled = true;
            }
        };

    }

    // ---------- presets ----------

    private void BuildPresetTiles()
    {
        PresetTilePanel.Children.Clear();
        _presetTiles.Clear();

        foreach (var preset in AudioPresetLibrary.All)
        {
            var glyph = new TextBlock
            {
                Text = preset.Glyph,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            glyph.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Control.Foreground))
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1)
            });

            // Plain system tooltip under the mouse pointer, the same bubble as the slider
            // icons. It shifts left only when the right screen edge would cut off the text.
            var tip = new ToolTip
            {
                Content = preset.Description
            };
            tip.Opened += (_, _) => KeepToolTipOnScreen(tip);

            var button = new Button
            {
                Style = (Style)FindResource("PresetTileStyle"),
                Tag = preset.Name,
                Content = glyph,
                ToolTip = tip
            };
            ToolTipService.SetInitialShowDelay(button, 250);
            ToolTipService.SetShowDuration(button, 12000);
            System.Windows.Automation.AutomationProperties.SetName(button, preset.Name);
            System.Windows.Automation.AutomationProperties.SetHelpText(button, preset.Description);
            var captured = preset;
            button.Click += (_, _) => ApplyPresetTile(captured);

            _presetTiles.Add((preset, button));
            PresetTilePanel.Children.Add(button);
        }
    }

    private static void KeepToolTipOnScreen(ToolTip tip)
    {
        if (!tip.IsOpen || tip.ActualWidth <= 0)
        {
            return;
        }

        var cursor = System.Windows.Forms.Cursor.Position;
        var area = System.Windows.Forms.Screen.FromPoint(cursor).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(tip);
        var right = tip.PointToScreen(new Point(tip.ActualWidth, 0)).X;
        var overflowRight = right - (area.Right - 4);
        if (overflowRight > 0)
        {
            tip.HorizontalOffset -= overflowRight / dpi.DpiScaleX;
        }

        var bottom = tip.PointToScreen(new Point(0, tip.ActualHeight)).Y;
        var overflowBottom = bottom - (area.Bottom - 4);
        if (overflowBottom > 0)
        {
            tip.VerticalOffset -= overflowBottom / dpi.DpiScaleY;
        }
    }

    private void ApplyPresetTile(AudioPreset preset)
    {
        ApplyPresetState(preset.Name, AudioPresetLibrary.CopyBands(preset));
    }

    // A preset tile changes only the hidden ten-band curve. The five sliders stay
    // where the user set them.
    private void ApplyPresetState(string name, double[] bands)
    {
        _settings.EqBands = bands;
        _settings.ActivePreset = name;
        _store.Save(_settings);

        _router.SetEqBands(_settings.EqBands);

        UpdateActivePreset();
    }

    private void UpdateActivePreset()
    {
        // Null means the saved curve does not match a preset tile (for example an
        // old custom curve from before the Custom tile was removed).
        var preset = AudioPresetLibrary.Find(_settings.ActivePreset)
                     ?? AudioPresetLibrary.FindByBands(_settings.EqBands);
        var name = preset?.Name ?? "";
        if (name != _settings.ActivePreset)
        {
            _settings.ActivePreset = name;
        }

        if (name == _activePresetName)
        {
            return;
        }

        _activePresetName = name;
        foreach (var (tilePreset, button) in _presetTiles)
        {
            button.Style = (Style)FindResource(preset is not null && ReferenceEquals(tilePreset, preset)
                ? "PresetTileStyleActive"
                : "PresetTileStyle");
        }
    }

    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0)
        {
            return;
        }

        if (e.Delta < 0)
        {
            if (_surfacePage == 0)
            {
                SetSurfacePage(1);
            }
        }
        else if (_surfacePage == 1)
        {
            SetSurfacePage(0);
        }

        // The wheel moves between the two pages; it does not change slider values.
        e.Handled = true;
    }

    private void SurfaceScrollButton_Click(object sender, RoutedEventArgs e)
    {
        SetSurfacePage(_surfacePage == 0 ? 1 : 0);
    }

    private void SetSurfacePage(int page, bool animate = true)
    {
        if (page != 0 && page != 1)
        {
            return;
        }

        _surfacePage = page;
        double target = page == 0 ? 0 : -SurfaceHeight;

        SlidersPanel.IsHitTestVisible = page == 0;
        PresetTilesPage.IsHitTestVisible = page == 1;
        ScrollDownGlyph.Visibility = page == 0 ? Visibility.Visible : Visibility.Collapsed;
        ScrollUpGlyph.Visibility = page == 1 ? Visibility.Visible : Visibility.Collapsed;
        string tip = page == 0 ? "Scroll down for presets" : "Back to the sliders";
        SurfaceScrollButton.ToolTip = tip;
        System.Windows.Automation.AutomationProperties.SetName(SurfaceScrollButton, tip);

        _pageTimer?.Stop();

        if (!animate || !SystemParameters.ClientAreaAnimation
            || Math.Abs(SurfaceShift.Y - target) < 0.5)
        {
            SurfaceShift.Y = target;
            return;
        }

        _pageFrom = SurfaceShift.Y;
        _pageTo = target;
        _pageStarted = DateTime.UtcNow;
        if (_pageTimer is null)
        {
            _pageTimer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(15)
            };
            _pageTimer.Tick += OnPageAnimationTick;
        }

        _pageTimer.Start();
    }

    private void OnPageAnimationTick(object? sender, EventArgs e)
    {
        var progress = Math.Clamp((DateTime.UtcNow - _pageStarted).TotalMilliseconds / PageAnimationMs, 0, 1);
        var eased = progress < 0.5
            ? 2 * progress * progress
            : 1 - Math.Pow(-2 * progress + 2, 2) / 2;
        SurfaceShift.Y = _pageFrom + (_pageTo - _pageFrom) * eased;

        if (progress < 1)
        {
            return;
        }

        _pageTimer?.Stop();
        SurfaceShift.Y = _pageTo;
    }

    private void DspToggle_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncing)
        {
            return;
        }

        if (_router.IsUserStopped)
        {
            _toggleRouting();
        }
    }

    private void DspToggle_Unchecked(object sender, RoutedEventArgs e)
    {
        if (_syncing)
        {
            return;
        }

        if (!_router.IsUserStopped)
        {
            _toggleRouting();
        }
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if ((DateTime.UtcNow - _menuClosedAt).TotalMilliseconds < 250)
        {
            return;
        }

        StartupCheck.Visibility = StartupManager.IsEnabled() ? Visibility.Visible : Visibility.Collapsed;
        FillOutputDevices();
        GearMenu.IsOpen = true;
    }

    private void FillOutputDevices()
    {
        OutputDevicesPanel.Children.Clear();
        var current = _settings.RealOutputDeviceName;
        var accent = (Brush)FindResource("AccentBrush");
        var textBrush = (Brush)FindResource("TextBrush");

        foreach (var device in DeviceManager.GetPlaybackDevices()
                     .Where(device => !DeviceManager.IsVirtualCable(device.Name)))
        {
            var selected = !string.IsNullOrWhiteSpace(current)
                           && (current.Contains(device.Name, StringComparison.OrdinalIgnoreCase)
                               || device.Name.Contains(current, StringComparison.OrdinalIgnoreCase));

            var button = new Button
            {
                Style = (Style)FindResource("MenuItemStyle"),
                ToolTip = device.Name
            };
            System.Windows.Automation.AutomationProperties.SetName(button, device.Name);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var check = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M1,5 L4,8 L9,1"),
                Stroke = accent,
                StrokeThickness = 1.7,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Width = 10,
                Height = 9,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = selected ? Visibility.Visible : Visibility.Collapsed
            };

            var text = new TextBlock
            {
                Text = device.Name,
                Foreground = textBrush,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(text, 1);

            grid.Children.Add(check);
            grid.Children.Add(text);
            button.Content = grid;
            button.Click += (_, _) => SelectOutputDevice(device.Name);
            OutputDevicesPanel.Children.Add(button);
        }
    }

    private void SelectOutputDevice(string name)
    {
        GearMenu.IsOpen = false;
        if (string.Equals(_settings.RealOutputDeviceName, name, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _ = _router.ChangeOutputAsync(name);
    }

    private void AboutMenuItem_Click(object sender, RoutedEventArgs e)
    {
        GearMenu.IsOpen = false;
        Hide();
        new AboutWindow().Show();
    }

    private bool _updateRunning;

    private async void UpdateMenuItem_Click(object sender, RoutedEventArgs e)
    {
        GearMenu.IsOpen = false;
        if (_updateRunning)
        {
            return;
        }

        _updateRunning = true;
        var current = UpdateService.CurrentVersionText;
        try
        {
            ReleaseInfo? release;
            try
            {
                release = await UpdateService.GetLatestReleaseAsync();
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                System.Windows.MessageBox.Show(this,
                    "Could not check for updates. Check the internet connection and try again.",
                    "EQ Tray", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (release is null)
            {
                System.Windows.MessageBox.Show(this,
                    "Could not read the latest release from GitHub.",
                    "EQ Tray", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (release.Version <= UpdateService.CurrentVersion)
            {
                System.Windows.MessageBox.Show(this,
                    $"EQ Tray {current} is the latest version.",
                    "EQ Tray", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var answer = System.Windows.MessageBox.Show(this,
                $"EQ Tray {release.VersionText} is available. You have version {current}.\n\n" +
                "Download and install it now? EQ Tray closes and starts again when the install is done.",
                "EQ Tray update", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }

            string installerPath;
            try
            {
                installerPath = await UpdateService.DownloadInstallerAsync(release);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                System.Windows.MessageBox.Show(this,
                    "The update could not be downloaded. Check the internet connection and try again.",
                    "EQ Tray", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var appPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(appPath))
            {
                System.Windows.MessageBox.Show(this,
                    "The update could not start because the EQ Tray program path was not found.",
                    "EQ Tray", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            Log.Info($"Updating EQ Tray {current} to {release.VersionText}");
            Hide();
            try
            {
                UpdateService.StartInstallerAndRestart(installerPath, appPath);
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                // The user cancelled the Windows permission prompt.
                Log.Info("Update cancelled at the Windows permission prompt");
                return;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                System.Windows.MessageBox.Show(
                    "The update could not start.",
                    "EQ Tray", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _exit();
        }
        finally
        {
            _updateRunning = false;
        }
    }

    private void StartupMenuItem_Click(object sender, RoutedEventArgs e)
    {
        GearMenu.IsOpen = false;
        try
        {
            StartupManager.SetEnabled(!StartupManager.IsEnabled());
        }
        catch
        {
            // Keep the menu state unchanged when the registry cannot be updated.
        }

        StartupCheck.Visibility = StartupManager.IsEnabled() ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LevelMatchMenuItem_Click(object sender, RoutedEventArgs e)
    {
        GearMenu.IsOpen = false;
        _router.LevelMatch = !_router.LevelMatch;
        LevelMatchCheck.Visibility = _router.LevelMatch ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PowerMenuItem_Click(object sender, RoutedEventArgs e)
    {
        GearMenu.IsOpen = false;
        _toggleRouting();
    }

    private void QuitMenuItem_Click(object sender, RoutedEventArgs e)
    {
        GearMenu.IsOpen = false;
        _exit();
    }

    private void UpdateStatus()
    {
        if (!IsLoaded && !IsVisible)
        {
            return;
        }

        StatusText.Text = _router.StatusText;

        var key = _router.State switch
        {
            RoutingState.Running => "SuccessBrush",
            RoutingState.Starting => "AccentBrush",
            RoutingState.CableMissing or RoutingState.Error or RoutingState.Stopped => "DangerBrush",
            _ => "SubtleBrush"
        };

        if (TryFindResource(key) is Brush brush)
        {
            StatusDot.Fill = brush;
        }
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        if (!IsVisible)
        {
            return;
        }

        if (GearMenu.IsOpen)
        {
            GearMenu.IsOpen = false;
            return;
        }

        // A click on the tray icon closes the panel through the tray code, not here.
        // Give that click a moment to arrive, so the panel does not close twice.
        if (CursorIsInNotificationArea())
        {
            WaitForTrayClick();
            return;
        }

        _closedByFocusLoss = true;
        HideWithAnimation();
    }

    /// <summary>True when the mouse is over the clock and tray icons of the taskbar.</summary>
    private bool CursorIsInNotificationArea()
    {
        var screen = System.Windows.Forms.Screen.PrimaryScreen;
        if (screen is null)
        {
            return false;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var cursor = System.Windows.Forms.Cursor.Position;
        var area = screen.WorkingArea;

        // The notification area is a wide strip at the right end of the taskbar.
        var width = (int)(360 * dpi.DpiScaleX);
        return cursor.X > screen.Bounds.Right - width && cursor.Y > area.Bottom;
    }

    /// <summary>
    /// Closes the panel after a short wait, unless the tray icon click closes it first.
    /// </summary>
    private void WaitForTrayClick()
    {
        if (_trayCloseTimer is null)
        {
            _trayCloseTimer = new DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = TimeSpan.FromMilliseconds(220)
            };
            _trayCloseTimer.Tick += (_, _) =>
            {
                _trayCloseTimer?.Stop();
                if (!IsVisible)
                {
                    return;
                }

                _closedByFocusLoss = true;
                HideWithAnimation();
            };
        }

        _trayCloseTimer.Stop();
        _trayCloseTimer.Start();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (GearMenu.IsOpen)
            {
                GearMenu.IsOpen = false;
            }
            else
            {
                HideWithAnimation();
            }

            e.Handled = true;
        }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnClosing(e);
    }

    private void ResetSlide()
    {
        EndAnimation(0, 1);
    }

    /// <summary>
    /// Slides the panel up from the taskbar with a fade, like the Windows flyouts.
    /// </summary>
    private void PlayShowAnimation()
    {
        _trayCloseTimer?.Stop();
        _hiding = false;
        _closedByFocusLoss = false;

        // Windows shows its flyouts without motion when the user turns animations off.
        if (!SystemParameters.ClientAreaAnimation)
        {
            EndAnimation(0, 1);
            return;
        }

        StartAnimation(SlideDistance, 0, 0, 1, ShowDuration, null);
    }

    /// <summary>Slides the panel back down, then hides the window.</summary>
    private void HideWithAnimation()
    {
        if (!IsVisible || _hiding)
        {
            return;
        }


        _hiddenAt = DateTime.UtcNow;

        if (!SystemParameters.ClientAreaAnimation)
        {
            Hide();
            return;
        }

        _hiding = true;
        StartAnimation(_slide.Y, SlideDistance, Root.Opacity, 0, HideDuration, () =>
        {
            // The panel may have been reopened while it was sliding down.
            if (!_hiding)
            {
                return;
            }

            _hiding = false;
            Hide();
        });
    }

    /// <summary>
    /// Moves the panel with a timer instead of a WPF animation, because the animation clock
    /// does not always run for a flyout window on every machine.
    /// </summary>
    private void StartAnimation(double fromY, double toY, double fromOpacity, double toOpacity,
        TimeSpan length, Action? done)
    {
        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(15)
            };
            _timer.Tick += OnAnimationTick;
        }

        _fromY = fromY;
        _toY = toY;
        _fromOpacity = fromOpacity;
        _toOpacity = toOpacity;
        _length = length;
        _started = DateTime.UtcNow;
        _done = done;

        // Hold the start state for a few frames, so the first paint of the window shows it
        // and the motion does not finish before the panel is on screen.
        _leadIn = length > TimeSpan.FromMilliseconds(60)
            ? TimeSpan.FromMilliseconds(40)
            : TimeSpan.Zero;

        ApplyAnimationPoint(0);
        _timer.Start();
    }

    private void OnAnimationTick(object? sender, EventArgs e)
    {
        var elapsed = (DateTime.UtcNow - _started - _leadIn).TotalMilliseconds;
        var progress = _length.TotalMilliseconds <= 0 ? 1 : elapsed / _length.TotalMilliseconds;
        progress = Math.Clamp(progress, 0, 1);
        ApplyAnimationPoint(progress);

        if (progress < 1)
        {
            return;
        }

        _timer?.Stop();

        // Take the callback first: EndAnimation clears it.
        var done = _done;
        EndAnimation(_toY, _toOpacity);
        done?.Invoke();
    }

    private void ApplyAnimationPoint(double progress)
    {
        // Moving up eases out, moving down eases in, like the Windows flyouts.
        var eased = _toY <= _fromY
            ? 1 - Math.Pow(1 - progress, 3)
            : progress * progress * progress;

        // The fade runs evenly for the whole time, so the panel fades in and out slowly.
        var fade = progress;

        _slide.Y = _fromY + (_toY - _fromY) * eased;
        Root.Opacity = _fromOpacity + (_toOpacity - _fromOpacity) * fade;
    }

    private void EndAnimation(double y, double opacity)
    {
        _timer?.Stop();
        _done = null;
        _slide.Y = y;
        Root.Opacity = opacity;
    }

    private void PositionWindow()
    {
        var screen = System.Windows.Forms.Screen.PrimaryScreen;
        if (screen is null)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var area = screen.WorkingArea;

        // Windows puts its own flyouts 12 DIP from the taskbar and the screen edge.
        const double edgeGap = 12;

        // The window has a transparent margin around the panel for its shadow, so measure
        // where the panel really sits inside the window and place that edge on the gap.
        var panel = Root.TranslatePoint(new Point(0, 0), this);
        var panelRight = panel.X + Root.ActualWidth;
        var panelBottom = panel.Y + Root.ActualHeight;

        var left = area.Right / dpi.DpiScaleX - edgeGap - panelRight;
        var top = area.Bottom / dpi.DpiScaleY - edgeGap - panelBottom;

        var virtualLeft = SystemParameters.VirtualScreenLeft;
        var virtualTop = SystemParameters.VirtualScreenTop;
        var virtualWidth = SystemParameters.VirtualScreenWidth;
        var virtualHeight = SystemParameters.VirtualScreenHeight;

        Left = Math.Clamp(left, virtualLeft, virtualLeft + virtualWidth - Width);
        Top = Math.Clamp(top, virtualTop, virtualTop + virtualHeight - ActualHeight);
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
