using System.Globalization;
using HubDisplaySwitch.Models;

namespace HubDisplaySwitch.Services;

/// <summary>A USB device as Windows sees it, with what is plugged into it when it is a hub (<see cref="UsbTreeReader"/>).</summary>
/// <param name="DeviceId">Its PnP instance id.</param>
/// <param name="WindowsName">The name Windows gives it, often only "USB Composite Device".</param>
/// <param name="ReportedName">The name the device itself reports: any text its maker chose, or empty.</param>
public sealed record UsbNode(string DeviceId, string WindowsName, string ReportedName)
{
    public bool IsHub { get; init; }

    /// <summary>True for a hub that a setup turned off: nothing plugged into it can be seen.</summary>
    public bool IsOff { get; init; }

    public UsbKinds Kinds { get; init; }

    /// <summary>For a hub, what is plugged into it.</summary>
    public IReadOnlyList<UsbNode> Children { get; init; } = [];
}

/// <summary>A hub or single device people can choose.</summary>
public sealed record UsbChoice(string DeviceId, string Name)
{
    public bool IsHub { get; init; }

    /// <summary>A hub that is off; its devices can't be seen, so <see cref="Devices"/> is empty.</summary>
    public bool IsOff { get; init; }

    /// <summary>How many hubs it is behind: 0 when plugged straight into the PC.</summary>
    public int Depth { get; init; }

    /// <summary>For a hub, the devices plugged straight into it; for a single device, only itself.</summary>
    public IReadOnlyList<HubDevice> Devices { get; init; } = [];

    /// <summary>As <see cref="Devices"/>, with those behind further hubs in it.</summary>
    public IReadOnlyList<HubDevice> AllDevices { get; init; } = [];

    /// <summary>A hub with nothing plugged in, neither directly nor behind another hub. One that is off may have something.</summary>
    public bool IsEmpty { get; init; }
}

/// <summary>Where an item sits in a list drawn as a tree, for the lines that connect it.</summary>
/// <param name="Depth">How many items it is under, counting only items in the list.</param>
/// <param name="HasChildren">True when the next item is under this one, so a line leaves it downwards.</param>
/// <param name="Continues">
/// For each level above the item, true when the line there goes on past it, to a later item. The last level is the
/// item's own: false for the last one under its parent.
/// </param>
public sealed record TreePosition(int Depth, bool HasChildren, IReadOnlyList<bool> Continues);

/// <summary>
/// Turns Windows' USB devices into something people recognise: each hub with the devices plugged into it, one line
/// per device, under the name on the device rather than Windows' generic one.
/// </summary>
public static class UsbTree
{
    const int MaxNameLength = 60;

    /// <summary>Windows' id for a device it couldn't even identify: nothing to show for it.</summary>
    const string Unidentified = @"USB\VID_0000&";

    /// <summary>Names some devices report that say nothing.</summary>
    static readonly HashSet<string> Meaningless = new(StringComparer.OrdinalIgnoreCase)
    {
        "USB Device", "USB Composite Device", "USB Input Device", "Composite Device", "HID Device", "USB HID Device", "Device",
    };

    /// <summary>Every hub, each followed by the hubs plugged into it.</summary>
    /// <param name="nodes">What is plugged straight into the PC.</param>
    public static List<UsbChoice> Hubs(IEnumerable<UsbNode> nodes) => Hubs(nodes, 0).ToList();

    static IEnumerable<UsbChoice> Hubs(IEnumerable<UsbNode> nodes, int depth)
    {
        foreach (var hub in nodes.Where(n => n.IsHub))
        {
            yield return new UsbChoice(hub.DeviceId, Name(hub))
            {
                IsHub = true,
                IsOff = hub.IsOff,
                Depth = depth,
                Devices = hub.Children.Where(IsDevice).Select(Describe).ToList(),
                AllDevices = DevicesUnder(hub.Children).Select(Describe).ToList(),
                IsEmpty = IsEmpty(hub),
            };

            foreach (var inner in Hubs(hub.Children, depth + 1))
            {
                yield return inner;
            }
        }
    }

    /// <summary>The index of the item that the one at <paramref name="index"/> is under, or -1 at the top.</summary>
    public static int Parent(IReadOnlyList<TreePosition> positions, int index)
    {
        int parent = index - 1;
        while (parent >= 0 && positions[parent].Depth >= positions[index].Depth)
        {
            parent--;
        }

        return parent;
    }

    static bool IsEmpty(UsbNode hub) => !hub.IsOff && hub.Children.All(c => c.IsHub ? IsEmpty(c) : !IsDevice(c));

    /// <summary>Where each item of a list sits in the tree the list forms.</summary>
    /// <param name="depths">
    /// Each item's own depth, in list order. An item whose parent isn't in the list moves up to the nearest place it can have.
    /// </param>
    public static List<TreePosition> Positions(IReadOnlyList<int> depths)
    {
        var shown = new List<int>();
        foreach (int depth in depths)
        {
            shown.Add(Math.Min(depth, shown.Count == 0 ? 0 : shown[^1] + 1));
        }

        return shown.Select((depth, i) =>
        {
            var later = shown.Skip(i + 1).ToList();
            return new TreePosition(
                depth,
                later.Count > 0 && later[0] > depth,
                Enumerable.Range(1, depth).Select(level => later.FirstOrDefault(d => d <= level) == level).ToList());
        }).ToList();
    }

    /// <summary>Every device that isn't a hub, wherever it is plugged in.</summary>
    public static List<UsbChoice> Devices(IEnumerable<UsbNode> nodes) =>
        DevicesUnder(nodes).Select(d => new UsbChoice(d.DeviceId, Name(d)) { Devices = [Describe(d)], AllDevices = [Describe(d)] }).ToList();

    static IEnumerable<UsbNode> DevicesUnder(IEnumerable<UsbNode> nodes) =>
        nodes.SelectMany(n => n.IsHub ? DevicesUnder(n.Children) : IsDevice(n) ? [n] : []);

    static bool IsDevice(UsbNode node) => !node.IsHub && !node.DeviceId.StartsWith(Unidentified, StringComparison.OrdinalIgnoreCase);

    /// <summary>The device's own name, or else what it does; Windows' name only when neither is known.</summary>
    static HubDevice Describe(UsbNode node)
    {
        string name = Clean(node.ReportedName);
        return new HubDevice { Name = name.Length > 0 || node.Kinds != UsbKinds.None ? name : node.WindowsName, Kinds = node.Kinds };
    }

    static string Name(UsbNode node)
    {
        string name = Clean(node.ReportedName);
        return name.Length > 0 ? name : node.WindowsName;
    }

    /// <summary>
    /// A reported name fit to show: a single short line, without the control and direction characters a device could
    /// use to disturb the text around it. Empty when it says nothing.
    /// </summary>
    static string Clean(string reported)
    {
        var visible = reported.Select(c => char.IsWhiteSpace(c) ? ' ' : c)
            .Where(c => char.GetUnicodeCategory(c) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse));
        string name = string.Join(' ', string.Concat(visible).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (!name.Any(char.IsLetter) || Meaningless.Contains(name))
        {
            return "";
        }

        return name.Length <= MaxNameLength ? name : name[..(MaxNameLength - 1)].TrimEnd() + "…";
    }
}
