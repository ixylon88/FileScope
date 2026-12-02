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
    public static Image? Explorer => CreateImage(ReadIcon(() =>
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return Path.IsPathFullyQualified(windows) ? Icon.ExtractIcon(Path.Combine(windows, "explorer.exe"), 0, smallIcon: true) : null;
    }));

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
            return CreateImage(new DrawingImage(drawing), width: 28);
        }
    }

    internal static Image? FromStock(StockIconId id) => CreateImage(ReadStockIcon(id));

    private static BitmapSource? ReadStockIcon(StockIconId id) =>
        ReadIcon(() => SystemIcons.GetStockIcon(id, StockIconOptions.SmallIcon));

    private static BitmapSource? ReadIcon(Func<Icon?> load)
    {
        try
        {
            using var icon = load();
            return icon == null ? null
                : Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        }
        catch (Exception ex) when (ex is ExternalException or ArgumentException or IOException or NotSupportedException
            or TypeLoadException or UnauthorizedAccessException or InvalidOperationException or NotImplementedException)
        {
            return null;
        }
    }

    private static Image? CreateImage(ImageSource? source, double width = 16)
    {
        if (source == null) return null;
        source.Freeze();
        return new Image { Source = source, Width = width, Height = 16, IsHitTestVisible = false };
    }
}
