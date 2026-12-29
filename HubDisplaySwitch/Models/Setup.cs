using System.Text.Json.Serialization;
using WinUIAppKit.Shortcuts;

namespace HubDisplaySwitch.Models;

/// <summary>A USB device (normally a hub) that activates a setup when it's connected.</summary>
public sealed class HubRef
{
    /// <summary>Full PnP instance id, e.g. USB\VID_1A40&amp;PID_0101\6&amp;2838F1DC&amp;0&amp;2.</summary>
    public string DeviceId { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>False: match this hub model (VID/PID) on any port. True: only this exact port.</summary>
    public bool ExactPort { get; set; }

    /// <summary>
    /// What was plugged into it when last seen, so people recognise the hub while it is off or unplugged. Null when
    /// never seen with anything in it.
    /// </summary>
    public List<HubDevice>? Devices { get; set; }
}

/// <summary>One device plugged into a hub, as people know it.</summary>
public sealed record HubDevice
{
    /// <summary>The name it reports, such as "Keychron Receiver"; empty when it reports none worth showing.</summary>
    public string Name { get; init; } = "";

    /// <summary>What it does. Saved as a number, so its members keep their values.</summary>
    public UsbKinds Kinds { get; init; }
}

/// <summary>What a USB device does, as far as Windows can tell. A receiver or a headset can do several things.</summary>
[Flags]
public enum UsbKinds
{
    None = 0,
    Keyboard = 1,
    Mouse = 2,
    GameController = 4,
    Sound = 8,
    Camera = 16,
    Storage = 32,
    Network = 64,
    Bluetooth = 128,
    Printer = 256,
}

/// <summary>A display, identified by its connector device path (Id) with the friendly name as fallback.</summary>
public sealed class DisplayRef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Refresh preference in this setup: 0 = highest available, -1 = don't change, &gt;0 = that rate (or the closest lower one).</summary>
    public int RefreshRate { get; set; }

    /// <summary>
    /// Where this display sits, its resolution and rotation, as captured with "Use current layout". Null when the
    /// setup leaves the arrangement to Windows (see <see cref="Setup.HasArrangement"/>).
    /// </summary>
    public DisplayPlacement? Placement { get; set; }
}

/// <summary>
/// One display's place in a captured arrangement, in desktop pixels. Stored as plain values, because the adapter ids
/// Windows uses to describe an arrangement change every boot.
/// </summary>
public sealed class DisplayPlacement
{
    /// <summary>Left edge on the desktop; the main display is at (0, 0).</summary>
    public int X { get; set; }
    public int Y { get; set; }

    /// <summary>
    /// The resolution as Windows reports it before rotation: a 4K screen turned to portrait is 3840 × 2160 with a
    /// <see cref="Rotation"/> of 90. <see cref="FootprintWidth"/> is the space it takes on the desktop.
    /// </summary>
    public int Width { get; set; }
    public int Height { get; set; }

    /// <summary>Clockwise rotation in degrees: 0, 90, 180 or 270.</summary>
    public int Rotation { get; set; }

    /// <summary>True when the display is turned on its side, so its desktop footprint swaps width and height.</summary>
    [JsonIgnore]
    public bool Sideways => Rotation is 90 or 270;

    /// <summary>Width the display takes on the desktop, after rotation.</summary>
    [JsonIgnore]
    public int FootprintWidth => Sideways ? Height : Width;

    /// <summary>Height the display takes on the desktop, after rotation.</summary>
    [JsonIgnore]
    public int FootprintHeight => Sideways ? Width : Height;

    /// <summary>True when both describe the same position, resolution and rotation.</summary>
    public bool SameAs(DisplayPlacement other) =>
        X == other.X && Y == other.Y && Width == other.Width && Height == other.Height && Rotation == other.Rotation;
}

