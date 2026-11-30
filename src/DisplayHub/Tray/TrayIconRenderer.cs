using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CodexBridge.Tray;

public sealed class TrayIconRenderer : IDisposable
{
    private const int CanvasSize = 64;
    private readonly Bitmap _brandLogo = LoadBrandLogo();

    public Icon Render(int? remainingPercent)
    {
        _ = remainingPercent;
        using var bitmap = new Bitmap(CanvasSize, CanvasSize, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(Color.Transparent);
        graphics.DrawImage(_brandLogo, new Rectangle(0, 0, CanvasSize, CanvasSize));

        using var iconBitmap = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var iconGraphics = Graphics.FromImage(iconBitmap))
        {
            iconGraphics.CompositingQuality = CompositingQuality.HighQuality;
            iconGraphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            iconGraphics.SmoothingMode = SmoothingMode.AntiAlias;
            iconGraphics.DrawImage(bitmap, new Rectangle(0, 0, 32, 32));
        }

        var handle = iconBitmap.GetHicon();
        try
        {
            using var source = Icon.FromHandle(handle);
            return (Icon)source.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    public void Dispose() => _brandLogo.Dispose();

    private static Bitmap LoadBrandLogo()
    {
        var resource = System.Windows.Application.GetResourceStream(
            new Uri("pack://application:,,,/Assets/EchoMelonCod.png", UriKind.Absolute)) ??
            throw new InvalidOperationException("找不到 EchoMelonCod Logo 资源。");
        using var stream = resource.Stream;
        using var image = Image.FromStream(stream);
        return new Bitmap(image);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);
}
