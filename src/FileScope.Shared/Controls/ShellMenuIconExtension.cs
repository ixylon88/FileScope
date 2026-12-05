using System.Drawing;
using System.Windows.Markup;
using Image = System.Windows.Controls.Image;

namespace FileScope.Shared.Controls;

/// <summary>Uses the local Windows shell's small icon in the menu's native icon column.</summary>
[MarkupExtensionReturnType(typeof(Image))]
public sealed class ShellMenuIconExtension(StockIconId iconId) : MarkupExtension
{
    public override object? ProvideValue(IServiceProvider serviceProvider) => FileMenuIcons.FromStock(iconId);
}
