using System.Globalization;
using HubDisplaySwitch.Models;
using WinUIAppKit.Localization;

namespace HubDisplaySwitch.Classes;

/// <summary>USB devices in words, in the interface language.</summary>
internal static class UsbText
{
    /// <summary>The device's name, or what it does when it reports none.</summary>
    public static string Name(HubDevice device)
    {
        if (device.Name.Length > 0)
        {
            return device.Name;
        }

        string kinds = Kinds(device.Kinds);
        return kinds.Length > 0 ? char.ToUpper(kinds[0], CultureInfo.CurrentCulture) + kinds[1..] : UiText.Get("USB device");
    }

    /// <summary>The device's name and what it does: "Keychron Receiver · keyboard, mouse".</summary>
    public static string NameAndKinds(HubDevice device)
    {
        string kinds = Kinds(device.Kinds);
        return device.Name.Length > 0 && kinds.Length > 0 ? $"{device.Name}  ·  {kinds}" : Name(device);
    }

    /// <summary>The names of a hub's devices on one line, each once.</summary>
    public static string Names(IEnumerable<HubDevice> devices) => string.Join(", ", devices.Select(Name).Distinct());

    static string Kinds(UsbKinds kinds)
    {
        var words = new (UsbKinds Kind, string Word)[]
        {
            (UsbKinds.Keyboard, UiText.Get("keyboard")),
            (UsbKinds.Mouse, UiText.Get("mouse")),
            (UsbKinds.GameController, UiText.Get("game controller")),
            (UsbKinds.Sound, UiText.Get("sound")),
            (UsbKinds.Camera, UiText.Get("camera")),
            (UsbKinds.Storage, UiText.Get("storage")),
            (UsbKinds.Network, UiText.Get("network")),
            (UsbKinds.Bluetooth, UiText.Get("Bluetooth")),
            (UsbKinds.Printer, UiText.Get("printer")),
        };
        return string.Join(", ", words.Where(w => kinds.HasFlag(w.Kind)).Select(w => w.Word));
    }
}
