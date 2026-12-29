using HubDisplaySwitch.Classes.Settings;
using HubDisplaySwitch.Models;
using HubDisplaySwitch.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinUIAppKit.Localization;

namespace HubDisplaySwitch.Classes;

/// <summary>A hub or device to choose in a dialog's list: its name, with the devices plugged into it underneath.</summary>
internal static class UsbChoiceItem
{
    // The tree's measures: a level's line runs through the middle of its icons.
    const double IndentPerHub = 28;
    const double IconSize = 16;
    const double TitleMiddle = 18;       // from the top of the item to the middle of its title
    const double IconGap = 4;            // between a line and the icon it meets

    /// <summary>Create the list item; its Tag is the choice.</summary>
    /// <param name="choice">The hub or device.</param>
    /// <param name="position">Where it sits in the list's tree (<see cref="UsbTree.Positions"/>).</param>
    /// <param name="alreadyAdded">True to show it as one the setup already has, which can't be chosen again.</param>
    public static ListViewItem Create(UsbChoice choice, TreePosition position, bool alreadyAdded = false)
    {
        var lines = Lines(choice, alreadyAdded);
        var text = new StackPanel { Margin = new Thickness((position.Depth + 1) * IndentPerHub, 8, 0, 8), Spacing = 2 };
        text.Children.Add(new TextBlock
        {
            Text = Title(choice),
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        foreach (string line in lines)
        {
            text.Children.Add(HubInfo.Caption(line));
        }

        // Fills the item's whole height, so the lines of neighbouring items meet.
        var content = new Grid();
        AddLines(content, position);
        content.Children.Add(new FontIcon
        {
            Glyph = Glyphs.Usb,
            FontSize = IconSize,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(position.Depth * IndentPerHub, TitleMiddle - (IconSize / 2), 0, 0),
        });
        content.Children.Add(text);

        var item = new ListViewItem
        {
            Content = content,
            Tag = choice,
            IsEnabled = !alreadyAdded,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        AutomationProperties.SetName(item, string.Join(". ", lines.Prepend(Title(choice))));
        return item;
    }

    /// <summary>Draw the lines from the hub this item is plugged into, past it to later items, and down to the first item in it.</summary>
    static void AddLines(Grid content, TreePosition position)
    {
        for (int level = 0; level < position.Depth; level++)
        {
            if (position.Continues[level])
            {
                content.Children.Add(Line(level, top: 0));
            }
        }

        if (position.Depth > 0)
        {
            // The rounded corner that turns from the parent's line to this item's icon.
            var turn = Line(position.Depth - 1, top: 0);
            turn.Width = IndentPerHub - (IconSize / 2) - IconGap;
            turn.Height = TitleMiddle;
            turn.VerticalAlignment = VerticalAlignment.Top;
            turn.BorderThickness = new Thickness(1, 0, 0, 1);
            turn.CornerRadius = new CornerRadius(0, 0, 0, 4);
            content.Children.Add(turn);
        }

        if (position.HasChildren)
        {
            content.Children.Add(Line(position.Depth, top: TitleMiddle + (IconSize / 2) + IconGap));
        }
    }

    /// <summary>A vertical line through the middle of a level's icons, from <paramref name="top"/> to the bottom of the item.</summary>
    static Border Line(int level, double top) => new()
    {
        Width = 1,
        HorizontalAlignment = HorizontalAlignment.Left,
        Margin = new Thickness((level * IndentPerHub) + (IconSize / 2), top, 0, 0),
        BorderThickness = new Thickness(1, 0, 0, 0),
        BorderBrush = (Brush)Application.Current.Resources["ControlStrongStrokeColorDefaultBrush"],
    };

    /// <summary>What the item shows, to tell whether a list needs rebuilding.</summary>
    public static string Describe(UsbChoice choice) => $"{choice.DeviceId}|{choice.Depth}|{Title(choice)}|{string.Join("|", Lines(choice, false))}";

    /// <summary>The setup's record of the chosen hub or device.</summary>
    public static HubRef ToHubRef(UsbChoice choice) => new()
    {
        DeviceId = choice.DeviceId,
        Name = choice.Name,
        Devices = choice.IsHub ? DevicesIn(choice) : null,
    };

    static string Title(UsbChoice choice) => choice.IsHub ? choice.Name : UsbText.NameAndKinds(choice.Devices[0]);

    static List<string> Lines(UsbChoice choice, bool alreadyAdded)
    {
        var lines = new List<string>();
        if (alreadyAdded)
        {
            lines.Add(UiText.Get("Already added"));
        }

        if (!choice.IsHub)
        {
            return lines;
        }

        if (choice.IsOff)
        {
            lines.Add(UiText.Get("Turned off"));
        }

        lines.AddRange((choice.IsOff ? DevicesIn(choice) ?? [] : choice.Devices).Select(UsbText.NameAndKinds));
        if (choice.IsEmpty)
        {
            lines.Add(UiText.Get("Nothing plugged in"));
        }

        return lines;
    }

    /// <summary>Everything in the hub; for one that is off, what a setup saw in it last. Null when nothing is known.</summary>
    static List<HubDevice>? DevicesIn(UsbChoice hub)
    {
        if (hub.AllDevices.Count > 0)
        {
            return hub.AllDevices.ToList();
        }

        return SettingsManager.Current.Setups
            .SelectMany(s => s.Hubs.Concat(s.ControlledHubs))
            .FirstOrDefault(h => h.Devices is { Count: > 0 } && h.DeviceId.Equals(hub.DeviceId, StringComparison.OrdinalIgnoreCase))
            ?.Devices;
    }
}
