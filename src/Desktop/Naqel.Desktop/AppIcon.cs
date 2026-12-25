using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Naqel.Desktop;

/// <summary>
/// Naqel's icon, drawn rather than shipped as a file, as the web UI's logo (<c>assets/logo.svg</c>) is: three
/// transfers filling up, on a rounded tile.
/// </summary>
internal static class AppIcon
{
    // The logo's own square, 30 on a side, and its colours: the tile, what's transferred and what's left
    private const double Side = 30;
    private static readonly SolidColorBrush Tile = new(Color.FromRgb(0x06, 0x34, 0x3A));
    private static readonly SolidColorBrush Transferred = new(Color.FromRgb(0x4C, 0xE0, 0xCB));
    private static readonly SolidColorBrush Left = new(Color.FromRgb(0x1F, 0x58, 0x5E));

    public static Bitmap Render(int size)
    {
        var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext())
        using (context.PushTransform(Matrix.CreateScale(size / Side, size / Side)))
        {
            context.DrawRectangle(Tile, null, new RoundedRect(new Rect(0, 0, Side, Side), 7));
            Bar(Left, x: 19.4, y: 13.2, width: 4.6);
            Bar(Left, x: 13.4, y: 18.9, width: 10.6);
            Bar(Transferred, x: 6, y: 7.5, width: 18);
            Bar(Transferred, x: 6, y: 13.2, width: 12);
            Bar(Transferred, x: 6, y: 18.9, width: 6);

            void Bar(SolidColorBrush brush, double x, double y, double width) =>
                context.DrawRectangle(brush, null, new RoundedRect(new Rect(x, y, width, 3.6), 1));
        }
        return bitmap;
    }

    public static WindowIcon Create() => new(Render(64));
}
