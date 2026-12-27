using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace YzyfBot.Core.Agent
{
    /// <summary>
    /// Screenshot module: Win32 BitBlt with PrintWindow fallback.
    /// Pure .NET 4.8 - no external dependencies.
    /// </summary>
    public class ScreenshotModule
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetDesktopWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindowDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int w, int h, IntPtr hdcSrc, int xSrc, int ySrc, int rop);

        [DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, int nFlags);

        private const int SRCCOPY = 0x00CC0020;
        private const int PW_RENDERFULLCONTENT = 0x00000002;

        public async Task<string> CaptureAsync()
        {
            return await Task.Run(() =>
            {
                try
                {
                    var hwnd = GetDesktopWindow();
                    var hdcSrc = GetWindowDC(hwnd);
                    if (hdcSrc == IntPtr.Zero) return "Failed to get window DC.";

                    var screen = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                    var bmp = new Bitmap(screen.Width, screen.Height, PixelFormat.Format32bppArgb);
                    var g = Graphics.FromImage(bmp);
                    var hdcDest = g.GetHdc();

                    // Try BitBlt first
                    var ok = BitBlt(hdcDest, 0, 0, screen.Width, screen.Height, hdcSrc, 0, 0, SRCCOPY);

                    g.ReleaseHdc(hdcDest);
                    ReleaseDC(hwnd, hdcSrc);

                    if (!ok)
                    {
                        // Fallback: PrintWindow
                        g = Graphics.FromImage(bmp);
                        hdcDest = g.GetHdc();
                        PrintWindow(hwnd, hdcDest, PW_RENDERFULLCONTENT);
                        g.ReleaseHdc(hdcDest);
                    }

                    g.Dispose();
                    // Return base64 PNG directly for vision-model input
                    using var ms = new System.IO.MemoryStream();
                    bmp.Save(ms, ImageFormat.Png);
                    bmp.Dispose();
                    return Convert.ToBase64String(ms.ToArray());
                }
                catch (Exception ex) { return $"ERROR:{ex.Message}"; }
            });
        }
    }
}
