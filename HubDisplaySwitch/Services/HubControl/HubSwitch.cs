using HubDisplaySwitch.Services.Demo;

namespace HubDisplaySwitch.Services.HubControl;

/// <summary>
/// Reads whether a USB hub is on, and turns it off and on through the tasks its approval created
/// (<see cref="HubPermissions"/>). Reading needs no rights and takes microseconds. A hub that is off stays in Windows'
/// device list, so the switch engine still sees it as connected; only what is plugged into it disappears.
/// </summary>
public static class HubSwitch
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    const uint Started = 0x8;                        // DN_STARTED
    const uint ProblemWillBeRemoved = 21;            // CM_PROB_WILL_BE_REMOVED: stopped in place, waiting to be started
    const string KeyboardClass = "{4d36e96b-e325-11ce-bfc1-08002be10318}";
    const string Hardware = @"ROOT\ACPI_HAL\";        // everything that is really in or on the PC hangs under this
    const string MouseClass = "{4d36e96f-e325-11ce-bfc1-08002be10318}";

    /// <summary>Whether the hub is plugged into its port, and on or off.</summary>
    public static HubState State(string deviceId)
    {
        if (DemoHardware.On)
        {
            return DemoUsb.HubStateOf(deviceId);
        }

        if (!PnpDevices.TryFind(deviceId, out uint node)
            || !PnpDevices.TryGetStatus(node, out uint status, out uint problem))
        {
            return HubState.Absent;
        }

        if ((status & Started) != 0)
        {
            return HubState.On;
        }

        return problem switch
        {
            ProblemWillBeRemoved => HubState.Off,
            0 => HubState.Changing,
            _ => HubState.Unavailable,   // disabled by the user, or not working; not this app's doing
        };
    }

    /// <summary>Start turning the hub off or on. Poll <see cref="State"/> for the result, usually within a second.</summary>
    /// <returns>Ends once Windows has been asked, not when the hub is off or on.</returns>
    public static Task Set(string deviceId, bool off)
    {
        if (DemoHardware.On)
        {
            DemoUsb.SetHubOff(deviceId, off);
            return Task.CompletedTask;
        }

        return StartAsync(deviceId, off);
    }

    static async Task StartAsync(string deviceId, bool off)
    {
        bool started = await HubPermissions.StartTaskAsync(deviceId, off).ConfigureAwait(false);
        if (!started)
        {
            Logger.Warn("Couldn't start the task that turns {State} {Hub}", off ? "off" : "on", deviceId);
        }
    }

    /// <summary>
    /// True when a working keyboard and a working mouse (or touchpad) would remain with these hubs off. A best effort:
    /// some devices, such as a receiver or a headset with media keys, also present themselves as a keyboard. Virtual
    /// ones that a program installs, such as a mouse maker's, don't count.
    /// </summary>
    public static bool OtherInputsRemain(IReadOnlyCollection<string> hubIds)
    {
        if (DemoHardware.On)
        {
            return true;
        }

        try
        {
            return new[] { KeyboardClass, MouseClass }.All(deviceClass =>
                PnpDevices.OfClass(deviceClass).Any(id => State(id) == HubState.On && IsHardwareOutside(id, hubIds)));
        }
        catch (InvalidOperationException ex)
        {
            Logger.Warn(ex, "Couldn't look for another keyboard and mouse; assuming there is none");
            return false;
        }
    }

    /// <summary>True when <paramref name="deviceId"/> is the hub itself or plugged into it, directly or through another hub.</summary>
    public static bool IsUnder(string deviceId, string hubId) =>
        string.Equals(deviceId, hubId, StringComparison.OrdinalIgnoreCase)
        || (!DemoHardware.On && IsUnderAny(deviceId, [hubId]));

    static bool IsUnderAny(string deviceId, IReadOnlyCollection<string> hubIds) =>
        Chain(deviceId).Any(id => hubIds.Contains(id, StringComparer.OrdinalIgnoreCase));

    /// <summary>True for a real device, not one that only exists in software, that isn't on any of the hubs.</summary>
    static bool IsHardwareOutside(string deviceId, IReadOnlyCollection<string> hubIds)
    {
        var chain = Chain(deviceId).ToList();
        return chain.Any(id => id.StartsWith(Hardware, StringComparison.OrdinalIgnoreCase))
            && !chain.Any(id => hubIds.Contains(id, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The ids of the device and of everything it is plugged into, up to the PC itself.</summary>
    static IEnumerable<string> Chain(string deviceId)
    {
        bool found = PnpDevices.TryFind(deviceId, out uint node);
        while (found)
        {
            yield return PnpDevices.Id(node);
            found = PnpDevices.TryGetParent(node, out node);
        }
    }
}
