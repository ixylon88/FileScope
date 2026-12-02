using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using Image = System.Windows.Controls.Image;

namespace FileScope.Shared.Controls;

/// <summary>Uses the local Windows shell's small icon in the menu's native icon column.</summary>
[MarkupExtensionReturnType(typeof(Image))]
public sealed class ShellMenuIconExtension(StockIconId iconId) : MarkupExtension
{
    public override object? ProvideValue(IServiceProvider serviceProvider)
    {
        try
        {
            using var icon = SystemIcons.GetStockIcon(iconId, StockIconOptions.SmallIcon);
            var bitmap = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();
            return new Image { Source = bitmap, Width = 16, Height = 16, IsHitTestVisible = false };
        }
        catch (Exception ex) when (ex is ExternalException or ArgumentException or IOException or NotSupportedException
            or TypeLoadException or UnauthorizedAccessException or InvalidOperationException or NotImplementedException)
        {
            return null;
        }
    }
}
