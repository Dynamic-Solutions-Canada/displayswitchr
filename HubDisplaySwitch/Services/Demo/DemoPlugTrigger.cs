namespace HubDisplaySwitch.Services.Demo;

/// <summary>
/// The capture demo's stand-in for plugging the hub in: two named events the Store capture script sets
/// (<see cref="PlugEventName"/>, <see cref="UnplugEventName"/>), which plug the fixture's hub in or out
/// through <see cref="DemoUsb"/>. The switch engine then sees the change as it would see a real one, and
/// runs its usual path: hub check, debounce, switch and popup.
/// <para>
/// The events exist only while the demo is on (<see cref="DemoStartup"/> starts this), so a normal run
/// has nothing another program could set. They are in the session's <c>Local\</c> namespace: the script
/// must set them from the signed-in desktop session, as <c>shots.ps1</c> does.
/// </para>
/// </summary>
public static class DemoPlugTrigger
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>Set this event to plug the hub in.</summary>
    public const string PlugEventName = @"Local\HubDisplaySwitch.CaptureDemo.Plug";

    /// <summary>Set this event to take the hub out.</summary>
    public const string UnplugEventName = @"Local\HubDisplaySwitch.CaptureDemo.Unplug";

    /// <summary>
    /// Create both events and wait on them on a background thread for the rest of the process. The thread
    /// is a background one, so it never keeps the app from exiting. Call once.
    /// </summary>
    public static void Start()
    {
        var plug = new EventWaitHandle(false, EventResetMode.AutoReset, PlugEventName);
        var unplug = new EventWaitHandle(false, EventResetMode.AutoReset, UnplugEventName);
        var thread = new Thread(() => Listen(plug, unplug))
        {
            IsBackground = true,
            Name = "Capture demo plug trigger",
        };
        thread.Start();
        Logger.Warn("Capture demo plug trigger listening on {Plug} and {Unplug}", PlugEventName, UnplugEventName);
    }

    /// <summary>Plug or unplug the hub each time one of the events is set.</summary>
    static void Listen(EventWaitHandle plug, EventWaitHandle unplug)
    {
        var handles = new WaitHandle[] { plug, unplug };
        while (true)
        {
            int which = WaitHandle.WaitAny(handles);
            try
            {
                if (which == 0)
                {
                    DemoUsb.Plug();
                }
                else
                {
                    DemoUsb.Unplug();
                }
            }
            catch (Exception ex)
            {
                // The engine's own handler normally catches its errors; one that escapes must not end the trigger.
                Logger.Error(ex, "Capture demo plug trigger failed");
            }
        }
    }
}
