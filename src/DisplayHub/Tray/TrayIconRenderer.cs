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
        using var bitmap = new Bitmap(CanvasSize, CanvasSize, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        graphics.Clear(Color.Transparent);
        graphics.DrawImage(_brandLogo, new Rectangle(0, 0, CanvasSize, CanvasSize));

        if (remainingPercent is not null)
        {
            var text = Math.Clamp(remainingPercent.Value, 0, 100).ToString();
            using var badge = RoundedRectangle(new RectangleF(7, 35, 50, 24), 8);
            using var badgeBrush = new SolidBrush(Color.FromArgb(190, 7, 32, 74));
            graphics.FillPath(badgeBrush, badge);

            var fontSize = text.Length >= 3 ? 16f : 19f;
            using var font = CreateFont(fontSize);
            using var textBrush = new SolidBrush(Color.White);
            using var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap
            };
            graphics.DrawString(text, font, textBrush, new RectangleF(7, 34, 50, 25), format);
        }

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

    private static GraphicsPath RoundedRectangle(RectangleF rectangle, float radius)
    {
        var diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(rectangle.Left, rectangle.Top, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Top, diameter, diameter, 270, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rectangle.Left, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Font CreateFont(float size)
    {
        try
        {
            return new Font("Segoe UI Semibold", size, FontStyle.Bold, GraphicsUnit.Pixel);
        }
        catch (ArgumentException)
        {
            return new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);
}
