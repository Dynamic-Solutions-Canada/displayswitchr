namespace HubDisplaySwitch.Services.HubControl;

/// <summary>
/// The USB devices that can't be seen because this app turned off the hub they are on. They are still plugged in, so
/// the switch engine counts them as connected: a hub that is forced off disappears and returns, and what is on it is
/// gone until it is on again, and neither may look like somebody plugging something in.
/// </summary>
sealed class HiddenDevices
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>How many checks a hub that is on again gets for the devices on it to be found.</summary>
    readonly int _returnChecks;

    readonly Dictionary<string, Hub> _hubs = new(StringComparer.OrdinalIgnoreCase);

    sealed class Hub
    {
        /// <summary>The hub itself and everything on it.</summary>
        public List<UsbDevice> Devices { get; init; } = new();

        /// <summary>True until the hub is seen off, or its task's time is over: it can still go off, whatever is wanted now.</summary>
        public bool TurningOff { get; set; }

        public int ChecksLeft { get; set; }
    }

    /// <summary>Raised when devices stop being counted, so what is really there has to be looked at again.</summary>
    public event Action? Ended;

    public HiddenDevices(int returnChecks) => _returnChecks = returnChecks;

    /// <summary>Everything counted as connected now. May repeat devices that Windows lists too.</summary>
    public IEnumerable<UsbDevice> All => _hubs.Values.SelectMany(h => h.Devices);

    /// <summary>What was on this hub when it was turned off; empty when it wasn't.</summary>
    public IEnumerable<UsbDevice> On(string hubId) => _hubs.TryGetValue(hubId, out var hub) ? hub.Devices : [];

    /// <summary>True while the task that turns the hub off may still be running.</summary>
    public bool IsTurningOff(string hubId) => _hubs.TryGetValue(hubId, out var hub) && hub.TurningOff;

    /// <summary>The hub is about to be turned off: note what is on it.</summary>
    /// <param name="hubId">The hub's PnP instance id.</param>
    /// <param name="name">Its name.</param>
    /// <param name="checks">How many checks its task can take.</param>
    public void Starting(string hubId, string name, int checks)
    {
        // An earlier try's list is kept: the devices may not all be back since.
        if (!_hubs.TryGetValue(hubId, out var hub))
        {
            _hubs[hubId] = hub = new Hub { Devices = [new UsbDevice(hubId, name), .. DevicesOn(hubId)] };
        }

        hub.TurningOff = true;
        hub.ChecksLeft = checks;
    }

    /// <summary>Follow the hub's state. Returns true while it needs checking again.</summary>
    /// <param name="timer">True for a check that counts towards the time.</param>
    public bool Update(string hubId, HubState state, bool timer)
    {
        if (!_hubs.TryGetValue(hubId, out var hub))
        {
            return false;
        }

        if (state == HubState.Off)
        {
            hub.TurningOff = false;
            hub.ChecksLeft = _returnChecks;
            return false;
        }

        hub.ChecksLeft -= timer ? 1 : 0;
        if (hub.ChecksLeft > 0)
        {
            return true;
        }

        Forget(hubId);
        return false;
    }

    /// <summary>The hub was unplugged, so what was on it is really gone.</summary>
    public void Forget(string hubId)
    {
        if (_hubs.Remove(hubId))
        {
            Ended?.Invoke();
        }
    }

    static List<UsbDevice> DevicesOn(string hubId)
    {
        try
        {
            return UsbDevices.Recent().Where(d => HubSwitch.IsUnder(d.DeviceId, hubId)).ToList();
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Couldn't check what is plugged into {Hub}", hubId);
            return [];
        }
    }
}
