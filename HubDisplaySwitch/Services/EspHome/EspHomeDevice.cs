namespace HubDisplaySwitch.Services.EspHome;

/// <summary>
/// What the device tells Home Assistant about itself, in the hello, the device info and the mDNS records.
/// </summary>
/// <param name="Name">Host-name style node name, at most 31 characters (lower case, digits and hyphens). Also the mDNS instance name.</param>
/// <param name="FriendlyName">The device name Home Assistant shows.</param>
/// <param name="MacHex">The device id as 12 lower-case hex digits. Home Assistant keys the device on it: it must never change.</param>
/// <param name="Manufacturer">Shown in Home Assistant's device card (at most 20 characters).</param>
/// <param name="Model">Shown in Home Assistant's device card.</param>
/// <param name="ProjectName">"author.project": Home Assistant splits it on the dot, so it must contain one.</param>
/// <param name="ProjectVersion">The app's version.</param>
public sealed record EspHomeIdentity(
    string Name,
    string FriendlyName,
    string MacHex,
    string Manufacturer,
    string Model,
    string ProjectName,
    string ProjectVersion)
{
    /// <summary>The device id as Home Assistant's device info expects it: "AA:BB:CC:DD:EE:FF".</summary>
    public string MacColon => string.Join(":", Enumerable.Range(0, 6).Select(i => MacHex.Substring(i * 2, 2))).ToUpperInvariant();
}

/// <summary>
/// One entity as Home Assistant lists it. <paramref name="Key"/> identifies it in states and commands and must stay
/// the same for the life of the entity; <paramref name="Name"/> must be unique per entity type, because Home Assistant
/// builds the entity's unique id from it.
/// </summary>
public abstract record EspHomeEntity(uint Key, string ObjectId, string Name, string Icon);

/// <summary>A drop-down whose options Home Assistant lists in order; a pick arrives as a select command.</summary>
public sealed record EspHomeSelect(uint Key, string ObjectId, string Name, string Icon, IReadOnlyList<string> Options)
    : EspHomeEntity(Key, ObjectId, Name, Icon);

/// <summary>An on/off toggle; a change arrives as a switch command.</summary>
public sealed record EspHomeSwitch(uint Key, string ObjectId, string Name, string Icon)
    : EspHomeEntity(Key, ObjectId, Name, Icon);

/// <summary>A read-only on/off sensor. <paramref name="DeviceClass"/> is a Home Assistant binary sensor class, or empty.</summary>
public sealed record EspHomeBinarySensor(uint Key, string ObjectId, string Name, string Icon, string DeviceClass)
    : EspHomeEntity(Key, ObjectId, Name, Icon);

/// <summary>An entity's current value, pushed to Home Assistant when it subscribes and whenever it changes.</summary>
public abstract record EspHomeState(uint Key);

/// <summary>The selected option, or null when there is none (Home Assistant then shows "unknown").</summary>
public sealed record EspHomeSelectState(uint Key, string? Option) : EspHomeState(Key);

public sealed record EspHomeSwitchState(uint Key, bool On) : EspHomeState(Key);

public sealed record EspHomeBinarySensorState(uint Key, bool On) : EspHomeState(Key);

/// <summary>
/// The device the server presents. The server calls these from its connection threads, so implementations return
/// snapshots that are safe to read from any thread, and hand commands to their own thread themselves.
/// </summary>
public interface IEspHomeDevice
{
    EspHomeIdentity Identity { get; }

    /// <summary>The entities, read when a client connects. Changing them needs <see cref="EspHomeServer.Relist"/>.</summary>
    IReadOnlyList<EspHomeEntity> Entities { get; }

    /// <summary>Every entity's current state, sent when a client subscribes.</summary>
    IReadOnlyList<EspHomeState> States { get; }

    /// <summary>Home Assistant picked <paramref name="option"/> in select <paramref name="key"/>.</summary>
    void Select(uint key, string option);

    /// <summary>Home Assistant turned switch <paramref name="key"/> on or off.</summary>
    void SetSwitch(uint key, bool on);
}
