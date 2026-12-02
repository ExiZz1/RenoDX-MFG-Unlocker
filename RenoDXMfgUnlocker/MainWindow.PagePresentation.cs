using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private Border PageSurface(UIElement content, Thickness? padding = null)
    {
        var surface = new Border { Child = content };
        surface.SetResourceReference(StyleProperty, "ShellSectionCard");
        if (padding is {} value) surface.Padding = value;
        return surface;
    }

    private FrameworkElement PageSectionHeading(string title, string iconKey)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var icon = new Path { Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(StyleProperty, "ShellOutline");
        icon.SetResourceReference(Path.DataProperty, iconKey);
        row.Children.Add(icon);
        var label = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap }.WithType(16);
        row.Children.Add(label);
        return row;
    }
}
