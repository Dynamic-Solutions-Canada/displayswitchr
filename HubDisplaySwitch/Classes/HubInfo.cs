using HubDisplaySwitch.Models;
using HubDisplaySwitch.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace HubDisplaySwitch.Classes;

/// <summary>What the setup page says about a hub in a list: its name, the devices last seen in it, and its status.</summary>
internal static class HubInfo
{
    /// <summary>Create the text for a <see cref="ListRow"/>.</summary>
    /// <param name="hub">The hub, as the setup saved it.</param>
    /// <param name="status">Its status, in the interface language.</param>
    /// <param name="statusBrush">Theme resource for the status line.</param>
    public static StackPanel Create(HubRef hub, string status, string statusBrush = "TextFillColorSecondaryBrush")
    {
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(new TextBlock { Text = hub.Name, TextTrimming = TextTrimming.CharacterEllipsis });
        if (hub.Devices is { Count: > 0 } devices)
        {
            info.Children.Add(Caption(UsbText.Names(devices), "TextFillColorPrimaryBrush"));
        }

        info.Children.Add(Caption($"{status}  ·  {UsbDevices.ModelLabel(hub.DeviceId)}", statusBrush));
        return info;
    }

    /// <summary>A wrapping line of caption text.</summary>
    public static TextBlock Caption(string text, string brush = "TextFillColorSecondaryBrush") => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
        Foreground = (Brush)Application.Current.Resources[brush],
    };
}