/// <summary>A place you use the PC from: which hub(s) trigger it, which displays are on, and where audio goes.</summary>
public sealed class Setup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New setup";
    /// <summary>Segoe Fluent Icons glyph.</summary>
    public string Glyph { get; set; } = Glyphs.Monitor;

    /// <summary>The default setup: used when no hub setup is active (devices plugged straight into the PC).</summary>
    public bool IsDefault { get; set; }

    /// <summary>
    /// Used only when the user picks it (the tray, the flyout or Home Assistant); hubs never switch to it. Its
    /// <see cref="Hubs"/> are kept but ignored, so choosing hubs again brings them back.
    /// </summary>
    public bool ManualOnly { get; set; }

    public List<HubRef> Hubs { get; set; } = new();

    /// <summary>
    /// USB hubs to keep off while this setup is in use, so nobody can use the keyboard and mouse on them. Always
    /// matched by the exact port, whatever <see cref="HubRef.ExactPort"/> says, because Windows' permission to turn a
    /// hub off is for one hub on one port. See <see cref="Services.HubControl.HubKeeper"/>.
    /// </summary>
    public List<HubRef> TurnOffHubs { get; set; } = new();

    /// <summary>
    /// USB hubs that belong to this setup: off while any other setup is in use, including ones added later, unless that
    /// setup lists the hub here too. Matched as <see cref="TurnOffHubs"/> are. On while no setup is in use, so nobody
    /// is left without a keyboard because a switch failed.
    /// </summary>
    public List<HubRef> OnlyOnHubs { get; set; } = new();

    /// <summary>Every hub this setup may have turned off, itself or by keeping it for itself.</summary>
    [JsonIgnore]
    public IEnumerable<HubRef> ControlledHubs => TurnOffHubs.Concat(OnlyOnHubs);

    /// <summary>
    /// The keyboard shortcut that switches to this setup (Settings, Keyboard shortcuts): null follows the default for
    /// its position in the list (<see cref="Services.SetupShortcuts.DefaultForPosition"/>), and
    /// <see cref="Services.SetupShortcuts.None"/> means the user removed it.
    /// </summary>
    public Shortcut? Shortcut { get; set; }

    /// <summary>True when connecting or disconnecting one of its hubs can switch to this setup.</summary>
    [JsonIgnore]
    public bool UsesHubs => !IsDefault && !ManualOnly && Hubs.Count > 0;

    /// <summary>Displays to turn on. Everything else is turned off.</summary>
    public List<DisplayRef> Displays { get; set; } = new();
    public string MainDisplayId { get; set; } = "";
    /// <summary>Same picture on all chosen displays instead of extending.</summary>
    public bool Mirror { get; set; }

    /// <summary>Playback (output) device to make default, incl. for calls. Empty name = don't change.</summary>
    public string AudioId { get; set; } = "";
    public string AudioName { get; set; } = "";

    /// <summary>Recording (input / microphone) device to make default, incl. for calls. Empty name = don't change.</summary>
    public string MicId { get; set; } = "";
    public string MicName { get; set; } = "";

    [JsonIgnore]
    public DisplayRef? Main =>
        Displays.FirstOrDefault(d => d.Id.Length > 0 && d.Id == MainDisplayId)
        ?? Displays.FirstOrDefault(d => d.Name == MainDisplayId)
        ?? Displays.FirstOrDefault();

    /// <summary>Displays with the main one first.</summary>
    [JsonIgnore]
    public IEnumerable<DisplayRef> DisplaysMainFirst => Main is { } m ? Displays.Where(d => d != m).Prepend(m) : Displays;

    /// <summary>
    /// True when switching places each display where it was captured ("Use current layout"): every display has a
    /// placement and the setup extends rather than mirrors. Otherwise Windows arranges the displays, as it does for
    /// a setup made before captures existed, or one whose displays were changed by hand after its capture.
    /// </summary>
    [JsonIgnore]
    public bool HasArrangement => !Mirror && Displays.Count > 0 && Displays.All(d => d.Placement != null);

    /// <summary>Drop the captured arrangement, so Windows arranges the displays again.</summary>
    public void ForgetArrangement()
    {
        foreach (var d in Displays)
        {
            d.Placement = null;
        }
    }

    /// <summary>
    /// Make <paramref name="main"/> the main display. With a captured arrangement, every display moves by the same
    /// amount so the main one sits at (0, 0), where Windows puts its main display, and the others keep their places
    /// around it.
    /// </summary>
    /// <param name="main">One of this setup's displays.</param>
    public void SetMain(DisplayRef main)
    {
        MainDisplayId = main.Id.Length > 0 ? main.Id : main.Name;
        if (main.Placement is not { } origin || (origin.X == 0 && origin.Y == 0))
        {
            return;
        }

        int dx = origin.X, dy = origin.Y;
        foreach (var p in Displays.Select(d => d.Placement).OfType<DisplayPlacement>())
        {
            p.X -= dx;
            p.Y -= dy;
        }
    }

    public string DescribeDisplays()
    {
        if (Displays.Count == 0)
        {
            return WinUIAppKit.Localization.UiText.Get("No displays chosen");
        }

        if (Displays.Count == 1)
        {
            return Displays[0].Name;
        }

        var names = DisplaysMainFirst.Select(d => d.Name).ToList();
        if (!Mirror)
        {
            return string.Join(" + ", names);
        }

        string list = string.Join(", ", names);
        return WinUIAppKit.Localization.UiText.Format("Mirror: {{displays}}", ("displays", list));
    }
}

/// <summary>Segoe Fluent Icons glyphs used by the app.</summary>
public static class Glyphs
{
    public const string Monitor = "", Desktop = "", Game = "", Home = "", Keyboard = "",
                        Video = "", Music = "", Work = "", People = "", Projector = "",
                        Speaker = "", Usb = "", Settings = "";
    public static readonly string[] SetupChoices = { Desktop, Monitor, Game, Home, Keyboard, Video, Music, Work, People, Projector };
}
