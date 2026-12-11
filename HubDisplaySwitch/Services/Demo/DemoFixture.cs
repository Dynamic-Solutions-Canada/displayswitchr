namespace HubDisplaySwitch.Services.Demo;

/// <summary>
/// The hardware a capture demo pretends to have, read from <c>capture-demo.json</c> in the app's data
/// folder (the kit's <c>CaptureDemo</c>, which reads it only in a build signed with the shared development
/// certificate). The Store capture writes it from <c>store-assets/capture/demo-hardware.json</c>, with the
/// names Windows gives a device put into the capture's display language. Property names are read without
/// regard to case.
/// </summary>
public sealed class DemoFixture
{
    /// <summary>Every display, connected and available. A display that is off is listed with <see cref="DemoDisplay.Active"/> false.</summary>
    public List<DemoDisplay> Displays { get; set; } = new();

    /// <summary>Every playback and recording endpoint; each starts active.</summary>
    public List<DemoAudioEndpoint> Audio { get; set; } = new();

    /// <summary>USB devices that are always plugged in (the hub is separate, see <see cref="Hub"/>).</summary>
    public List<DemoUsbDevice> UsbDevices { get; set; } = new();

    /// <summary>The hub the capture plugs in and out (<c>DemoPlugTrigger</c>), or null for none.</summary>
    public DemoUsbDevice? Hub { get; set; }

    /// <summary>True when the hub starts plugged in; the Store capture starts with it out, on the Desk setup.</summary>
    public bool HubPluggedIn { get; set; }
}

/// <summary>One display in a <see cref="DemoFixture"/>: always connected, so a switch never waits for it.</summary>
public sealed class DemoDisplay
{
    /// <summary>The connector's device path, as Windows reports it (<c>\\?\DISPLAY#...</c>); setups refer to it.</summary>
    public string Id { get; set; } = "";

    /// <summary>The display's own (EDID) name, such as "LG TV"; the same in every language.</summary>
    public string Name { get; set; } = "";

    /// <summary>Its resolution in pixels while on.</summary>
    public int Width { get; set; }

    /// <summary>Its resolution in pixels while on.</summary>
    public int Height { get; set; }

    /// <summary>The refresh rates it offers at that resolution, in Hz, in any order.</summary>
    public List<int> RefreshRates { get; set; } = new();

    /// <summary>Its refresh rate at the start, in Hz; 0 means the highest it offers.</summary>
    public int Hz { get; set; }

    /// <summary>True when it starts on.</summary>
    public bool Active { get; set; }

    /// <summary>Where it starts on the desktop while on; the main display is at (0, 0).</summary>
    public int X { get; set; }

    /// <summary>Where it starts on the desktop while on; the main display is at (0, 0).</summary>
    public int Y { get; set; }
}

/// <summary>One audio endpoint in a <see cref="DemoFixture"/>.</summary>
public sealed class DemoAudioEndpoint
{
    /// <summary>Core Audio's endpoint id (<c>{0.0.0.00000000}.{guid}</c> for playback); setups refer to it.</summary>
    public string Id { get; set; } = "";

    /// <summary>The full name Windows shows, with its device in brackets: "Speakers (High Definition Audio Device)".</summary>
    public string Name { get; set; } = "";

    /// <summary>True for a recording endpoint (a microphone); false for playback.</summary>
    public bool Recording { get; set; }

    /// <summary>True when it starts as the default for its direction.</summary>
    public bool Default { get; set; }
}

/// <summary>One USB device in a <see cref="DemoFixture"/>.</summary>
public sealed class DemoUsbDevice
{
    /// <summary>Its PnP instance id, such as <c>USB\VID_0409&amp;PID_55AA\...</c>; setups match its model part.</summary>
    public string DeviceId { get; set; } = "";

    /// <summary>The name Windows gives it, such as "Generic USB Hub" in English.</summary>
    public string Name { get; set; } = "";
}
