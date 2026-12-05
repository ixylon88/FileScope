using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Brushes = System.Windows.Media.Brushes;
using Image = System.Windows.Controls.Image;

namespace FileScope.Shared.Controls;

public static class FileMenuIcons
{
    public static Image? Explorer => CreateImage(ReadExecutableIcon(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")));

    public static Image? Move
    {
        get
        {
            var folder = ReadStockIcon(StockIconId.Folder);
            if (folder == null) return null;

            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
            {
                context.DrawImage(folder, new Rect(0, 2, 11, 11));
                context.DrawImage(folder, new Rect(17, 2, 11, 11));
                context.DrawGeometry(Brushes.SeaGreen, null, Geometry.Parse("M 10,6.5 H 14 V 4 L 18,7.5 14,11 V 8.5 H 10 Z"));
            }
            var source = new DrawingImage(drawing);
            source.Freeze();
            return CreateImage(source, width: 28);
        }
    }

    internal static Image? FromStock(StockIconId id) => CreateImage(ReadStockIcon(id));

    public static BitmapSource? ReadExecutableIcon(string? path) =>
        string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path) ? null
            : ReadIcon(() => Icon.ExtractIcon(path, 0, smallIcon: true));

    private static BitmapSource? ReadStockIcon(StockIconId id) =>
        ReadIcon(() => SystemIcons.GetStockIcon(id, StockIconOptions.SmallIcon));

    private static BitmapSource? ReadIcon(Func<Icon?> load)
    {
        try
        {
            using var icon = load();
            if (icon == null) return null;
            var source = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (Exception ex) when (ex is ExternalException or ArgumentException or IOException or NotSupportedException
            or TypeLoadException or UnauthorizedAccessException or InvalidOperationException or NotImplementedException)
        {
            return null;
        }
    }

    public static Image? CreateImage(ImageSource? source, double width = 16) => source == null ? null
        : new Image { Source = source, Width = width, Height = 16, IsHitTestVisible = false };
}
