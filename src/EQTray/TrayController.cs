using System.Drawing;
using System.IO;
using System.Windows;
using EQTray.Audio;
using WinForms = System.Windows.Forms;

namespace EQTray;

public sealed class TrayController : IDisposable
{
    private readonly AudioRouter _router;
    private readonly ThemeService _theme;
    private readonly WinForms.NotifyIcon _icon;
    private readonly WinForms.ToolStripMenuItem _powerItem;
    private readonly WinForms.ContextMenuStrip _menu;
    private readonly Icon? _darkActiveIcon;
    private readonly Icon? _darkBypassedIcon;
    private readonly Icon? _lightActiveIcon;
    private readonly Icon? _lightBypassedIcon;
    private bool _disposed;

    public TrayController(AudioRouter router, ThemeService theme, Action open, Action toggle,
        Action toggleRouting, Action showAbout, Action exit)
    {
        _router = router;
        _theme = theme;

        _darkActiveIcon = LoadIcon("tray-dark-active.ico");
        _darkBypassedIcon = LoadIcon("tray-dark-bypassed.ico");
        _lightActiveIcon = LoadIcon("tray-light-active.ico");
        _lightBypassedIcon = LoadIcon("tray-light-bypassed.ico");

        _menu = new WinForms.ContextMenuStrip();
        var openItem = new WinForms.ToolStripMenuItem("Open EQ Tray", null, (_, _) => open())
        {
            Font = new Font(
                System.Drawing.SystemFonts.MenuFont ?? System.Drawing.SystemFonts.DefaultFont,
                System.Drawing.FontStyle.Bold)
        };
        _powerItem = new WinForms.ToolStripMenuItem("Turn off EQ Tray", null, (_, _) => toggleRouting());
        var aboutItem = new WinForms.ToolStripMenuItem("About EQ Tray", null, (_, _) => showAbout());
        var exitItem = new WinForms.ToolStripMenuItem("Quit EQ Tray", null, (_, _) => exit());
        _menu.Items.Add(openItem);
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add(_powerItem);
        _menu.Items.Add(exitItem);
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add(aboutItem);
        _menu.Opening += (_, _) => Refresh();

        _icon = new WinForms.NotifyIcon
        {
            Icon = IconForState() ?? System.Drawing.SystemIcons.Application,
            Text = "EQ Tray",
            ContextMenuStrip = _menu,
            Visible = true
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left)
            {
                // A click opens the panel and the next click closes it again.
                Log.Info("Tray icon clicked");
                toggle();
            }
        };

        Refresh();
    }

    public void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        _powerItem.Text = _router.IsUserStopped ? "Turn on EQ Tray" : "Turn off EQ Tray";
        var icon = IconForState();
        if (icon is not null)
        {
            _icon.Icon = icon;
        }

        var text = "EQ Tray - " + _router.StatusText;
        _icon.Text = text.Length > 63 ? text[..63] : text;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _icon.Visible = false;
        _icon.Icon = null;
        _icon.Dispose();
        _menu.Dispose();
        _darkActiveIcon?.Dispose();
        _darkBypassedIcon?.Dispose();
        _lightActiveIcon?.Dispose();
        _lightBypassedIcon?.Dispose();
    }

    /// <summary>
    /// Green light while the DSP runs, red light when it is off.
    /// </summary>
    private Icon? IconForState()
    {
        var active = _router.State == RoutingState.Running && !_router.Bypass;
        return _theme.IsLight
            ? (active ? _lightActiveIcon : _lightBypassedIcon)
            : (active ? _darkActiveIcon : _darkBypassedIcon);
    }

    private static Icon? LoadIcon(string fileName)
    {
        try
        {
            var resource = Application.GetResourceStream(
                new Uri($"pack://application:,,,/Assets/{fileName}", UriKind.Absolute));
            if (resource is not null)
            {
                using var stream = resource.Stream;
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                memory.Position = 0;
                return new Icon(memory);
            }
        }
        catch
        {
            // Fall back to the standard application icon.
        }

        return null;
    }
}
