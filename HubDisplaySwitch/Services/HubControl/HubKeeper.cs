using HubDisplaySwitch.Classes.Settings;
using HubDisplaySwitch.Models;
using Microsoft.UI.Dispatching;

namespace HubDisplaySwitch.Services.HubControl;

/// <summary>
/// Keeps each hub that a setup turns off (<see cref="Setup.TurnOffHubs"/>) or keeps for itself
/// (<see cref="Setup.OnlyOnHubs"/>) the way the setup in use wants it. The rules, all leaning towards leaving people
/// a keyboard that works:
/// <list type="bullet">
/// <item>Hubs come back on as soon as a switch starts, and are turned off only once a switch has succeeded.
/// While no setup is in use, such as after a failed switch, every hub is on.</item>
/// <item>A hub is left on when no other keyboard and mouse would remain, or when the setup switches on it.</item>
/// <item>A hub that is unplugged and plugged back in stays on until the next switch: the way back for someone at a
/// hub that is off.</item>
/// <item>Every hub is on when the app exits.</item>
/// </list>
/// Runs on the UI thread. Turning a hub off or on takes up to a few seconds, so a timer checks the result and retries.
/// </summary>
public sealed class HubKeeper : IDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    const int CheckMs = 500;
    const int ChecksPerTry = 40;     // 20 s for a try: Windows takes 5 to refuse, and a hub that is forced off up to 12 to return
    const int MaxTries = 3;
    const int ReturnChecks = 20;     // 10 s for Windows to find the devices on a hub that is on again
    const int ResumeGraceMs = 30_000;
    static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(3);

    readonly DispatcherQueueTimer _check;

    /// <summary>Running for a while after the PC wakes, when USB devices can disappear and return by themselves.</summary>
    readonly DispatcherQueueTimer _resumeGrace;

    /// <summary>The hubs to keep off now.</summary>
    List<HubRef> _wanted = new();

    /// <summary>The setup whose switch succeeded last; null while a switch runs or after one failed.</summary>
    string? _settledId;

    /// <summary>
    /// Every hub this app has kept off since the start, including one an earlier run left off, so one taken off its
    /// setup still comes back on.
    /// </summary>
    readonly Dictionary<string, HubRef> _turnedOff = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Hubs that were seen unplugged since the last switch; left on when they return.</summary>
    readonly HashSet<string> _leftOn = new(StringComparer.OrdinalIgnoreCase);

    readonly Dictionary<string, Progress> _progress = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What can't be seen because of this app.</summary>
    readonly HiddenDevices _hidden = new(ReturnChecks);

    /// <summary>The tries made to bring one hub to one state.</summary>
    sealed class Progress
    {
        public bool Off { get; init; }
        public int Tries { get; set; }
        public int ChecksLeft { get; set; }
        public bool GaveUp { get; set; }
    }

    /// <summary>
    /// The devices that are missing only because this app turned their hub off or is about to, the hub included. They
    /// count as connected: coming back is not somebody plugging them in. <see cref="Revealed"/> is raised when some no
    /// longer count.
    /// </summary>
    public IEnumerable<UsbDevice> HiddenDevices => _hidden.All;

    /// <summary>Raised when the devices that are really there have to be looked at again.</summary>
    public event Action? Revealed;

    /// <summary>True while a hub can still go off, even when it is wanted on by now.</summary>
    public bool IsTurningOff(string deviceId) => _hidden.IsTurningOff(deviceId);

    /// <summary>Raised once when a hub can't be brought to the state the setup wants.</summary>
    public event Action<HubRef, HubProblem>? Failed;

    /// <summary>Raised when a hub may have turned off or on, for views that show it.</summary>
    public event Action? Changed;

    public HubKeeper(DispatcherQueue dispatcher)
    {
        _hidden.Ended += () => Revealed?.Invoke();

        _check = dispatcher.CreateTimer();
        _check.Interval = TimeSpan.FromMilliseconds(CheckMs);
        _check.Tick += (_, _) => Check(timer: true);

        _resumeGrace = dispatcher.CreateTimer();
        _resumeGrace.Interval = TimeSpan.FromMilliseconds(ResumeGraceMs);
        _resumeGrace.IsRepeating = false;
        _resumeGrace.Tick += (_, _) => Check();
    }

    /// <summary>A switch to <paramref name="setup"/> begins: turn on every hub it doesn't keep off, and turn none off yet.</summary>
    public void SwitchStarted(Setup setup)
    {
        _settledId = null;
        StartOver(StillWanted(setup));
    }

    /// <summary>The switch failed, so no setup is in use: turn every hub on.</summary>
    public void SwitchFailed() => StartOver([]);

    /// <summary><paramref name="setup"/> is in place: turn off the hubs it lists.</summary>
    public void SetupInPlace(Setup setup)
    {
        _settledId = setup.Id;
        StartOver(HubsToTurnOff(setup));
    }

    /// <summary>
    /// The setups were edited. An added hub is turned off at once when its setup is in place; a removed one comes back.
    /// </summary>
    /// <param name="active">The active setup, or null when it no longer exists.</param>
    public void SetupsChanged(Setup? active)
    {
        _wanted = active == null ? new()
                : active.Id == _settledId ? HubsToTurnOff(active)
                : StillWanted(active);
        Check();
    }

    /// <summary>Permission was given: try again to turn off the hubs that were given up on.</summary>
    public void TryAgain()
    {
        foreach (var (id, _) in _progress.Where(p => p.Value.GaveUp).ToList())
        {
            _progress.Remove(id);
        }

        Check();
    }

    /// <summary>A USB device came or went.</summary>
    public void DevicesChanged() => Check();

    /// <summary>
    /// The PC woke up. USB devices can be found afresh then, which turns a hub back on, so the setup's hubs are turned
    /// off again; for a while, one that disappears doesn't count as unplugged.
    /// </summary>
    public void Resumed()
    {
        _resumeGrace.Stop();
        _resumeGrace.Start();
        StartOver(_wanted);
    }

    /// <summary>
    /// Turn every hub back on and wait briefly for it; an exit step. One that is still being turned off comes back on
    /// by itself after the app is gone, because the task that turns it on waits for the one that turns it off.
    /// </summary>
    public void Dispose()
    {
        _check.Stop();
        _resumeGrace.Stop();
        _wanted = new();

        var off = Known().Where(IsOffOrTurningOff).ToList();
        var deadline = DateTime.UtcNow + ExitWait;
        var starting = new List<Task>();
        foreach (var hub in off)
        {
            Logger.Info("Turning {Hub} back on before exiting", hub.Name);
            starting.Add(HubSwitch.Set(hub.DeviceId, off: false));
        }

        // The tasks have to be started before the app is gone.
        Task.WaitAll(starting.ToArray(), ExitWait);
        while (off.Any(h => HubSwitch.State(h.DeviceId) == HubState.Off) && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(50);
        }
    }

    // ---- what should be off --------------------------------------------------------------------
    /// <summary>
    /// The hubs to keep off for a setup: the ones it turns off, and the ones other setups keep for themselves. Without
    /// any that carries the device the setup switches on: turning that off would end the setup, which would turn it on
    /// again, over and over.
    /// </summary>
    List<HubRef> HubsToTurnOff(Setup setup) =>
        setup.TurnOffHubs
            .Concat(KeptForOthers(setup).Select(k => k.Hub))
            .Where(h => !SwitchesOn(setup, h))
            .ToList();

    /// <summary>
    /// The hubs that are off for <paramref name="setup"/> only because another setup keeps them for itself, each once,
    /// with that setup. A hub this setup lists itself follows its own choice instead.
    /// </summary>
    public static List<(HubRef Hub, Setup Owner)> KeptForOthers(Setup setup) =>
        SettingsManager.Current.Setups
            .Where(s => s.Id != setup.Id)
            .SelectMany(s => s.OnlyOnHubs.Select(h => (Hub: h, Owner: s)))
            .Where(k => !setup.ControlledHubs.Any(own => Same(own, k.Hub)))
            .DistinctBy(k => k.Hub.DeviceId, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>True when one of the devices that trigger the setup is this hub, or is plugged into it.</summary>
    public bool SwitchesOn(Setup setup, HubRef hub)
    {
        if (!setup.UsesHubs)
        {
            return false;
        }

        bool IsTrigger(UsbDevice device) =>
            setup.Hubs.Any(trigger => UsbDevices.IsPresent([device], trigger.DeviceId, trigger.ExactPort));

        // The hub itself is checked by id, so this holds while it is unplugged too, and what was on it when it was
        // turned off can't be seen now.
        if (IsTrigger(new UsbDevice(hub.DeviceId, hub.Name)) || _hidden.On(hub.DeviceId).Any(IsTrigger))
        {
            return true;
        }

        try
        {
            return UsbDevices.Recent()
                .Where(IsTrigger)
                .Any(d => HubSwitch.IsUnder(d.DeviceId, hub.DeviceId));
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Couldn't check what is plugged into {Hub}; leaving it on", hub.Name);
            return true;
        }
    }

    /// <summary>
    /// The hubs that are off now, or about to be, and that <paramref name="setup"/> also turns off, so they don't flick on between the
    /// two. One that is on, such as one plugged back in, waits for the switch to succeed like any other.
    /// </summary>
    List<HubRef> StillWanted(Setup setup) =>
        HubsToTurnOff(setup)
            .Where(h => _wanted.Any(w => Same(w, h)) && IsOffOrTurningOff(h))
            .ToList();

    bool IsOffOrTurningOff(HubRef hub) =>
        IsTurningOff(hub.DeviceId) || HubSwitch.State(hub.DeviceId) is HubState.Off or HubState.Changing;

    /// <summary>Every hub this app may have turned off, including by an earlier run that ended without turning it on.</summary>
    List<HubRef> Known() =>
        SettingsManager.Current.Setups.SelectMany(s => s.ControlledHubs)
            .Concat(_wanted)
            .Concat(_turnedOff.Values)
            .DistinctBy(h => h.DeviceId, StringComparer.OrdinalIgnoreCase)
            .ToList();

    static bool Same(HubRef a, HubRef b) => a.DeviceId.Equals(b.DeviceId, StringComparison.OrdinalIgnoreCase);

    // ---- making it so --------------------------------------------------------------------------
    void StartOver(List<HubRef> wanted)
    {
        _wanted = wanted;
        _leftOn.Clear();
        _progress.Clear();
        Check();
    }

    /// <summary>Compares every hub with what is wanted, acts on the difference, and keeps checking while one is on its way.</summary>
    /// <param name="timer">True for the timer's own checks, the only ones that count towards a try's time.</param>
    void Check(bool timer = false)
    {
        bool busy = false;
        foreach (var hub in Known())
        {
            var state = HubSwitch.State(hub.DeviceId);
            busy |= _hidden.Update(hub.DeviceId, state, timer);
            busy |= CheckHub(hub, state, timer);
        }

        if (busy && !_check.IsRunning)
        {
            _check.Start();
        }
        else if (!busy)
        {
            _check.Stop();
        }
    }

    /// <summary>Brings one hub closer to what is wanted. Returns true while it needs checking again.</summary>
    bool CheckHub(HubRef hub, HubState state, bool timer)
    {
        bool wantOff = _wanted.Any(w => Same(w, hub)) && !_leftOn.Contains(hub.DeviceId);
        if (wantOff)
        {
            _turnedOff[hub.DeviceId] = hub;
        }

        if (state == HubState.Absent)
        {
            // Being forced off: it is about to return.
            if (IsTurningOff(hub.DeviceId))
            {
                CountDown(hub, timer);
                return true;
            }

            if (!_resumeGrace.IsRunning)
            {
                _hidden.Forget(hub.DeviceId);
                if (wantOff)
                {
                    Logger.Info("{Hub} isn't plugged in; it stays on when it returns, until the next switch", hub.Name);
                    _leftOn.Add(hub.DeviceId);
                }
            }

            EndProgress(hub);
            return false;
        }

        if (state == HubState.Unavailable)
        {
            // Can last a moment while the hub is forced off; otherwise there is nothing to do for it.
            if (IsTurningOff(hub.DeviceId))
            {
                CountDown(hub, timer);
                return true;
            }

            EndProgress(hub);
            return false;
        }

        if (state == (wantOff ? HubState.Off : HubState.On))
        {
            if (_progress.Remove(hub.DeviceId))
            {
                Logger.Info(wantOff ? "Turned off {Hub}" : "Turned on {Hub}", hub.Name);
                Changed?.Invoke();
            }

            return false;
        }

        // A change of mind starts the tries again.
        if (!_progress.TryGetValue(hub.DeviceId, out var progress) || progress.Off != wantOff)
        {
            _progress[hub.DeviceId] = progress = new Progress { Off = wantOff };
        }

        return Advance(hub, progress, timer);
    }

    /// <summary>Lets the current try's time run while the hub is out of reach.</summary>
    void CountDown(HubRef hub, bool timer)
    {
        if (timer && _progress.TryGetValue(hub.DeviceId, out var progress) && progress.ChecksLeft > 0)
        {
            progress.ChecksLeft--;
        }
    }

    /// <summary>Stops trying, because the hub can't be turned off or on now.</summary>
    void EndProgress(HubRef hub)
    {
        if (_progress.Remove(hub.DeviceId))
        {
            Changed?.Invoke();
        }
    }

    /// <summary>Waits for the current try, starts the next one, or gives up. Returns true while there is something to wait for.</summary>
    bool Advance(HubRef hub, Progress progress, bool timer)
    {
        if (progress.GaveUp)
        {
            return false;
        }

        if (progress.ChecksLeft > 0)
        {
            progress.ChecksLeft -= timer ? 1 : 0;
            return true;
        }

        if (progress.Tries >= MaxTries)
        {
            GiveUp(hub, progress, progress.Off ? HubProblem.StayedOn : HubProblem.StayedOff);
            return false;
        }

        if (progress.Off && !HubSwitch.OtherInputsRemain(_wanted.Select(h => h.DeviceId).ToList()))
        {
            GiveUp(hub, progress, HubProblem.NoOtherInputs);
            return false;
        }

        progress.Tries++;
        progress.ChecksLeft = ChecksPerTry;
        if (progress.Off)
        {
            _hidden.Starting(hub.DeviceId, hub.Name, ChecksPerTry);
        }

        _ = HubSwitch.Set(hub.DeviceId, progress.Off);
        return true;
    }

    void GiveUp(HubRef hub, Progress progress, HubProblem problem)
    {
        progress.GaveUp = true;
        Logger.Warn("{Hub}: {Problem}", hub.Name, problem);
        Failed?.Invoke(hub, problem);
    }
}
