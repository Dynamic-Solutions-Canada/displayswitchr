using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using HubDisplaySwitch.Classes.Settings;
using HubDisplaySwitch.Services.EspHome;
using Microsoft.UI.Dispatching;
using WinUIAppKit;

namespace HubDisplaySwitch.Services.HomeAssistant;

/// <summary>Where the Home Assistant connection stands, for the Settings page.</summary>
public enum HomeAssistantStatus
{
    /// <summary>Turned off in Settings: nothing listens or is advertised.</summary>
    Off,

    /// <summary>Listening and advertised; Home Assistant has not connected (or has not been given the key yet).</summary>
    Waiting,

    /// <summary>Home Assistant is connected with the key.</summary>
    Connected,

    /// <summary>Turned on, but another program has the port.</summary>
    PortInUse,

    /// <summary>Turned on, but the server could not start for another reason (in the log).</summary>
    Failed,
}

/// <summary>
/// Lets Home Assistant control DisplaySwitchr by presenting the PC as an ESPHome device (Settings, opt-in): a "Setup"
/// select listing the setups and showing the active one, an "Auto-switch" switch (the flyout's Auto-switch / Paused
/// toggle), and a "Switching" sensor that is on while a switch runs. This is the only piece that knows about setups
/// and the engine; the protocol is <see cref="EspHomeServer"/>'s.
/// <para>
/// Runs on the UI thread, except the <see cref="IEspHomeDevice"/> members, which the server calls from its connection
/// threads: those read immutable snapshots and hand commands to the UI thread.
/// </para>
/// </summary>
public sealed class HomeAssistantBridge : IEspHomeDevice, IDisposable
{
    static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    // Entity keys and names. Home Assistant builds each entity's unique id from its type and name, so the names are
    // fixed, and never translated: a language change would otherwise turn them into new entities.
    const uint SetupKey = 1, AutoSwitchKey = 2, SwitchingKey = 3;
    const string SetupName = "Setup", AutoSwitchName = "Auto-switch", SwitchingName = "Switching";

    /// <summary>
    /// How long setup edits must pause before Home Assistant is made to re-read the list. The name box saves on every
    /// keystroke, and each re-read disconnects Home Assistant for about 5 s.
    /// </summary>
    static readonly TimeSpan RelistDelay = TimeSpan.FromSeconds(3);

    /// <summary>Network changes come in bursts (an adapter waking, DHCP); advertise again once they settle.</summary>
    static readonly TimeSpan RepublishDelay = TimeSpan.FromSeconds(5);

    readonly DispatcherQueue _dispatcher;
    readonly SwitchEngine _engine;
    readonly DispatcherQueueTimer _relist;
    readonly DispatcherQueueTimer _republish;
    readonly Dictionary<uint, EspHomeState> _published = new();
    HomeAssistantPairing? _pairing;
    EspHomeServer? _server;
    DnsSdAdvertiser? _advertiser;
    EspHomeIdentity _identity;

    /// <summary>The options as the connected clients last read them, and the setup behind each.</summary>
    volatile SetupOptions _listed = SetupOptions.Empty;

    /// <summary>The options as they are now; a different list from <see cref="_listed"/> until the relist runs.</summary>
    SetupOptions _current = SetupOptions.Empty;

    volatile IReadOnlyList<EspHomeState> _states = [];

    public HomeAssistantBridge(DispatcherQueue dispatcher, SwitchEngine engine)
    {
        _dispatcher = dispatcher;
        _engine = engine;
        _identity = MakeIdentity("000000000000");

        _relist = dispatcher.CreateTimer();
        _relist.Interval = RelistDelay;
        _relist.IsRepeating = false;
        _relist.Tick += (_, _) => Relist();

        _republish = dispatcher.CreateTimer();
        _republish.Interval = RepublishDelay;
        _republish.IsRepeating = false;
        _republish.Tick += (_, _) => Advertise();

        engine.StateChanged += Sync;
        NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
    }

    /// <summary>Raised on the UI thread when <see cref="Status"/> changes.</summary>
    public event Action? StatusChanged;

    public HomeAssistantStatus Status { get; private set; } = HomeAssistantStatus.Off;

    /// <summary>Turned on but not running; it stays so until the setting is turned off and on again.</summary>
    bool HasFailed => Status is HomeAssistantStatus.PortInUse or HomeAssistantStatus.Failed;

    /// <summary>The encryption key to paste into Home Assistant; empty while the feature has never been turned on.</summary>
    public string Key => _pairing?.Key ?? "";

    // ── IEspHomeDevice (connection threads) ─────────────────────────────

    public EspHomeIdentity Identity => _identity;

