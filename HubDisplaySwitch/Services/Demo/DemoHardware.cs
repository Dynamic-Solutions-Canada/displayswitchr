namespace HubDisplaySwitch.Services.Demo;

/// <summary>
/// The capture demo's switch: whether the displays, audio devices and USB devices come from a
/// <see cref="DemoFixture"/> instead of Windows. Off in every normal run; <c>DemoStartup</c> turns it on
/// once, before anything reads a device, only when the kit's <c>CaptureDemo</c> allows it (a build
/// signed with the shared development certificate, with <c>capture-demo.json</c> in the data folder).
/// <para>
/// While it is on, <see cref="DisplayConfig"/>, <see cref="AudioDevices"/> and <see cref="UsbDevices"/>
/// answer from <see cref="DemoDisplays"/>, <see cref="DemoAudio"/> and <see cref="DemoUsb"/>, so a switch
/// changes only their in-memory state. That matters on the capture VM: a real display change there would
/// replace the 3840 x 2160 desktop the screenshots are taken from. Every call that would change Windows'
/// own display or audio settings also passes <see cref="RefuseNative"/>, so a facade member that forgot
/// its guard fails instead of changing them.
/// </para>
/// </summary>
public static class DemoHardware
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>The one lock for every fake device's state: the engine, the settings window and the plug trigger read and change it from different threads.</summary>
    internal static readonly object Sync = new();

    /// <summary>True when the devices come from the fixture. Set once at start-up, before any device is read.</summary>
    public static bool On { get; private set; }

    /// <summary>
    /// Turn the demo on with this fixture's devices. Called once at start-up; a second call replaces the
    /// devices (the tests use it to start each scenario fresh).
    /// </summary>
    public static void Start(DemoFixture fixture)
    {
        lock (Sync)
        {
            DemoDisplays.Load(fixture.Displays);
            DemoAudio.Load(fixture.Audio);
            DemoUsb.Load(fixture.UsbDevices, fixture.Hub, fixture.HubPluggedIn);
            On = true;
        }

        Logger.Warn("Capture demo devices: {Displays} display(s), {Audio} audio endpoint(s), hub {Hub}",
                    fixture.Displays.Count, fixture.Audio.Count, fixture.Hub?.DeviceId ?? "none");
    }

    /// <summary>Turn the demo off again. Only the tests call this; the app never leaves demo mode once in it.</summary>
    internal static void Stop()
    {
        lock (Sync)
        {
            On = false;
        }
    }

    /// <summary>
    /// The last check before a call that changes Windows' display or audio settings
    /// (<c>SetDisplayConfig</c>, <c>ChangeDisplaySettingsEx</c>, <c>IPolicyConfig</c>).
    /// </summary>
    /// <param name="api">The Windows call about to be made, for the message.</param>
    /// <exception cref="InvalidOperationException">The demo is on, so the call must not reach Windows.</exception>
    public static void RefuseNative(string api)
    {
        if (On)
        {
            throw new InvalidOperationException($"{api} was called in capture demo mode; every device call must use the demo devices");
        }
    }
}
