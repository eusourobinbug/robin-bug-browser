using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace RobinBug.Browser.Services;

public static class WindowTheme
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Barra de título escura (Windows 10 20H1+ / 11) com a cor de fundo do Estilo Bug.</summary>
    public static void ApplyDark(Window w)
    {
        try
        {
            var hwnd = new WindowInteropHelper(w).EnsureHandle();
            var on = 1;
            DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
            var caption = 0x000F0907; // BGR de #07090F
            DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int)); // DWMWA_CAPTION_COLOR (Win11)
            var border = 0x003E2B22; // #222B3E
            DwmSetWindowAttribute(hwnd, 34, ref border, sizeof(int)); // DWMWA_BORDER_COLOR (Win11)
        }
        catch { }
    }
}
