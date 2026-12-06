using System.Security.Cryptography;
using HubDisplaySwitch.Classes.Settings;
using WinUIAppKit;
using WinUIAppKit.Settings;

namespace HubDisplaySwitch.Services.HomeAssistant;

/// <summary>
/// What pairs this PC with Home Assistant: the encryption key the user pastes into Home Assistant, and the device id
/// Home Assistant knows this PC by. Kept with Windows data protection (SEC-1), never in settings.json: the key is a
/// credential, and the device id must survive "Reset settings" and must not be cloned when a settings file is copied
/// to another PC, because Home Assistant stops reconnecting to a device whose id changes.
/// </summary>
public sealed class HomeAssistantPairing
{
    static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>
    /// The protected store's folder, file name pattern and entropy are permanent once shipped: changing any of them
    /// makes the stored key and id unreadable (kit README, "Credentials").
    /// </summary>
    static readonly ProtectedStore Store = new(
        () => AppEnvironment.PhysicalDataDirectory(SettingsManager.DataFolderName),
        "protected-{0}.dat",
        "HubDisplaySwitch.ProtectedStore.v1"u8.ToArray(),
        logError: (message, ex) => Logger.Warn(ex, message));

    const string StoreName = "home-assistant";

    /// <summary>The stored form. Serialized as JSON inside the protected file.</summary>
    public sealed class Stored
    {
        /// <summary>The 32-byte key, base64, exactly as Home Assistant asks for it.</summary>
        public string Key { get; set; } = "";

        /// <summary>12 lower-case hex digits: a locally administered MAC-style id, made once per PC.</summary>
        public string DeviceId { get; set; } = "";
    }

    HomeAssistantPairing(Stored stored)
    {
        Key = stored.Key;
        DeviceId = stored.DeviceId;
    }

    /// <summary>The encryption key, base64, for the user to paste into Home Assistant.</summary>
    public string Key { get; }

    /// <summary>The device id Home Assistant keys this PC on (12 lower-case hex digits).</summary>
    public string DeviceId { get; }

    /// <summary>The key's 32 bytes.</summary>
    public byte[] KeyBytes => Convert.FromBase64String(Key);

    /// <summary>
    /// The stored pairing, or a new one made and stored now. An unreadable file (another Windows user, a restored
    /// profile) is replaced, which means Home Assistant sees a new device; that is logged.
    /// </summary>
    public static HomeAssistantPairing LoadOrCreate()
    {
        var stored = Store.Load<Stored>(StoreName);
        if (stored != null && IsValid(stored))
        {
            return new HomeAssistantPairing(stored);
        }

        if (Store.Exists(StoreName))
        {
            Logger.Warn("The Home Assistant pairing couldn't be read; making a new one (Home Assistant will see a new device)");
        }

        stored = new Stored { Key = NewKey(), DeviceId = NewDeviceId() };
        Store.Save(StoreName, stored);
        Logger.Info("Made a new Home Assistant pairing");
        return new HomeAssistantPairing(stored);
    }

    /// <summary>
    /// A new encryption key for the same device: Home Assistant then asks for the new key, and keeps the device and
    /// its entities. Used when the user thinks the old key got out.
    /// </summary>
    public HomeAssistantPairing WithNewKey()
    {
        var stored = new Stored { Key = NewKey(), DeviceId = DeviceId };
        Store.Save(StoreName, stored);
        Logger.Info("Made a new Home Assistant encryption key");
        return new HomeAssistantPairing(stored);
    }

    static bool IsValid(Stored stored)
    {
        try
        {
            return Convert.FromBase64String(stored.Key).Length == 32
                && stored.DeviceId.Length == 12
                && stored.DeviceId.All(Uri.IsHexDigit);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    /// <summary>
    /// Six random bytes with the "locally administered, unicast" bits set (0x02 in the first byte), so the id can
    /// never equal a real network adapter's address.
    /// </summary>
    static string NewDeviceId()
    {
        var bytes = RandomNumberGenerator.GetBytes(6);
        bytes[0] = (byte)((bytes[0] & 0xFC) | 0x02);
        return Convert.ToHexStringLower(bytes);
    }
}
