using System.Management;
using HubDisplaySwitch.Services.Demo;

namespace HubDisplaySwitch.Services;

/// <summary>
/// USB device enumeration and change notifications via WMI. The device record and the hub-matching rules
/// are in UsbDevice.cs, so the portable policy harness can link them without WMI. In a capture demo the devices come
/// from <see cref="DemoUsb"/> instead, and no WMI query or watcher is made.
/// </summary>
public sealed partial class UsbDevices : IDisposable
{
    // The last list, for Recent(). The WMI query takes over 100 ms, too long to run on the UI thread for every
    // settings edit. A device change bumps the generation, which makes the stored list stale.
    static readonly object CacheLock = new();
    static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(30);
    static List<UsbDevice>? _cached;
    static long _cachedGeneration = -1;
    static DateTime _cachedAt;
    static long _generation;

    /// <summary>Present USB devices (top-level USB\ entries only), queried now.</summary>
    public static List<UsbDevice> List()
    {
        if (DemoHardware.On)
        {
            return DemoUsb.List();
        }

        long generation = Interlocked.Read(ref _generation);
        var list = new List<UsbDevice>();
        using var searcher = new ManagementObjectSearcher(@"SELECT DeviceID, Name FROM Win32_PnPEntity WHERE DeviceID LIKE 'USB\\%'");
        foreach (ManagementObject mo in searcher.Get())
        {
            using (mo)
            {
                var id = mo["DeviceID"] as string;
                if (string.IsNullOrEmpty(id) || id.StartsWith(@"USB\ROOT_HUB", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                list.Add(new UsbDevice(id, mo["Name"] as string ?? id));
            }
        }

        // Stored with the generation it started in, so a change that arrived during the query leaves it stale.
        lock (CacheLock)
        {
            _cached = list;
            _cachedGeneration = generation;
            _cachedAt = DateTime.UtcNow;
        }

        return list;
    }

    /// <summary>
    /// Present USB devices for display and ranking in the settings window: the last <see cref="List"/> when no device
    /// has changed since and it is under 30 seconds old, otherwise queried now. The age limit covers a missed change
    /// notification. Switching on a hub change always uses <see cref="List"/>.
    /// </summary>
    public static List<UsbDevice> Recent()
    {
        if (DemoHardware.On)
        {
            return DemoUsb.List();
        }

        lock (CacheLock)
        {
            bool fresh = _cached != null
                      && _cachedGeneration == Interlocked.Read(ref _generation)
                      && DateTime.UtcNow - _cachedAt < MaxAge;
            if (fresh)
            {
                return new List<UsbDevice>(_cached!);
            }
        }

        return List();
    }

    public static bool IsPresent(string deviceId, bool exactPort) => IsPresent(List(), deviceId, exactPort);

    // ---- change notifications ------------------------------------------------------------------
    /// <summary>The WMI watcher; null in a capture demo, where <see cref="DemoUsb.Changed"/> stands in for it.</summary>
    readonly ManagementEventWatcher? _watcher;

    /// <summary>Raised (on a WMI thread) whenever any device is added or removed.</summary>
    public event Action? Changed;

    public UsbDevices()
    {
        if (DemoHardware.On)
        {
            DemoUsb.Changed += OnDeviceChanged;
            return;
        }

        _watcher = new ManagementEventWatcher(new WqlEventQuery("SELECT * FROM Win32_DeviceChangeEvent"));
        _watcher.EventArrived += (_, _) => OnDeviceChanged();
        _watcher.Start();
    }

    /// <summary>A device came or went: the remembered list is stale now, and listeners re-check.</summary>
    void OnDeviceChanged()
    {
        Interlocked.Increment(ref _generation);
        Changed?.Invoke();
    }

    public void Dispose()
    {
        DemoUsb.Changed -= OnDeviceChanged;
        if (_watcher == null)
        {
            return;
        }

        try { _watcher.Stop(); } catch { }
        _watcher.Dispose();
    }
}
