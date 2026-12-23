using Microsoft.UI;
using Microsoft.UI.Windowing;
using System.Runtime.InteropServices;
using WinColor = Windows.UI.Color;

namespace PingCodeDownloader;

internal sealed partial class MainWindow
{
    private AppWindowTitleBar? caption;
    private Size lastCaptionSize;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Keep the normal resizable Form, caption buttons, system menu and snap handling.
        // AppWindow supplies the drag area across the top, above all interactive content.
        try {
            if (AppWindowTitleBar.IsCustomizationSupported()) {
                var id = Win32Interop.GetWindowIdFromWindow(Handle);
                var bar = AppWindow.GetFromWindowId(id)?.TitleBar;
                if (bar != null) {
                    bar.ExtendsContentIntoTitleBar = true;
                    caption = bar;
                }
            }
        } catch (Exception ex) when (ex is COMException or NotSupportedException or InvalidOperationException) {
            // A host without title bar customization keeps the standard system frame.
            caption = null;
        }
        UpdateTitleBar();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        caption = null;
        base.OnHandleDestroyed(e);
    }

    private void UpdateTitleBar()
    {
        if (!IsHandleCreated) return;
        const int useImmersiveDarkMode = 20;
        int dark = theme.Dark ? 1 : 0;
        DwmSetWindowAttribute(Handle, useImmersiveDarkMode, ref dark, sizeof(int));
        if (caption == null || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;

        // Only color the glyphs and their background. Windows still handles hover,
        // pressed states, contrast themes and the close button's warning color.
        bool contrast = SystemInformation.HighContrast;
        caption.ButtonBackgroundColor = contrast ? null : Colors.Transparent;
        caption.ButtonInactiveBackgroundColor = contrast ? null : Colors.Transparent;
        caption.ButtonForegroundColor = contrast ? null :
            theme.Dark ? Colors.White : WinColor.FromArgb(255, 28, 28, 31);
        caption.ButtonInactiveForegroundColor = contrast ? null :
            theme.Dark ? WinColor.FromArgb(255, 205, 208, 214) : WinColor.FromArgb(255, 84, 81, 78);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        UpdateWindowBounds();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        UpdateWindowBounds();
        FitInterface();
    }

    private void UpdateWindowBounds()
    {
        var workArea = Screen.FromControl(this).WorkingArea;
        MinimumSize = new Size(Math.Min(workArea.Width, LogicalToDeviceUnits(750)),
                               Math.Min(workArea.Height, LogicalToDeviceUnits(535)));
        if (WindowState == FormWindowState.Normal && (Width > workArea.Width || Height > workArea.Height)) {
            int width = Math.Min(Width, workArea.Width), height = Math.Min(Height, workArea.Height);
            SetBounds(Math.Clamp(Left, workArea.Left, workArea.Right - width),
                      Math.Clamp(Top, workArea.Top, workArea.Bottom - height), width, height);
        }
        if (classic && caption != null) Padding = new Padding(0, caption.Height, 0, 0);
    }

    // Native caption metrics are in physical pixels. Only shrink the web content
    // when the work area cannot fit the layout below the system buttons.
    private void FitInterface()
    {
        if (classic || Disposing || IsDisposed || WindowState == FormWindowState.Minimized ||
            surface is not { IsDisposed: false, CoreWebView2: not null } browser) return;
        var area = browser.ClientSize;
        if (area.Width <= 0 || area.Height <= 0) return;
        double dpi = DeviceDpi / 96.0;
        double top = Math.Max(32 * dpi, caption?.Height ?? 0);
        double right = Math.Max(144 * dpi, caption?.RightInset ?? 0);
        double scale = Math.Min(area.Width / 726.0, (area.Height - top) / 490.0);
        double zoom = Math.Clamp(scale / dpi, 0.25, 1);
        if (Math.Abs(browser.ZoomFactor - zoom) > 0.001) browser.ZoomFactor = zoom;
        if (!pageReady) return;

        var size = new Size((int)Math.Ceiling(right / (dpi * zoom)), (int)Math.Ceiling(top / (dpi * zoom)));
        if (lastCaptionSize == size) return;
        lastCaptionSize = size;
        ToPage(new { type = "frame", right = size.Width, top = size.Height });
    }
}
