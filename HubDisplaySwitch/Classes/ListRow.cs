using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace HubDisplaySwitch.Classes;

/// <summary>The app's rounded list row for lists built in code, such as a setup's hubs: icon, content, then controls.</summary>
internal static class ListRow
{
    /// <summary>Create a row.</summary>
    /// <param name="glyph">Segoe Fluent Icons glyph at the start.</param>
    /// <param name="content">Fills the space between the icon and the controls.</param>
    /// <param name="trailing">Controls at the end, in order.</param>
    public static Border Create(string glyph, FrameworkElement content, params FrameworkElement[] trailing)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = new FontIcon { Glyph = glyph, FontSize = 18, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(icon);
        Grid.SetColumn(content, 1);
        grid.Children.Add(content);
        for (int i = 0; i < trailing.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(trailing[i], 2 + i);
            grid.Children.Add(trailing[i]);
        }

        return new Border
        {
            Child = grid,
            Padding = new Thickness(12, 8, 8, 8),
            CornerRadius = new CornerRadius(6),
            Background = (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"],
        };
    }
}
