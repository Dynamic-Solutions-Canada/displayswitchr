using HubDisplaySwitch.Models;
using HubDisplaySwitch.Services.Demo;
using HubDisplaySwitch.Services.HubControl;

namespace HubDisplaySwitch.Services;

/// <summary>
/// Reads the USB devices plugged in now, by what they are plugged into. Takes some milliseconds with many devices, so
/// call it off the UI thread. In a capture demo they come from <see cref="DemoUsb"/>.
/// </summary>
public static class UsbTreeReader
{
    const string RootHub = @"USB\ROOT_HUB";
    const string GameControl = "HID_DEVICE_SYSTEM_GAME";

    static readonly Guid BluetoothClass = new("e0cbf06c-cd8b-4647-bb8a-263b43f0f974");

    static readonly Dictionary<Guid, UsbKinds> KindOfClass = new()
    {
        [new("4d36e96b-e325-11ce-bfc1-08002be10318")] = UsbKinds.Keyboard,
        [new("4d36e96f-e325-11ce-bfc1-08002be10318")] = UsbKinds.Mouse,
        [new("4d36e96c-e325-11ce-bfc1-08002be10318")] = UsbKinds.Sound,
        [new("ca3e7ab9-b4c3-4ae6-8251-579ef933890f")] = UsbKinds.Camera,
        [new("4d36e967-e325-11ce-bfc1-08002be10318")] = UsbKinds.Storage,
        [new("4d36e972-e325-11ce-bfc1-08002be10318")] = UsbKinds.Network,
        [new("4d36e979-e325-11ce-bfc1-08002be10318")] = UsbKinds.Printer,
        [new("d61ca365-5af4-4486-998b-9db734c6ca3e")] = UsbKinds.GameController,   // Xbox controllers
        [BluetoothClass] = UsbKinds.Bluetooth,
    };

    /// <summary>What is plugged straight into the PC, hubs with everything in them.</summary>
    public static List<UsbNode> Read()
    {
        if (DemoHardware.On)
        {
            return DemoUsb.Tree();
        }

        var tree = new List<UsbNode>();
        foreach (string root in PnpDevices.OfEnumerator("USB").Where(id => id.StartsWith(RootHub, StringComparison.OrdinalIgnoreCase)))
        {
            if (PnpDevices.TryFind(root, out uint node))
            {
                tree.AddRange(PnpDevices.Children(node).Select(ReadNode));
            }
        }

        return tree;
    }

    static UsbNode ReadNode(uint node)
    {
        string id = PnpDevices.Id(node);
        string friendly = PnpDevices.Text(node, PnpDevices.FriendlyName);
        bool isHub = PnpDevices.Texts(node, PnpDevices.CompatibleIds).Any(IsHubId);

        return new UsbNode(id, friendly.Length > 0 ? friendly : PnpDevices.Text(node, PnpDevices.Description), PnpDevices.Text(node, PnpDevices.ReportedName))
        {
            IsHub = isHub,
            IsOff = isHub && HubSwitch.State(id) == HubState.Off,
            Kinds = isHub ? UsbKinds.None : KindsOf(node),
            Children = isHub ? PnpDevices.Children(node).Select(ReadNode).ToList() : [],
        };
    }

    /// <summary>
    /// True for the compatible ids that mark a hub: "USB\USB20_HUB" or "USB\USB30_HUB" on a USB 3 controller, and the USB
    /// standard's hub class on an older one. A hub's name can't tell, because Windows translates it.
    /// </summary>
    static bool IsHubId(string id) =>
        id.StartsWith(@"USB\Class_09", StringComparison.OrdinalIgnoreCase)
        || (id.StartsWith(@"USB\USB", StringComparison.OrdinalIgnoreCase) && id.EndsWith("_HUB", StringComparison.OrdinalIgnoreCase));

    /// <summary>What the device does, from the parts Windows splits it into.</summary>
    static UsbKinds KindsOf(uint node)
    {
        var deviceClass = PnpDevices.Class(node);
        var kinds = KindOfClass.GetValueOrDefault(deviceClass);
        if (PnpDevices.Texts(node, PnpDevices.HardwareIds).Contains(GameControl, StringComparer.OrdinalIgnoreCase))
        {
            kinds |= UsbKinds.GameController;
        }

        // Everything paired with a Bluetooth adapter hangs under it, and isn't what the adapter itself does.
        return deviceClass == BluetoothClass
            ? kinds
            : PnpDevices.Children(node).Aggregate(kinds, (sum, child) => sum | KindsOf(child));
    }
}