    public IReadOnlyList<EspHomeEntity> Entities =>
    [
        new EspHomeSelect(SetupKey, "setup", SetupName, "mdi:monitor-multiple", _listed.Options),
        new EspHomeSwitch(AutoSwitchKey, "auto_switch", AutoSwitchName, "mdi:usb"),
        new EspHomeBinarySensor(SwitchingKey, "switching", SwitchingName, "mdi:monitor-shimmer", "running"),
    ];

    public IReadOnlyList<EspHomeState> States => _states;

    /// <summary>Home Assistant picked a setup: a manual switch, the same as picking it in the flyout.</summary>
    public void Select(uint key, string option)
    {
        if (key != SetupKey)
        {
            return;
        }

        _dispatcher.TryEnqueue(() =>
        {
            // Read on the UI thread, so a mapping adopted since the command arrived is used.
            string? id = _listed.SetupIdFor(option);
            var setup = id == null ? null : SettingsManager.Current.Setups.FirstOrDefault(s => s.Id == id);
            if (setup == null)
            {
                // Home Assistant's list is out of date (a setup was deleted); show it what is really active.
                Logger.Warn("Home Assistant picked '{Option}', which is no longer a setup", option);
                _published.Remove(SetupKey);
                Sync();
                return;
            }

            Logger.Info("Home Assistant switched to '{Setup}'", setup.Name);
            _engine.Apply(setup, SwitchReason.HomeAssistant);
        });
    }

    /// <summary>
    /// Home Assistant turned Auto-switch on or off: the same as the flyout's toggle. Ignored while no setup uses a hub,
    /// when the app hides that toggle too.
    /// </summary>
    public void SetSwitch(uint key, bool on)
    {
        if (key != AutoSwitchKey)
        {
            return;
        }

        _dispatcher.TryEnqueue(() =>
        {
            // With no setup that uses a hub there is nothing to pause, and the app hides its own toggle; a hidden
            // pause would only surprise the user once they add a hub. Ignore it and show Home Assistant the real state.
            if (!SettingsManager.Current.HasHubSetups)
            {
                Logger.Info("Home Assistant set Auto-switch, but no setup uses a hub; ignored");
                _published.Remove(AutoSwitchKey);
                Sync();
                return;
            }

            Logger.Info(on ? "Home Assistant resumed auto-switching" : "Home Assistant paused auto-switching");
            _engine.SetPaused(!on);
        });
    }

    // ── Lifetime (UI thread) ────────────────────────────────────────────

    /// <summary>Starts or stops to match the setting. Called at startup and whenever settings or engine state change.</summary>
    public void Sync()
    {
        bool wanted = SettingsManager.Current.HomeAssistant;
        if (wanted && _server == null && !HasFailed)
        {
            Start();
        }
        else if (!wanted && Status != HomeAssistantStatus.Off)
        {
            Stop();
        }

        if (_server != null)
        {
            Refresh();
        }
    }

    /// <summary>
    /// Turns the feature on or off from the Settings page. Turning it on after a failure tries again. The package's
    /// firewall rule already allows the port on private and domain networks, so Windows does not ask.
    /// </summary>
    public void SetEnabled(bool enabled)
    {
        SettingsManager.Current.HomeAssistant = enabled;
        SettingsManager.SaveSettings();
        if (enabled && HasFailed)
        {
            SetStatus(HomeAssistantStatus.Off);
        }

        Sync();
    }

    /// <summary>
    /// Replaces the encryption key. Home Assistant is disconnected and asks the user for the new key; the device and
    /// its entities stay the same in Home Assistant.
    /// </summary>
    public void NewKey()
    {
        _pairing = (_pairing ?? HomeAssistantPairing.LoadOrCreate()).WithNewKey();
        if (_server != null)
        {
            Stop();
            Sync();
        }
        else
        {
            StatusChanged?.Invoke();
        }
    }

    /// <summary>Stops listening and withdraws the advertisement without waiting, so it can run as an exit step.</summary>
    public void Dispose()
    {
        _engine.StateChanged -= Sync;
        NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
        _relist.Stop();
        _republish.Stop();
        _server?.Dispose();
        _server = null;
        _advertiser?.Stop(TimeSpan.Zero);
        _advertiser = null;
    }

    void Start()
    {
        _pairing ??= HomeAssistantPairing.LoadOrCreate();
        _identity = MakeIdentity(_pairing.DeviceId);
        _published.Clear();
        _current = _listed = SetupOptions.From(SettingsManager.Current.Setups);
        _states = BuildStates();

        var server = new EspHomeServer(this, _pairing.KeyBytes, EspHomeServer.DefaultPort, "DisplaySwitchr " + AppEnvironment.Version);
        server.ClientsChanged += () => _dispatcher.TryEnqueue(UpdateConnectionStatus);
        try
        {
            server.Start();
        }
        catch (SocketException ex)
        {
            Logger.Error("Couldn't start the Home Assistant connection on port {Port}: {Reason}", EspHomeServer.DefaultPort, ex.Message);
            server.Dispose();
            SetStatus(ex.SocketErrorCode == SocketError.AddressAlreadyInUse ? HomeAssistantStatus.PortInUse : HomeAssistantStatus.Failed);
            return;
        }

        _server = server;
        _advertiser = new DnsSdAdvertiser();
        Advertise();
        SetStatus(HomeAssistantStatus.Waiting);
    }

