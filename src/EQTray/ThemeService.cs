using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace EQTray;

/// <summary>
/// Builds the flyout palette from the live Windows settings: app theme, accent colour,
/// "show accent colour on taskbar", and classic shell colours. Theme tools that write
/// these registry values are picked up by the WM_SETTINGCHANGE hook and by a slow poll.
/// </summary>
public sealed class ThemeService
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string DwmKey = @"Software\Microsoft\Windows\DWM";
    private const string ExplorerAccentKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";
    private const string ClassicColorsKey = @"Control Panel\Colors";

    private static readonly Color DefaultAccent = Color.FromRgb(0xFE, 0x7E, 0x34);
    private static readonly Color DarkPanel = Color.FromRgb(0x1C, 0x1C, 0x1C);
    private static readonly Color LightPanel = Color.FromRgb(0xF3, 0xF3, 0xF3);
    private static readonly Color DarkText = Color.FromRgb(0xF5, 0xF5, 0xF5);
    private static readonly Color LightText = Color.FromRgb(0x1A, 0x1A, 0x1A);

    private HwndSource? _source;
    private DispatcherTimer? _pollTimer;
    private bool _usingClassicWindow;
    private string _signature = string.Empty;
    private string _shellSample = string.Empty;
    private bool _refreshQueued;

    public bool IsLight { get; private set; }
    public bool AccentOnTaskbar { get; private set; }
    public bool TransparencyEnabled { get; private set; } = true;
    public Color AccentColor { get; private set; } = DefaultAccent;
    public Color WindowTint { get; private set; } = DarkPanel;

    public event EventHandler? Changed;

    public void Refresh()
    {
        var before = _signature;
        Load();
        ApplyBrushes();
        if (!string.Equals(before, _signature, StringComparison.Ordinal))
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Attach(Window window)
    {
        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            _source = HwndSource.FromHwnd(handle);
            _source?.AddHook(WndProc);
        }
        catch
        {
            // Live updates also come from the poll timer.
        }

        _pollTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(3), DispatcherPriority.Background,
            (_, _) => Refresh(), window.Dispatcher);
        _pollTimer.Start();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case 0x001A: // WM_SETTINGCHANGE
            case 0x031A: // WM_THEMECHANGED
            case 0x0320: // WM_DWMCOLORIZATIONCOLORCHANGED
            case 0x0321: // WM_DWMCOMPOSITIONCHANGED
                QueueRefresh();
                break;
        }

        return IntPtr.Zero;
    }

    private void QueueRefresh()
    {
        if (_refreshQueued)
        {
            return;
        }

        _refreshQueued = true;
        var dispatcher = Application.Current?.Dispatcher;
        dispatcher?.BeginInvoke(new Action(() =>
        {
            _refreshQueued = false;
            Refresh();
        }), DispatcherPriority.Background);
    }

    private void Load()
    {
        IsLight = ReadInt(PersonalizeKey, "AppsUseLightTheme", 0) != 0;
        AccentOnTaskbar = ReadInt(PersonalizeKey, "ColorPrevalence", 0) != 0;
        TransparencyEnabled = ReadInt(PersonalizeKey, "EnableTransparency", 1) != 0;

        // Prefer the real taskbar colour. It follows the shell, including black
        // taskbars, accent-coloured taskbars and tune tools that write no registry value.
        if (TrySampleShell(out var shell, out var shellIsLight))
        {
            WindowTint = shell;
            IsLight = shellIsLight;
            _usingClassicWindow = false;
            _shellSample = $"{shell.R},{shell.G},{shell.B}";
        }
        else
        {
            _shellSample = string.Empty;

            // A theme tool that patches the classic shell window colour should carry over.
            _usingClassicWindow = TryReadRgb(ClassicColorsKey, "Window", out var classicWindow)
                                  && IsUsableWindowColor(classicWindow, IsLight);
            WindowTint = _usingClassicWindow ? classicWindow : IsLight ? LightPanel : DarkPanel;

            // Some tweak tools patch the window colour but not the mode. If the patched
            // colour is clearly dark, respect it so the panel still matches the shell.
            if (WindowTint != DarkPanel && WindowTint != LightPanel)
            {
                IsLight = Luma(WindowTint) > 0.5;
            }
        }

        // The light/dark choice decides which accent tint Windows uses for text and controls.
        AccentColor = ReadAccent(IsLight);
        _signature = BuildSignature();
    }

    private static bool TrySampleShell(out Color color, out bool isLight)
    {
        color = default;
        isLight = false;
        try
        {
            var screen = System.Windows.Forms.Screen.PrimaryScreen;
            if (screen is null)
            {
                return false;
            }

            var bounds = screen.Bounds;
            var work = screen.WorkingArea;
            int left, top, width, height;
            if (work.Bottom < bounds.Bottom)
            {
                left = bounds.Left;
                top = work.Bottom;
                width = bounds.Width;
                height = bounds.Bottom - work.Bottom;
            }
            else if (work.Top > bounds.Top)
            {
                left = bounds.Left;
                top = bounds.Top;
                width = bounds.Width;
                height = work.Top - bounds.Top;
            }
            else if (work.Left > bounds.Left)
            {
                left = bounds.Left;
                top = bounds.Top;
                width = work.Left - bounds.Left;
                height = bounds.Height;
            }
            else if (work.Right < bounds.Right)
            {
                left = work.Right;
                top = bounds.Top;
                width = bounds.Right - work.Right;
                height = bounds.Height;
            }
            else
            {
                return false;
            }

            if (width < 8 || height < 8)
            {
                return false;
            }

            using var bitmap = new System.Drawing.Bitmap(width, height);
            using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            {
                graphics.CopyFromScreen(left, top, 0, 0, new System.Drawing.Size(width, height));
            }

            var buckets = new Dictionary<int, (int Count, long R, long G, long B)>();
            var stepX = Math.Max(4, width / 200);
            var stepY = Math.Max(2, height / 16);
            for (var y = 2; y < height - 2; y += stepY)
            {
                for (var x = 2; x < width - 2; x += stepX)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    var key = ((pixel.R >> 4) << 8) | ((pixel.G >> 4) << 4) | (pixel.B >> 4);
                    buckets[key] = buckets.TryGetValue(key, out var old)
                        ? (old.Count + 1, old.R + pixel.R, old.G + pixel.G, old.B + pixel.B)
                        : (1, pixel.R, pixel.G, pixel.B);
                }
            }

            if (buckets.Count == 0)
            {
                return false;
            }

            var best = buckets.Values.OrderByDescending(bucket => bucket.Count).First();
            if (best.Count < 4)
            {
                return false;
            }

            color = Color.FromRgb(
                (byte)(best.R / best.Count),
                (byte)(best.G / best.Count),
                (byte)(best.B / best.Count));
            isLight = Luma(color) > 0.5;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void ApplyBrushes()
    {
        var text = IsLight ? LightText : DarkText;
        // Only trust the classic WindowText value when the classic window colour was
        // actually used. In normal dark mode WindowText is still black.
        if (_usingClassicWindow
            && TryReadRgb(ClassicColorsKey, "WindowText", out var classicText)
            && Contrast(classicText, WindowTint) >= 3.0)
        {
            text = classicText;
        }

        var panel = WindowTint;
        var menu = IsLight ? Mix(panel, Colors.White, 0.85) : Mix(panel, Colors.White, 0.055);
        var hover = Mix(panel, text, 0.10);
        var border = AccentOnTaskbar ? Mix(panel, AccentColor, 0.30) : Mix(panel, text, 0.14);
        var track = Mix(panel, text, 0.55);
        var divider = Mix(panel, text, 0.09);
        var subtle = WithAlpha(text, 0.66);
        var accentHover = IsLight ? Mix(AccentColor, Colors.Black, 0.12) : Mix(AccentColor, Colors.White, 0.13);

        SetBrush("PanelBrush", panel);
        SetBrush("MenuBrush", menu);
        SetBrush("BorderBrush", border);
        SetBrush("TextBrush", text);
        SetBrush("SubtleBrush", subtle);
        SetBrush("TrackBrush", track);
        SetBrush("HoverBrush", hover);
        SetBrush("DividerBrush", divider);
        SetBrush("AccentBrush", AccentColor);
        SetBrush("AccentHoverBrush", accentHover);
        SetBrush("KnobBrush", Colors.White);
        // The ring around the slider ball: white on a light panel and grey on a dark one,
        // the same as the Windows volume slider.
        SetBrush("HaloBrush", IsLight ? Colors.White : Mix(panel, text, 0.27));
        SetBrush("HaloEdgeBrush", IsLight ? Mix(panel, text, 0.10) : Mix(panel, text, 0.26));
        SetBrush("SuccessBrush", Color.FromRgb(0x4C, 0xC3, 0x8A));
        SetBrush("DangerBrush", IsLight ? Color.FromRgb(0xC4, 0x2B, 0x1C) : Color.FromRgb(0xFF, 0x6B, 0x6B));
    }

    private static void SetBrush(string key, Color color)
    {
        var application = Application.Current;
        if (application is null)
        {
            return;
        }

        application.Resources[key] = new SolidColorBrush(color);
    }

    private Color ReadAccent(bool isLight)
    {
        // Windows keeps eight tints of the chosen accent. In dark mode the shell paints
        // text and controls with the second tint (#FE7E34 for the default orange), not with
        // the base accent that the colour tiles show.
        if (!isLight && TryReadAccentPalette(1, out var soft))
        {
            return soft;
        }

        if (TryReadBgr(DwmKey, "AccentColor", out var accent))
        {
            return accent;
        }

        if (TryReadBgr(ExplorerAccentKey, "AccentColorMenu", out accent))
        {
            return accent;
        }

        if (TryReadBgr(ExplorerAccentKey, "StartColorMenu", out accent))
        {
            return accent;
        }

        if (TryReadRgb(ClassicColorsKey, "Highlight", out accent))
        {
            return accent;
        }

        return DefaultAccent;
    }

    private static bool TryReadAccentPalette(int index, out Color color)
    {
        color = default;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(ExplorerAccentKey);
            if (key?.GetValue("AccentPalette") is not byte[] palette || palette.Length < (index + 1) * 4)
            {
                return false;
            }

            var offset = index * 4;
            color = Color.FromRgb(palette[offset], palette[offset + 1], palette[offset + 2]);
            return color.R + color.G + color.B > 0;
        }
        catch
        {
            return false;
        }
    }

    private string BuildSignature()
    {
        var parts = new List<string>
        {
            _shellSample,
            ReadInt(PersonalizeKey, "AppsUseLightTheme", 0).ToString(),
            ReadInt(PersonalizeKey, "ColorPrevalence", 0).ToString(),
            ReadInt(PersonalizeKey, "EnableTransparency", 1).ToString(),
            ReadRaw(DwmKey, "AccentColor"),
            ReadRaw(DwmKey, "ColorizationColor"),
            ReadRaw(ExplorerAccentKey, "AccentColorMenu"),
            ReadRaw(ExplorerAccentKey, "AccentPalette"),
            ReadRaw(ExplorerAccentKey, "StartColorMenu"),
            ReadRaw(ClassicColorsKey, "Window"),
            ReadRaw(ClassicColorsKey, "WindowText"),
            ReadRaw(ClassicColorsKey, "Highlight")
        };
        return string.Join("|", parts);
    }

    private static string ReadRaw(string path, string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            var value = key?.GetValue(name);
            return value switch
            {
                null => string.Empty,
                int i => i.ToString(),
                uint u => u.ToString(),
                byte[] bytes => Convert.ToHexString(bytes),
                _ => value.ToString() ?? string.Empty
            };
        }
        catch
        {
            return string.Empty;
        }
    }

    private static int ReadInt(string path, string name, int fallback)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            var value = key?.GetValue(name);
            return value switch
            {
                int i => i,
                uint u => unchecked((int)u),
                long l => unchecked((int)l),
                string s when int.TryParse(s, out var parsed) => parsed,
                _ => fallback
            };
        }
        catch
        {
            return fallback;
        }
    }

    private static bool TryReadBgr(string path, string name, out Color color)
    {
        color = default;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            if (key?.GetValue(name) is not { } value)
            {
                return false;
            }

            uint raw = value switch
            {
                int i => unchecked((uint)i),
                uint u => u,
                byte[] bytes when bytes.Length >= 4 => BitConverter.ToUInt32(bytes, 0),
                _ when uint.TryParse(value.ToString(), out var parsed) => parsed,
                _ => 0u
            };

            if ((raw & 0x00FFFFFF) == 0)
            {
                return false;
            }

            color = Color.FromRgb((byte)(raw & 0xFF), (byte)((raw >> 8) & 0xFF), (byte)((raw >> 16) & 0xFF));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryReadRgb(string path, string name, out Color color)
    {
        color = default;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            if (key?.GetValue(name) is not string text)
            {
                return false;
            }

            var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3
                || !int.TryParse(parts[0], out var r)
                || !int.TryParse(parts[1], out var g)
                || !int.TryParse(parts[2], out var b))
            {
                return false;
            }

            color = Color.FromRgb((byte)Math.Clamp(r, 0, 255), (byte)Math.Clamp(g, 0, 255), (byte)Math.Clamp(b, 0, 255));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsUsableWindowColor(Color color, bool isLight)
    {
        var luma = Luma(color);
        return isLight ? luma > 0.55 : luma < 0.4;
    }

    private static double Luma(Color color)
    {
        return (0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B) / 255.0;
    }

    private static double Contrast(Color a, Color b)
    {
        var la = Luma(a) + 0.05;
        var lb = Luma(b) + 0.05;
        return Math.Max(la, lb) / Math.Min(la, lb);
    }

    private static Color Mix(Color from, Color to, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromRgb(
            (byte)Math.Round(from.R + (to.R - from.R) * amount),
            (byte)Math.Round(from.G + (to.G - from.G) * amount),
            (byte)Math.Round(from.B + (to.B - from.B) * amount));
    }

    private static Color WithAlpha(Color color, double alpha)
    {
        return Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), color.R, color.G, color.B);
    }
}
