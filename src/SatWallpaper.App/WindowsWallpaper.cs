using System.Runtime.InteropServices;
using Microsoft.Win32;
using SatWallpaper.Core.Engine;
using SkiaSharp;

namespace SatWallpaper.App;

/// <summary>Sets the desktop wallpaper on the primary screen.</summary>
sealed class WindowsWallpaper : IWallpaperSink
{
    const uint SPI_SETDESKWALLPAPER = 0x14, SPIF_UPDATEINIFILE = 0x01, SPIF_SENDCHANGE = 0x02;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SystemParametersInfo(uint action, uint param, string pvParam, uint winIni);

    public (int Width, int Height, SKRectI WorkArea) Screen
    {
        get
        {
            // the process is per-monitor DPI aware, so these are physical pixels
            var s = System.Windows.Forms.Screen.PrimaryScreen!;
            var b = s.Bounds; var w = s.WorkingArea;
            return (b.Width, b.Height, new SKRectI(w.Left - b.Left, w.Top - b.Top, w.Right - b.Left, w.Bottom - b.Top));
        }
    }

    public void SetWallpaper(string path)
    {
        using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", writable: true))
        {
            k?.SetValue("WallpaperStyle", "10"); // fill
            k?.SetValue("TileWallpaper", "0");
        }
        if (!SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, path, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE))
            Log.Write("SystemParametersInfo failed: " + Marshal.GetLastWin32Error());
    }

    public void SetBlack(string dir)
    {
        var file = Path.Combine(dir, "black.png");
        if (!File.Exists(file))
        {
            using var bmp = new SKBitmap(64, 64);
            bmp.Erase(SKColors.Black);
            using var img = SKImage.FromBitmap(bmp);
            using var data = img.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(file, data.ToArray());
        }
        try { using var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors", true); k?.SetValue("Background", "0 0 0"); } catch (UnauthorizedAccessException) { }
        SetWallpaper(file);
    }
}