    void Stop()
    {
        _relist.Stop();
        _republish.Stop();
        _server?.Dispose();
        _server = null;

        // Withdrawing waits for Windows to confirm; keep that off the UI thread.
        var advertiser = _advertiser;
        _advertiser = null;
        if (advertiser != null)
        {
            _ = Task.Run(advertiser.Dispose);
        }

        SetStatus(HomeAssistantStatus.Off);
    }

    /// <summary>
    /// Publishes changed states, and schedules a relist when the list Home Assistant shows would change. When the
    /// list is the one Home Assistant already has (a rename typed and undone, a setup deleted and re-added under the
    /// same name), the new mapping is adopted at once and a pending relist is dropped.
    /// </summary>
    void Refresh()
    {
        var next = SetupOptions.From(SettingsManager.Current.Setups);
        if (next.SameListAs(_listed))
        {
            _listed = next;
            _relist.Stop();
        }
        else if (!next.SameListAs(_current))
        {
            _relist.Stop();
            _relist.Start();
        }

        _current = next;

        _states = BuildStates();
        foreach (var state in _states)
        {
            if (!_published.TryGetValue(state.Key, out var last) || last != state)
            {
                _published[state.Key] = state;
                _server?.Publish(state);
            }
        }
    }

    /// <summary>Hands the new setup list to new connections and makes connected clients re-read it.</summary>
    void Relist()
    {
        _listed = _current;
        _published.Clear();
        _states = BuildStates();
        Logger.Info("The setups changed; Home Assistant will reconnect to read them");
        _server?.Relist();
    }

    void Advertise()
    {
        var advertiser = _advertiser;
        var identity = _identity;
        if (advertiser == null)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                advertiser.Publish(identity, EspHomeServer.DefaultPort);
                foreach (var network in PublicNetworks.Find())
                {
                    Logger.Warn("Windows treats network '{Network}' as public, so Home Assistant can't connect through it", network.Name);
                }
            }
            catch (ObjectDisposedException)
            {
                // Turned off meanwhile.
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Couldn't advertise to Home Assistant");
            }
        });
    }

    void OnNetworkAddressChanged(object? sender, EventArgs e) => _dispatcher.TryEnqueue(() =>
    {
        if (_advertiser != null)
        {
            _republish.Stop();
            _republish.Start();
        }
    });

    void UpdateConnectionStatus()
    {
        if (_server != null)
        {
            SetStatus(_server.ConnectedClients > 0 ? HomeAssistantStatus.Connected : HomeAssistantStatus.Waiting);
        }
    }

    void SetStatus(HomeAssistantStatus status)
    {
        if (Status != status)
        {
            Status = status;
            StatusChanged?.Invoke();
        }
    }

    /// <summary>
    /// The current states. The select shows the active setup under the name Home Assistant last read (so a setup
    /// renamed moments ago still shows until the relist), or no state when that setup is not in its list.
    /// </summary>
    IReadOnlyList<EspHomeState> BuildStates()
    {
        return
        [
            new EspHomeSelectState(SetupKey, _listed.OptionFor(_engine.Active?.Id)),
            new EspHomeSwitchState(AutoSwitchKey, !SettingsManager.Current.ShowsPaused),
            new EspHomeBinarySensorState(SwitchingKey, _engine.IsSwitching),
        ];
    }

    /// <summary>
    /// The PC as Home Assistant sees it. The node name is "displayswitchr-" and the PC's name in host-name form. The
    /// friendly name is the product name alone: Home Assistant's discovery card already adds the PC's host name (from
    /// the advertisement) in brackets, so naming the PC here too showed it twice. Home Assistant shows the project
    /// name's two parts as the manufacturer and model.
    /// </summary>
    static EspHomeIdentity MakeIdentity(string deviceId)
    {
        string pc = Environment.MachineName;
        var host = new StringBuilder();
        foreach (char c in pc.ToLowerInvariant())
        {
            host.Append(char.IsAsciiLetterOrDigit(c) ? c : '-');
        }

        string name = ("displayswitchr-" + host).TrimEnd('-');
        if (name.Length > 31)
        {
            name = name[..31].TrimEnd('-');
        }

        return new EspHomeIdentity(
            Name: name,
            FriendlyName: "DisplaySwitchr",
            MacHex: deviceId,
            Manufacturer: "Dynamic Solutions",
            Model: "DisplaySwitchr",
            ProjectName: "Dynamic Solutions.DisplaySwitchr",
            ProjectVersion: AppEnvironment.Version);
    }
}
