using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Naqel.Desktop;

/// <summary>
/// Naqel's icon, drawn rather than shipped as a file: an arrow into a tray, on a rounded square.
/// </summary>
internal static class AppIcon
{
    public static readonly Color Accent = Color.FromRgb(0x1F, 0x6F, 0xEB);

    public static Bitmap Render(int size)
    {
        var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext())
        {
            var scale = size / 64.0;
            using (context.PushTransform(Matrix.CreateScale(scale, scale)))
            {
                context.DrawRectangle(new SolidColorBrush(Accent), null, new RoundedRect(new Rect(2, 2, 60, 60), 14));
                var white = new Pen(Brushes.White, 6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                context.DrawLine(white, new Point(32, 13), new Point(32, 38));
                context.DrawGeometry(null, white, Geometry.Parse("M 21,28 L 32,39 L 43,28"));
                context.DrawGeometry(null, white, Geometry.Parse("M 15,40 L 15,49 L 49,49 L 49,40"));
            }
        }
        return bitmap;
    }

    public static WindowIcon Create() => new(Render(64));
}
