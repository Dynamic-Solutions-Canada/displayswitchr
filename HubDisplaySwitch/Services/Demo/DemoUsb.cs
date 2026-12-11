namespace HubDisplaySwitch.Services.Demo;

/// <summary>
/// The capture demo's USB devices: the fixture's always-present ones, and its hub, which
/// <see cref="Plug"/> and <see cref="Unplug"/> (the capture's trigger, <c>DemoPlugTrigger</c>) put in and
/// take out. <see cref="UsbDevices"/> forwards its queries here while <see cref="DemoHardware.On"/>, and
/// raises its own change notification on <see cref="Changed"/>, so the switch engine sees a plug exactly
/// as it sees one from WMI.
/// </summary>
public static class DemoUsb
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    static readonly List<UsbDevice> Always = new();
    static UsbDevice? _hub;
    static bool _hubIn;

    /// <summary>Raised (on the caller's thread) after the hub was plugged in or out.</summary>
    public static event Action? Changed;

    /// <summary>Replace the devices with the fixture's.</summary>
    internal static void Load(IEnumerable<DemoUsbDevice> always, DemoUsbDevice? hub, bool hubIn)
    {
        lock (DemoHardware.Sync)
        {
            Always.Clear();
            Always.AddRange(always.Select(d => new UsbDevice(d.DeviceId, d.Name)));
            _hub = hub == null ? null : new UsbDevice(hub.DeviceId, hub.Name);
            _hubIn = hubIn && _hub != null;
        }
    }

    /// <summary>As <see cref="UsbDevices.List"/>: the devices plugged in now.</summary>
    public static List<UsbDevice> List()
    {
        lock (DemoHardware.Sync)
        {
            var list = new List<UsbDevice>(Always);
            if (_hubIn && _hub != null)
            {
                list.Add(_hub);
            }

            return list;
        }
    }

    /// <summary>Plug the fixture's hub in, as connecting a real one would. Nothing happens when it is in already.</summary>
    public static void Plug() => SetHub(true);

    /// <summary>Take the fixture's hub out. Nothing happens when it is out already.</summary>
    public static void Unplug() => SetHub(false);

    /// <summary>Puts the hub in or out and, when that changed anything, raises <see cref="Changed"/> outside the lock.</summary>
    static void SetHub(bool plugged)
    {
        lock (DemoHardware.Sync)
        {
            if (_hub == null || _hubIn == plugged)
            {
                Logger.Info("Demo hub {Action} ignored: {State}", plugged ? "plug" : "unplug", _hub == null ? "the fixture has no hub" : "no change");
                return;
            }

            _hubIn = plugged;
        }

        Logger.Info(plugged ? "Demo hub plugged in" : "Demo hub unplugged");
        Changed?.Invoke();
    }
}
