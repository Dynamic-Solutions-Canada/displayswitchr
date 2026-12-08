using HubDisplaySwitch.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinUIAppKit.Localization;

namespace HubDisplaySwitch.Controls;

/// <summary>
/// A read-only drawing of a captured display arrangement, like the one in Windows' Display settings: each display a
/// box in its place and at its rotated shape, scaled to fit, the main display in the accent colour.
/// </summary>
public sealed class LayoutMap : Grid
{
    /// <summary>One display to draw.</summary>
    /// <param name="Name">Its friendly name, shown in the box.</param>
    /// <param name="Placement">Where it sits, its resolution and rotation.</param>
    /// <param name="IsMain">True for the main display.</param>
    public sealed record Item(string Name, DisplayPlacement Placement, bool IsMain);

    const double MapHeight = 170;
    const double Gap = 3;   // space between neighbouring boxes, so displays that touch still read as separate

    readonly Canvas _canvas = new() { Height = MapHeight };
    IReadOnlyList<Item> _items = Array.Empty<Item>();

    public LayoutMap()
    {
        Children.Add(_canvas);
        SizeChanged += (_, _) => Draw();

        // Relabel on a language change, like the page's XAML text, while the map is on screen.
        Loaded += (_, _) => UiText.Changed += Draw;
        Unloaded += (_, _) => UiText.Changed -= Draw;
    }

    /// <summary>Draw these displays, replacing what was shown.</summary>
    public void Show(IReadOnlyList<Item> items)
    {
        _items = items;
        Draw();
    }

    /// <summary>Lay the boxes out for the current width. Runs again when the page is resized or the language changes.</summary>
    void Draw()
    {
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this, UiText.Get("Display arrangement"));
        _canvas.Children.Clear();
        double width = ActualWidth;
        if (_items.Count == 0 || width <= 0)
        {
            return;
        }

        // The desktop's bounding box, from every display's rotated footprint.
        int left = _items.Min(i => i.Placement.X);
        int top = _items.Min(i => i.Placement.Y);
        int right = _items.Max(i => i.Placement.X + i.Placement.FootprintWidth);
        int bottom = _items.Max(i => i.Placement.Y + i.Placement.FootprintHeight);
        if (right <= left || bottom <= top)
        {
            return;
        }

        // Scale it to fit, then centre it horizontally.
        double scale = Math.Min(width / (right - left), MapHeight / (bottom - top));
        double offsetX = (width - (right - left) * scale) / 2;

        foreach (var item in _items)
        {
            var p = item.Placement;
            var box = Box(item, p.FootprintWidth * scale - Gap, p.FootprintHeight * scale - Gap);
            Canvas.SetLeft(box, offsetX + (p.X - left) * scale + Gap / 2);
            Canvas.SetTop(box, (p.Y - top) * scale + Gap / 2);
            _canvas.Children.Add(box);
        }
    }

    /// <summary>
    /// One display's box: its name, its resolution as it sits on the desktop, and its rotation if turned. Each is its
    /// own line, because a portrait box is narrow and a trimmed line would lose the rotation.
    /// </summary>
    static Border Box(Item item, double width, double height)
    {
        var p = item.Placement;
        var lines = new List<string> { $"{p.FootprintWidth} × {p.FootprintHeight}" };
        if (p.Rotation != 0)
        {
            lines.Add(UiText.Format("Rotated {{degrees}}°", ("degrees", p.Rotation.ToString())));
        }

        var foreground = Resource<Brush>(item.IsMain ? "TextOnAccentFillColorPrimaryBrush" : "TextFillColorPrimaryBrush");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 4, 6, 4) };
        text.Children.Add(Line(item.Name, foreground, "BodyStrongTextBlockStyle"));
        foreach (var line in lines)
        {
            text.Children.Add(Line(line, foreground, "CaptionTextBlockStyle"));
        }

        var box = new Border
        {
            Width = Math.Max(1, width),
            Height = Math.Max(1, height),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            BorderBrush = Resource<Brush>("CardStrokeColorDefaultBrush"),
            Background = Resource<Brush>(item.IsMain ? "AccentFillColorDefaultBrush" : "ControlFillColorDefaultBrush"),
            Child = text,
        };
        ToolTipService.SetToolTip(box, string.Join("\n", lines.Prepend(item.Name)));
        return box;
    }

    /// <summary>One centred line of a box, trimmed with an ellipsis when the box is too narrow.</summary>
    static TextBlock Line(string text, Brush foreground, string style) => new()
    {
        Text = text,
        Foreground = foreground,
        TextTrimming = TextTrimming.CharacterEllipsis,
        TextAlignment = TextAlignment.Center,
        Style = Resource<Style>(style),
    };

    static T Resource<T>(string key) => (T)Application.Current.Resources[key];
}
