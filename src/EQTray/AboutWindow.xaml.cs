using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace EQTray;

/// <summary>
/// Small popup with what EQ Tray does, the VB-Cable credit and the author.
/// </summary>
public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();

        var version = typeof(App).Assembly.GetName().Version;
        var versionText = version is null ? "1.2.2" : version.Build > 0 ? version.ToString(3) : version.ToString(2);
        VersionText.Text = $"Version {versionText}";

        Loaded += (_, _) => PositionWindow();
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

        // Same margins as the flyout: the window has a shadow margin around the panel.
        const double shadowMargin = 16;
        const double edgeGap = 12;

        Left = area.Right / dpi.DpiScaleX - Width + (shadowMargin - edgeGap);
        Top = area.Bottom / dpi.DpiScaleY - ActualHeight + (shadowMargin - edgeGap);
    }

    private bool _shown;
    private bool _closeQueued;

    private void Window_Activated(object? sender, EventArgs e)
    {
        _shown = true;
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        // Close on a click outside, but only after the popup had focus itself. The close
        // is queued because closing from this event re-enters it while the window shuts down.
        if (!_shown || _closeQueued)
        {
            return;
        }

        _closeQueued = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                Close();
            }
            catch
            {
                // Already closing.
            }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void VbCable_Click(object sender, RoutedEventArgs e)
    {
        OpenUrl("https://vb-audio.com/Cable/");
    }

    private void Author_Click(object sender, RoutedEventArgs e)
    {
        OpenUrl("https://github.com/javi8px");
    }

    private void Donate_Click(object sender, RoutedEventArgs e)
    {
        OpenUrl("https://ko-fi.com/javi8");
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Opening a link must never throw.
        }
    }
}
