using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Atoll.Assets;

public static class AtollIcon
{
    public static Icon CreateTrayIcon()
    {
        using var bmp = RenderLogoBitmap(32);
        var hIcon = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(hIcon).Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    public static ImageSource CreateWindowIcon()
    {
        using var bmp = RenderLogoBitmap(64);
        var hBmp = bmp.GetHbitmap();
        try
        {
            var src = Imaging.CreateBitmapSourceFromHBitmap(
                hBmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        finally
        {
            DeleteObject(hBmp);
        }
    }

    private static Bitmap RenderLogoBitmap(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(System.Drawing.Color.Transparent);

        var pad = size * 0.06f;
        var w = size - pad * 2;
        var r = size * 0.24f;

        using var bgPath = CreateRoundedRect(pad, pad, w, w, r);
        using var bgBrush = new SolidBrush(System.Drawing.Color.FromArgb(255, 10, 10, 12));
        using var rimPen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(60, 255, 255, 255), Math.Max(1f, size * 0.03f));
        g.FillPath(bgBrush, bgPath);
        g.DrawPath(rimPen, bgPath);

        var cx = size / 2f;
        var cy = size / 2f;
        var outer = size * 0.30f;
        var inner = size * 0.14f;
        using var ring = new GraphicsPath(FillMode.Alternate);
        ring.AddEllipse(cx - outer, cy - outer, outer * 2, outer * 2);
        ring.AddEllipse(cx - inner, cy - inner, inner * 2, inner * 2);
        using var ringBrush = new SolidBrush(System.Drawing.Color.White);
        g.FillPath(ringBrush, ring);

        return bmp;
    }

    private static GraphicsPath CreateRoundedRect(float x, float y, float w, float h, float r)
    {
        var path = new GraphicsPath();
        var d = r * 2;
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteObject(IntPtr hObject);
}
