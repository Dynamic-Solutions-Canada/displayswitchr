using HubDisplaySwitch.Classes.Settings;
using Microsoft.UI.Dispatching;
using WinUIAppKit;
using WinUIAppKit.EspHome;
using WinUIAppKit.Settings;

namespace HubDisplaySwitch.Services.HomeAssistant;

/// <summary>
/// Lets Home Assistant control DisplaySwitchr (Settings, off by default) by presenting the PC as an ESPHome device
/// through the kit's <see cref="EspHomeHost"/>, which owns the connection, encryption, discovery, port and pairing
/// (TRAY-12). This class is only the app's side: a "Setup" select listing the setups and showing the active one, an
/// "Auto-switch" switch (the flyout's Auto-switch / Paused toggle), and a "Switching" sensor that is on while a switch
/// runs.
/// <para>
/// Everything here runs on the UI thread: the host calls the <see cref="IEspHomeEntitySource"/> members there, and
/// the engine raises <see cref="SwitchEngine.StateChanged"/> there.
/// </para>
/// </summary>
public sealed class HomeAssistantBridge : IEspHomeEntitySource, IDisposable
{
    static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    // Entity keys and names. Home Assistant builds each entity's unique id from its type and name, so the names are
    // fixed, and never translated: a language change would otherwise turn them into new entities.
    const uint SetupKey = 1, AutoSwitchKey = 2, SwitchingKey = 3;
    const string SetupName = "Setup", AutoSwitchName = "Auto-switch", SwitchingName = "Switching";

    /// <summary>
    /// Where the pairing (key, device id, port) is kept: protected-home-assistant.dat in the app's data folder,
    /// encrypted to the Windows user (SEC-1). The folder, file name pattern and entropy are the ones DisplaySwitchr
    /// shipped before the kit took this over, and are permanent: changing any of them makes the stored pairing
    /// unreadable, and Home Assistant then sees a new device.
    /// </summary>
    static readonly ProtectedStore Credentials = new(
        () => AppEnvironment.PhysicalDataDirectory(SettingsManager.DataFolderName),
        "protected-{0}.dat",
        "HubDisplaySwitch.ProtectedStore.v1"u8.ToArray(),
        logError: (message, ex) => Logger.Warn(ex, message));

    /// <summary>
    /// Who the app is to Home Assistant. The store name and node prefix are the ones shipped before the kit, so the
    /// device and its entities carry over; 6720 is this app's port in the family's block (TRAY-12), and a pairing
    /// saved before it has no port, so the first start after the update moves from ESPHome's 6053 to it.
    /// </summary>
    static readonly EspHomeHostOptions Options = new(
        Credentials,
        StoreName: "home-assistant",
        NodePrefix: "displayswitchr",
        ProductName: "DisplaySwitchr",
        Manufacturer: "Dynamic Solutions",
        PreferredPort: 6720);

    readonly SwitchEngine _engine;

    /// <summary>
    /// The options as last read from the setups, remembering earlier lists: the host makes Home Assistant re-read a
    /// changed list only once edits pause, so until then a pick can name an option from one of them.
    /// </summary>
    SetupOptions _options = SetupOptions.Empty;

    /// <summary>Create the bridge, turned off. Call on the UI thread.</summary>
    /// <param name="dispatcher">The UI thread's dispatcher.</param>
    /// <param name="engine">The switch engine: its active setup, pause and switching state, and where picks go.</param>
    public HomeAssistantBridge(DispatcherQueue dispatcher, SwitchEngine engine)
    {
        _engine = engine;
        Host = new EspHomeHost(dispatcher, Options, this);
        engine.StateChanged += Sync;
    }

    /// <summary>The connection, for the Settings page's shared row (status, port, key, New key).</summary>
    public EspHomeHost Host { get; }

    /// <summary>
    /// Follows the setting and the engine: starts or stops when the setting changed without the Settings row (a reset
    /// turns it off), and sends what changed. Called at startup, after the engine has started, and on every engine
    /// state change, which includes setup edits. A failed start is left alone: it stays failed until the user turns the
    /// switch off and on, as the row says.
    /// </summary>
    public void Sync()
    {
        bool wanted = SettingsManager.Current.HomeAssistant;
        bool running = Host.Status != EspHomeStatus.Off;
        if (wanted != running)
        {
            Host.SetEnabled(wanted);
        }

        Host.Refresh();
    }

    /// <summary>Stops listening and withdraws the advertisement; an exit step.</summary>
    public void Dispose()
    {
        _engine.StateChanged -= Sync;
        Host.Dispose();
    }

    // ── IEspHomeEntitySource (UI thread) ────────────────────────────────

    public IReadOnlyList<EspHomeEntity> Entities
    {
        get
        {
            var options = CurrentOptions();
            return
            [
                new EspHomeSelect(SetupKey, "setup", SetupName, "mdi:monitor-multiple", options.Options),
                new EspHomeSwitch(AutoSwitchKey, "auto_switch", AutoSwitchName, "mdi:usb"),
                new EspHomeBinarySensor(SwitchingKey, "switching", SwitchingName, "mdi:monitor-shimmer", "running"),
            ];
        }
    }

    public IReadOnlyList<EspHomeState> States =>
    [
        new EspHomeSelectState(SetupKey, CurrentOptions().OptionFor(_engine.Active?.Id)),
        new EspHomeSwitchState(AutoSwitchKey, !SettingsManager.Current.ShowsPaused),
        new EspHomeBinarySensorState(SwitchingKey, _engine.IsSwitching),
    ];

    /// <summary>Home Assistant picked a setup: a manual switch, the same as picking it in the flyout.</summary>
    public void Select(uint key, string option)
    {
        if (key != SetupKey)
        {
            return;
        }

        // The host sends the select's real state back after this, so a pick that maps to nothing shows Home Assistant
        // what is really active.
        string? id = CurrentOptions().SetupIdFor(option);
        var setup = id == null ? null : SettingsManager.Current.Setups.FirstOrDefault(s => s.Id == id);
        if (setup == null)
        {
            Logger.Warn("Home Assistant picked '{Option}', which is no longer a setup", option);
            return;
        }

        Logger.Info("Home Assistant switched to '{Setup}'", setup.Name);
        _engine.Apply(setup, SwitchReason.HomeAssistant);
    }

    /// <summary>
    /// Home Assistant turned Auto-switch on or off: the same as the flyout's toggle. Ignored while no setup uses a hub,
    /// when the app hides that toggle too; the host then shows Home Assistant the real state.
    /// </summary>
    public void SetSwitch(uint key, bool on)
    {
        if (key != AutoSwitchKey)
        {
            return;
        }

        // With no setup that uses a hub there is nothing to pause, and the app hides its own toggle; a hidden pause
        // would only surprise the user once they add a hub.
        if (!SettingsManager.Current.HasHubSetups)
        {
            Logger.Info("Home Assistant set Auto-switch, but no setup uses a hub; ignored");
            return;
        }

        Logger.Info(on ? "Home Assistant resumed auto-switching" : "Home Assistant paused auto-switching");
        _engine.SetPaused(!on);
    }

    /// <summary>The setups as options now, still mapping the options of earlier lists.</summary>
    SetupOptions CurrentOptions()
    {
        _options = SetupOptions.From(SettingsManager.Current.Setups).Remembering(_options);
        return _options;
    }
}
