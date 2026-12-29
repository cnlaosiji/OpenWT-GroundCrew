// SPDX-License-Identifier: GPL-3.0-only
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;

namespace Wop;

sealed partial class Shell
{
    const string WebColorKey = "WEBVIEW2_DEFAULT_BACKGROUND_COLOR";
    const string WebColor = "FF0D131A";
    bool ownsWebColor;

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    static extern int DwmSetWindowAttribute(nint window, int attribute, in uint value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyCaption(SystemParameters.HighContrast);
        SystemParameters.StaticPropertyChanged += CaptionSettingsChanged;

        // The native controller may paint once before WPF applies its property.
        // Scope the early color hint to this process and only during creation.
        web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(13, 19, 26);
        if (Environment.GetEnvironmentVariable(WebColorKey) == null)
        {
            Environment.SetEnvironmentVariable(WebColorKey, WebColor, EnvironmentVariableTarget.Process);
            ownsWebColor = true;
            web.CoreWebView2InitializationCompleted += CaptionWebReady;
        }
    }

    void CaptionWebReady(object? sender, CoreWebView2InitializationCompletedEventArgs e)
    {
        web.CoreWebView2InitializationCompleted -= CaptionWebReady;
        ReleaseWebColor();
    }

    void ReleaseWebColor()
    {
        if (ownsWebColor && Environment.GetEnvironmentVariable(WebColorKey) == WebColor)
            Environment.SetEnvironmentVariable(WebColorKey, null, EnvironmentVariableTarget.Process);
        ownsWebColor = false;
    }

    void CaptionSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast) || string.IsNullOrEmpty(e.PropertyName))
            ApplyCaption(SystemParameters.HighContrast);
    }

    void ApplyCaption(bool highContrast)
    {
        nint hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0 || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return;
        // DWM uses COLORREF (00BBGGRR). Leave all frame geometry and hit testing to Windows.
        void Set(int attribute, uint value) => _ = DwmSetWindowAttribute(hwnd, attribute, in value, sizeof(uint));
        try
        {
            Set(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18985) ? 20 : 19, highContrast ? 0u : 1u);
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
            const uint systemDefault = 0xffffffff;
            Set(35, highContrast ? systemDefault : 0x001a130d); // #0d131a
            Set(36, highContrast ? systemDefault : 0x00f6eee6); // #e6eef6
            Set(34, highContrast ? systemDefault : 0x003c2e22); // #222e3c
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    protected override void OnClosed(EventArgs e)
    {
        SystemParameters.StaticPropertyChanged -= CaptionSettingsChanged;
        if (ownsWebColor) web.CoreWebView2InitializationCompleted -= CaptionWebReady;
        ReleaseWebColor();
        base.OnClosed(e);
    }
}
