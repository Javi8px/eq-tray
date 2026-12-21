# Shared helpers for the manual screenshots: Win32 window rectangle, mouse clicks, UIA lookup.
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

Add-Type -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class Win
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    public delegate bool Callback(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern IntPtr FindWindow(string cls, string name);
    [DllImport("user32.dll")] public static extern bool EnumWindows(Callback cb, IntPtr lParam);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder text, int count);

    public static IntPtr FindByTitle(string want)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) =>
        {
            if (!IsWindowVisible(h)) return true;
            var title = new System.Text.StringBuilder(128);
            GetWindowText(h, title, 128);
            if (title.ToString() != want) return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    public static IntPtr FindPanel(uint pid)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) =>
        {
            uint p;
            GetWindowThreadProcessId(h, out p);
            if (p != pid || !IsWindowVisible(h)) return true;
            var title = new System.Text.StringBuilder(64);
            GetWindowText(h, title, 64);
            if (title.ToString() != "EQ Tray") return true;
            RECT r;
            GetWindowRect(h, out r);
            if (r.Right - r.Left < 200) return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        return found;
    }
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);

    public static void Click(int x, int y, bool right)
    {
        SetCursorPos(x, y);
        mouse_event(right ? 0x0008u : 0x0002u, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(50);
        mouse_event(right ? 0x0010u : 0x0004u, 0, 0, 0, UIntPtr.Zero);
    }

    public static void Capture(int left, int top, int width, int height, string path)
    {
        using (var bitmap = new Bitmap(width, height))
        {
            using (var g = Graphics.FromImage(bitmap))
            {
                g.CopyFromScreen(left, top, 0, 0, new Size(width, height));
            }
            bitmap.Save(path, ImageFormat.Png);
        }
    }
}
'@ -ReferencedAssemblies System.Drawing

function Get-PanelHandle {
    $proc = Get-Process -Name EQTray -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $proc) { return [IntPtr]::Zero }
    return [Win]::FindPanel([uint32]$proc.Id)
}

function Get-PanelRect {
    $handle = Get-PanelHandle
    if ($handle -eq [IntPtr]::Zero) { return $null }
    $r = New-Object Win+RECT
    if (-not [Win]::GetWindowRect($handle, [ref]$r)) { return $null }
    return $r
}

function Get-TrayButtons {
    $tray = [Win]::FindWindow("Shell_TrayWnd", $null)
    if ($tray -eq [IntPtr]::Zero) { return @() }
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($tray)
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Button)
    $found = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    $list = @()
    foreach ($item in $found) {
        $rect = $item.Current.BoundingRectangle
        $list += [pscustomobject]@{
            Name = $item.Current.Name
            X    = [int]$rect.X
            Y    = [int]$rect.Y
            W    = [int]$rect.Width
            H    = [int]$rect.Height
            Elem = $item
        }
    }
    return $list
}

function Get-SquareCrop {
    param([int]$Side = 440)

    $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $rect = Get-PanelRect
    if (-not $rect) { throw "EQ Tray panel not found" }

    $visibleLeft = $rect.Left + 16
    $visibleRight = $rect.Right - 16

    $right = [Math]::Min($screen.Right, $visibleRight + 24)
    $left = $right - $Side
    if ($left -gt ($visibleLeft - 6)) {
        $left = $visibleLeft - 6
        $right = $left + $Side
    }
    $bottom = $screen.Bottom
    $top = $bottom - $Side

    if ($rect.Top -lt $top -or $rect.Bottom -gt $bottom) {
        throw "Panel does not fit the square crop: window $($rect.Left),$($rect.Top),$($rect.Right),$($rect.Bottom)"
    }

    return [pscustomobject]@{ Left = $left; Top = $top; Side = $Side }
}

function Save-SquareShot {
    param([string]$Path, [int]$Side = 440)

    $crop = Get-SquareCrop -Side $Side
    [Win]::Capture($crop.Left, $crop.Top, $crop.Side, $crop.Side, $Path)
    Write-Output ("saved " + $Path + "  from " + $crop.Left + "," + $crop.Top + " size " + $crop.Side)
}
