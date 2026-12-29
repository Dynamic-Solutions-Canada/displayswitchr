using HubDisplaySwitch.Classes.Settings;
using WinUIAppKit.Localization;
using HubDisplaySwitch.Models;
using HubDisplaySwitch.Services.HubControl;
using HubDisplaySwitch.ViewModels;
using Microsoft.UI.Dispatching;

namespace HubDisplaySwitch.Services;

public enum OsdState { Working, Done, Error }

/// <summary>Why a switch happened. The values are <see cref="UiText"/> keys: logged as-is, translated in the popup.</summary>
public static class SwitchReason
{
    public const string Manual = "Switched manually", AppStarted = "App started", HubConnected = "Hub connected",
                        HubDisconnected = "Hub disconnected", PreviousSetup = "Hub disconnected · previous setup",
                        HomeAssistant = "Switched from Home Assistant", Shortcut = "Switched by keyboard shortcut";
}

/// <summary>
/// Watches USB hubs, decides which setup should be active, and runs the switch sequence:
///   Apply layout ─► (wait for display ⟲) ─► Settle: refresh rates + audio until stable ─► Done
///                ─► Background: keep re-checking refresh/audio quietly for ~30 s.
/// Rules: the most recently connected hub's setup wins; when its hub goes, fall back to the previous
/// still-connected hub's setup, then the default setup. At startup, setups higher in the list win.
/// When a display wakes up or starts offering different modes later (a TV turned on hours after the switch),
/// the active setup's refresh rates and audio are re-checked the same quiet way.
/// Runs on the UI thread (DispatcherQueue timers). Reads settings live from <see cref="SettingsManager.Current"/>.
/// </summary>
public sealed class SwitchEngine : IDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    static UserSettings Settings => SettingsManager.Current;

    /// <summary>The setup most recently applied (automatically or manually).</summary>
    public Setup? Active { get; private set; }
    public bool IsSwitching => _phase is Phase.Apply or Phase.WaitForDisplay or Phase.Settle;

    public event Action? StateChanged;
    public event Action<string, string, OsdState>? Popup;

    readonly DispatcherQueue _dispatcher;
    readonly UsbDevices? _usb;

    /// <summary>Turns off the hubs the setup in use lists, and turns them back on.</summary>
    readonly HubKeeper _hubKeeper;
    readonly DispatcherQueueTimer _debounce;
    readonly DispatcherQueueTimer _step;
    readonly DispatcherQueueTimer _displayCheck;

    /// <summary>
    /// The last displays seen, without their current refresh rates (see <see cref="DisplaySignature"/>).
    /// Null until the first read. A change means a display was connected, woke up or now offers other modes.
    /// </summary>
    string? _displaySignature;

    /// <summary>Setup id → when its hub was connected (for "last connected wins").</summary>
    readonly Dictionary<string, DateTime> _connectedAt = new();
    string? _desiredId;

    enum Phase { Idle, Apply, WaitForDisplay, Settle, Background }
    Phase _phase = Phase.Idle;

    /// <summary>True while Windows shows the lock screen; only for the log (switching still happens).</summary>
    bool _locked;
    Setup? _target;
    string _reason = "";
    int _attempts, _ticks, _stable;
    bool _outDone, _micDone;
    bool AudioDone => _outDone && _micDone;

    const int ApplyDelayMs = 250;                           // let the popup paint before screens go blank
    const int DisplayRetryMs = 2500, DisplayRetries = 24;  // wait up to ~60 s for a TV to wake
    const int SettleMs = 1500, SettleStable = 2, SettleMaxTicks = 20;
    const int BackgroundMs = 3000, BackgroundTicks = 10, BackgroundStable = 4;
    // Display notices come in bursts (a TV turning on disconnects and reconnects within ~4 s), so wait for quiet.
    const int DisplayCheckDelayMs = 2000;

    public SwitchEngine(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        _debounce = dispatcher.CreateTimer();
        _debounce.Interval = TimeSpan.FromMilliseconds(400);
        _debounce.IsRepeating = false;
        _debounce.Tick += (_, _) => CheckHubs(initial: false);

        _step = dispatcher.CreateTimer();
        _step.Tick += (_, _) => Step();

        _displayCheck = dispatcher.CreateTimer();
        _displayCheck.Interval = TimeSpan.FromMilliseconds(DisplayCheckDelayMs);
        _displayCheck.IsRepeating = false;
        _displayCheck.Tick += (_, _) => CheckDisplays();

        _hubKeeper = new HubKeeper(dispatcher);
        _hubKeeper.Failed += ShowHubProblem;
        _hubKeeper.Changed += () => StateChanged?.Invoke();
        _hubKeeper.Revealed += () => { _debounce.Stop(); _debounce.Start(); };

        try
        {
            _usb = new UsbDevices();
            // Any device change: a hub may have come or gone, and a display connecting is a device change too.
            _usb.Changed += () => _dispatcher.TryEnqueue(() =>
            {
                _debounce.Stop();
                _debounce.Start();
                DisplaysChanged();
            });
        }
        catch (Exception ex) { Logger.Error(ex, "Couldn't watch USB devices"); }
    }

    public void Start()
    {
        RecordDisplays("Displays at start");
        CheckHubs(initial: true);
    }

    // ---- session lock --------------------------------------------------------------------------
    /// <summary>
    /// Call when Windows locks or unlocks the session. Logged with the displays, and switches made while
    /// locked say so, so a sign-in screen that comes up without its PIN box can be matched with a switch.
    /// </summary>
    public void SessionLockChanged(bool locked)
    {
        _locked = locked;
        var states = ReadDisplays();
        string displays = states == null ? "unknown" : DescribeDisplays(states, Active);
        Logger.Info(locked ? "PC locked; displays: {Displays}" : "PC unlocked; displays: {Displays}", displays);
    }

    /// <summary>Call when the PC wakes up: USB devices can come back on by themselves then.</summary>
    public void Resumed() => _hubKeeper.Resumed();

    // ---- hubs a setup turns off ----------------------------------------------------------------
    /// <summary>Call when Windows' permission to turn off a hub was given: tries the hubs that failed again.</summary>
    public void RetryHubs() => _hubKeeper.TryAgain();

    /// <summary>True while a hub, by its device id, can still go off, even when it is wanted on by now.</summary>
    public bool IsTurningOff(string deviceId) => _hubKeeper.IsTurningOff(deviceId);

    /// <summary>True when the setup switches on this hub or on something plugged into it, so it never turns it off.</summary>
    public bool SwitchesOn(Setup setup, HubRef hub) => _hubKeeper.SwitchesOn(setup, hub);

    // ---- displays waking up --------------------------------------------------------------------
    /// <summary>
    /// Call when Windows reports a display or device change. After the burst settles, the displays are read
    /// again; if one was connected, woke up or offers other modes, the active setup is re-checked.
    /// </summary>
    public void DisplaysChanged()
    {
        _displayCheck.Stop();
        _displayCheck.Start();
    }

    /// <summary>
    /// Compares the displays with the last read. A change in which displays are connected or on, their
    /// resolution or the modes they offer re-checks the active setup's refresh rates and audio. The current
    /// refresh rate is left out of the comparison, so a rate changed by hand stays until a display changes.
    /// </summary>
    void CheckDisplays()
    {
        var states = ReadDisplays();
        if (states == null)
        {
            return;
        }

        string signature = DisplaySignature(states);
        if (signature == _displaySignature)
        {
            return;
        }

        // Always keep the latest reading, so the app's own switches never look like a change later.
        _displaySignature = signature;
        Logger.Info("Displays changed: {Displays}", DescribeDisplays(states, Active));

        var setup = Active;
        if (setup == null || IsSwitching)
        {
            return;   // a switch in progress settles the displays itself
        }

        if (Settings.Paused)
        {
            Logger.Info("Paused; not re-checking '{Setup}'", setup.Name);
            return;
        }

        Recheck(setup);
    }

    /// <summary>Runs the quiet background checks again for a setup that is already in place.</summary>
    void Recheck(Setup setup)
    {
        Logger.Info("Re-checking refresh rates and audio for '{Setup}'", setup.Name);
        _target = setup;
        _outDone = setup.AudioName.Length == 0;
        _micDone = setup.MicName.Length == 0;
        Go(Phase.Background, BackgroundMs);
        StateChanged?.Invoke();
    }

    /// <summary>Reads the displays and logs them with <paramref name="context"/>; the reading becomes the baseline.</summary>
    void RecordDisplays(string context)
    {
        var states = ReadDisplays();
        if (states == null)
        {
            return;
        }

        _displaySignature = DisplaySignature(states);
        Logger.Info("{Context}: {Displays}", context, DescribeDisplays(states, Active ?? _target));
    }

    static List<DisplayState>? ReadDisplays()
    {
        try
        {
            return DisplayConfig.GetDisplayStates();
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Couldn't read the displays");
            return null;
        }
    }

    /// <summary>Everything about the displays that a wake-up or mode change alters, except the current refresh rate.</summary>
    static string DisplaySignature(IEnumerable<DisplayState> states) =>
        string.Join(";", states
            .OrderBy(d => d.Id, StringComparer.OrdinalIgnoreCase)
            .Select(d => $"{d.Id}|{d.Active}|{d.Width}x{d.Height}|{d.MaxHz}|{d.LargestWidth}x{d.LargestHeight}"));

    /// <summary>
    /// A log line such as "LG TV: on, 3840x2160 at 60 Hz (offers up to 120 Hz, largest 4096x2160) · BenQ: connected, off",
    /// plus any of the setup's displays that Windows doesn't report at all.
    /// </summary>
    static string DescribeDisplays(List<DisplayState> states, Setup? setup)
    {
        var parts = states.Select(d => d.Active
            ? $"{d.Name}: on, {d.Width}x{d.Height} at {d.Hz} Hz (offers up to {d.MaxHz} Hz, largest {d.LargestWidth}x{d.LargestHeight})"
            : $"{d.Name}: connected, off").ToList();

        if (setup != null)
        {
            foreach (var missing in setup.Displays.Where(d => !states.Any(s => IsSameDisplay(s, d))))
            {
                parts.Add($"{missing.Name}: not detected");
            }
        }

        return parts.Count == 0 ? "none" : string.Join(" · ", parts);
    }

    static bool IsSameDisplay(DisplayState state, DisplayRef display) =>
        (display.Id.Length > 0 && display.Id.Equals(state.Id, StringComparison.OrdinalIgnoreCase))
        || display.Name.Equals(state.Name, StringComparison.OrdinalIgnoreCase);

    // ---- hubs ----------------------------------------------------------------------------------
    public bool IsHubConnected(Setup s) => _connectedAt.ContainsKey(s.Id);

    void CheckHubs(bool initial)
    {
        if (!initial)
        {
            _hubKeeper.DevicesChanged();
        }

        List<UsbDevice> devices;
        try { devices = [.. UsbDevices.List(), .. _hubKeeper.HiddenDevices]; }
        catch (Exception ex) { Logger.Error(ex, "USB query failed"); return; }

        var hubSetups = Settings.Setups.Where(s => s.UsesHubs).ToList();
        string? newlyConnected = null;
        for (int i = 0; i < hubSetups.Count; i++)
        {
            var s = hubSetups[i];
            bool present = s.Hubs.Any(h => UsbDevices.IsPresent(devices, h.DeviceId, h.ExactPort));
            if (present && !_connectedAt.ContainsKey(s.Id))
            {
                // At startup, order by list position (higher in the list = more recent = wins).
                _connectedAt[s.Id] = initial ? DateTime.MinValue.AddMinutes(hubSetups.Count - i) : DateTime.Now;
                if (!initial) { Logger.Info("Hub for '{Setup}' connected", s.Name); newlyConnected = s.Id; }
            }
            else if (!present && _connectedAt.Remove(s.Id))
            {
                Logger.Info("Hub for '{Setup}' disconnected", s.Name);
            }
        }
        foreach (var gone in _connectedAt.Keys.Where(id => hubSetups.All(s => s.Id != id)).ToList())
        {
            _connectedAt.Remove(gone);
        }

        var desired = Desired();
        if (initial)
        {
            _desiredId = desired?.Id;
            Logger.Info("Start: hubs connected for [{Hubs}]; setup = {Setup}",
                string.Join(", ", hubSetups.Where(IsHubConnected).Select(s => s.Name)), desired?.Name ?? "(none)");
            bool mayApply = desired != null && Settings.ApplyOnStart && !Settings.Paused;
            if (hubSetups.Count == 0)
            {
                // Nothing switches automatically, so the screens stay as they are: only work out which setup they
                // already match, so the flyout and Home Assistant show it, and give that one the quiet re-checks.
                Active = Settings.Setups.FirstOrDefault(IsAlreadyApplied);
                Logger.Info("Start: no setup uses a hub; leaving the screens as they are (matches {Setup})", Active?.Name ?? "no setup");
                if (Active != null)
                {
                    Recheck(Active);
                    _hubKeeper.SetupInPlace(Active);
                }
            }
            else if (mayApply && !IsAlreadyApplied(desired!))
            {
                Apply(desired!, SwitchReason.AppStarted);
            }
            else
            {
                Active ??= desired;
                if (desired == null)
                {
                    // No setup at all; nothing to log.
                }
                else if (!mayApply)
                {
                    Logger.Info("Not applying '{Setup}' at start (switching on start is off, or paused)", desired.Name);
                }
                else
                {
                    // In place, but after a restart a TV can still be settling on its modes (or come back at
                    // Windows' saved 60 Hz), so run the quiet background checks once without a popup or switch.
                    Logger.Info("'{Setup}' is already in place; nothing to switch", desired.Name);
                    Recheck(desired);
                    _hubKeeper.SetupInPlace(desired);
                }
            }

            // A hub left off by a run that ended without its exit steps comes back on, unless a setup in place keeps it off.
            _hubKeeper.DevicesChanged();
        }
        else if (desired?.Id != _desiredId)
        {
            _desiredId = desired?.Id;
            if (desired != null && !Settings.Paused)
            {
                Apply(desired, desired.Id == newlyConnected ? SwitchReason.HubConnected
                             : desired.IsDefault ? SwitchReason.HubDisconnected : SwitchReason.PreviousSetup);
            }
        }
        StateChanged?.Invoke();
    }

    /// <summary>
    /// True when the setup is fully in effect already: exactly its displays are on, its main display is
    /// primary, each is where it was captured (when the setup has an arrangement), refresh rates match its
    /// preferences, and its playback/recording devices are the defaults.
    /// Used at startup so restarts (sign-in, updates) don't switch or show a popup when nothing would change.
    /// </summary>
    static bool IsAlreadyApplied(Setup s)
    {
        try
        {
            var active = DisplayConfig.GetMonitors().Where(m => m.Active).ToList();
            bool Matches(MonitorInfo m, DisplayRef d) =>
                (d.Id.Length > 0 && d.Id.Equals(m.Id, StringComparison.OrdinalIgnoreCase)) || d.Name.Equals(m.Name, StringComparison.OrdinalIgnoreCase);

            if (s.Displays.Count == 0 || active.Count != s.Displays.Count)
            {
                return false;
            }

            if (!s.Displays.All(d => active.Any(m => Matches(m, d))))
            {
                return false;
            }

            if (s.Mirror && s.Displays.Count > 1)
            {
                return false;   // can't cheaply verify cloning; just apply
            }

            if (s.Displays.Count > 1 && s.Main is { } main && !DisplayConfig.IsPrimary(main.Id, main.Name))
            {
                return false;
            }

            if (s.HasArrangement && !ArrangementInPlace(s))
            {
                return false;
            }

            foreach (var m in active)
            {
                var d = s.Displays.First(x => Matches(m, x));
                if (DisplayConfig.RefreshRateNeedsChange(m.Id, m.Name, d.RefreshRate))
                {
                    return false;
                }
            }

            bool IsDefault(AudioFlow flow, string id, string name) =>
                name.Length == 0 ||
                AudioDevices.CurrentDefault(flow) is { } cur &&
                ((id.Length > 0 && cur.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) || cur.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            return IsDefault(AudioFlow.Output, s.AudioId, s.AudioName) && IsDefault(AudioFlow.Input, s.MicId, s.MicName);
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Couldn't check whether '{Setup}' is already applied", s.Name);
            return false;
        }
    }

    Setup? Desired() =>
        _connectedAt.OrderByDescending(kv => kv.Value)
                    .Select(kv => Settings.Setups.FirstOrDefault(s => s.Id == kv.Key))
                    .FirstOrDefault(s => s != null)
        ?? Settings.DefaultSetup;

    // ---- settings / pause ----------------------------------------------------------------------
    /// <summary>Call after setups were edited: re-evaluates hubs without switching right away.</summary>
    public void SettingsChanged()
    {
        if (Active != null)
        {
            Active = Settings.Setups.FirstOrDefault(x => x.Id == Active.Id) ?? Active;
        }

        _connectedAt.Clear();
        try
        {
            List<UsbDevice> devices = [.. UsbDevices.Recent(), .. _hubKeeper.HiddenDevices];
            var hubSetups = Settings.Setups.Where(s => s.UsesHubs).ToList();
            for (int i = 0; i < hubSetups.Count; i++)
            {
                if (hubSetups[i].Hubs.Any(h => UsbDevices.IsPresent(devices, h.DeviceId, h.ExactPort)))
                {
                    _connectedAt[hubSetups[i].Id] = hubSetups[i].Id == Active?.Id
                        ? DateTime.Now : DateTime.MinValue.AddMinutes(hubSetups.Count - i);
                }
            }
        }
        catch (Exception ex) { Logger.Error(ex, "USB query failed"); }
        _desiredId = Desired()?.Id;
        _hubKeeper.SetupsChanged(Settings.Setups.FirstOrDefault(x => x.Id == Active?.Id));
        StateChanged?.Invoke();
    }

    public void SetPaused(bool paused)
    {
        Settings.Paused = paused;
        SettingsManager.SaveSettings();
        Logger.Info(paused ? "Auto-switching paused" : "Auto-switching resumed");
        StateChanged?.Invoke();
    }

    // ---- switch sequence -----------------------------------------------------------------------
    /// <param name="reason">One of <see cref="SwitchReason"/>.</param>
    public void Apply(Setup setup, string reason)
    {
        if (_locked)
        {
            Logger.Info("Switching to '{Setup}' while the PC is locked", setup.Name);
        }

        _target = setup;
        Active = setup;
        _reason = reason;
        _attempts = 0;
        _outDone = setup.AudioName.Length == 0;
        _micDone = setup.MicName.Length == 0;
        _hubKeeper.SwitchStarted(setup);
        Show(SwitchingTo(setup), UiText.Get(reason), OsdState.Working);
        Go(Phase.Apply, ApplyDelayMs);
        StateChanged?.Invoke();
    }

    void Go(Phase phase, int delayMs)
    {
        _phase = phase;
        _ticks = 0; _stable = 0;
        _step.Stop();
        _step.Interval = TimeSpan.FromMilliseconds(Math.Max(1, delayMs));
        _step.IsRepeating = true;
        _step.Start();
    }

    void Finish() { _step.Stop(); _phase = Phase.Idle; StateChanged?.Invoke(); }

    void Step()
    {
        var s = _target;
        if (s == null) { Finish(); return; }

        switch (_phase)
        {
            case Phase.Apply:
            case Phase.WaitForDisplay:
                _step.Stop();
                try
                {
                    bool lastTry = _attempts >= DisplayRetries - 1;
                    ApplyLayout(s, skipMissing: lastTry);
                    Logger.Info("Switched to '{Setup}': {Displays} ({Reason})", s.Name, s.DescribeDisplays(), _reason);
                    Show(SwitchingTo(s), UiText.Get("Setting up displays…"), OsdState.Working);
                    Go(Phase.Settle, SettleMs);
                }
                catch (MonitorNotFoundException ex) when (++_attempts < DisplayRetries)
                {
                    if (_attempts == 1)
                    {
                        Logger.Info("{Message}; waiting for it", ex.Message);
                    }

                    Show(UiText.Format("Waiting for {{display}}…", ("display", ex.DisplayName)), UiText.Get("Turn it on if it's off"), OsdState.Working);
                    Go(Phase.WaitForDisplay, DisplayRetryMs);
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "Couldn't switch to '{Setup}'", s.Name);
                    string detail = ex switch
                    {
                        MonitorNotFoundException missing => UiText.Format("{{display}} isn't connected or is switched off", ("display", missing.DisplayName)),
                        NoDisplaysChosenException => UiText.Get("This setup has no displays chosen"),
                        _ => ex.Message,   // a Windows error code; not worth translating
                    };
                    Show(UiText.Format("Couldn't switch to {{setup}}", ("setup", s.Name)), detail, OsdState.Error);
                    RecordDisplays("Displays after the failed switch");
                    _hubKeeper.SwitchFailed();
                    Finish();
                }
                break;

            case Phase.Settle:
                {
                    _ticks++;
                    var changes = RefreshPass(s);
                    string? audioMsg = AudioPass(s, quiet: false);
                    if (changes.Count > 0 || audioMsg != null)
                    {
                        _stable = 0;
                        Show(SwitchingTo(s), audioMsg ?? UiText.Format("Refresh rate: {{change}}", ("change", changes[^1])), OsdState.Working);
                    }
                    else if (AudioDone)
                    {
                        _stable++;
                    }
                    else
                    {
                        Show(SwitchingTo(s),
                              !_outDone ? UiText.Format("Waiting for audio: {{device}}", ("device", ShortAudio(s.AudioName)))
                                        : UiText.Format("Waiting for microphone: {{device}}", ("device", ShortAudio(s.MicName))),
                              OsdState.Working);
                    }

                    if (_stable >= SettleStable || _ticks >= SettleMaxTicks)
                    {
                        if (!_outDone)
                        {
                            Logger.Warn("Playback device '{Audio}' didn't become available", s.AudioName);
                        }

                        if (!_micDone)
                        {
                            Logger.Warn("Recording device '{Mic}' didn't become available", s.MicName);
                        }

                        Show(s.Name, Summary(s), OsdState.Done);
                        RecordDisplays($"'{s.Name}' set up");
                        _hubKeeper.SetupInPlace(s);
                        Go(Phase.Background, BackgroundMs);
                        StateChanged?.Invoke();
                    }
                    break;
                }

            case Phase.Background:
                {
                    _ticks++;
                    var changes = RefreshPass(s);
                    string? audioMsg = AudioDone ? null : AudioPass(s, quiet: true);
                    if (changes.Count > 0 || audioMsg != null)
                    {
                        _stable = 0;
                        Show(s.Name, audioMsg ?? UiText.Format("Refresh rate restored: {{change}}", ("change", changes[^1])), OsdState.Done);
                    }
                    else
                    {
                        _stable++;
                    }

                    if (_ticks >= BackgroundTicks || (_stable >= BackgroundStable && AudioDone))
                    {
                        RecordDisplays($"'{s.Name}' settled");
                        Finish();
                    }

                    break;
                }

            default:
                Finish();
                break;
        }
    }

    /// <summary>
    /// Turn on the setup's displays: where they were captured when it has an arrangement, otherwise (or when Windows
    /// refuses the arrangement) the way Windows arranges them, then make its main display the main one.
    /// </summary>
    /// <param name="skipMissing">The last try: turn on the displays that are there, without the missing ones.</param>
    /// <exception cref="MonitorNotFoundException">A display is missing and <paramref name="skipMissing"/> is false.</exception>
    static void ApplyLayout(Setup s, bool skipMissing)
    {
        var displays = s.DisplaysMainFirst.Select(d => ((string?)d.Id, d.Name)).ToList();
        if (displays.Count == 0)
        {
            throw new NoDisplaysChosenException();
        }

        // A captured arrangement already puts the main display at (0, 0), so it needs no separate main-display step.
        if (s.HasArrangement && ApplyArrangement(s, skipMissing))
        {
            return;
        }

        DisplayConfig.SetActive(displays, s.Mirror, skipMissing);
        if (!s.Mirror && displays.Count > 1 && s.Main is { } main)
        {
            Thread.Sleep(600);
            DisplayConfig.SetPrimary(main.Id, main.Name);
        }
    }

    /// <summary>
    /// Turn on the setup's displays where they were captured. Returns false when the caller should let Windows arrange
    /// them instead: Windows refused the arrangement, or a display is missing on the last try, when an arrangement
    /// with a gap in it would be refused anyway.
    /// </summary>
    static bool ApplyArrangement(Setup s, bool skipMissing)
    {
        var displays = s.DisplaysMainFirst.Select(d => ((string?)d.Id, d.Name, d.Placement!)).ToList();
        try
        {
            if (DisplayConfig.ApplyArrangement(displays))
            {
                return true;
            }

            Logger.Info("'{Setup}' couldn't be arranged as captured; Windows arranges the displays", s.Name);
            return false;
        }
        catch (MonitorNotFoundException ex) when (skipMissing)
        {
            Logger.Info("{Message}; Windows arranges the others", ex.Message);
            return false;
        }
    }

    /// <summary>
    /// True when each display of a setup with an arrangement is where, and as, it was captured. A display that's on
    /// but somewhere else (landscape where the setup has portrait, say) means the setup isn't in place yet.
    /// </summary>
    static bool ArrangementInPlace(Setup s)
    {
        var current = DisplayConfig.CaptureLayout().Displays;
        foreach (var d in s.Displays)
        {
            var now = current.FirstOrDefault(c => d.Id.Length > 0 && d.Id.Equals(c.Id, StringComparison.OrdinalIgnoreCase))
                   ?? current.FirstOrDefault(c => d.Name.Equals(c.Name, StringComparison.OrdinalIgnoreCase));
            if (now?.Placement is not { } placement || !placement.SameAs(d.Placement!))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Apply the setup's refresh preference to each of its active displays. Returns a description of each change made.</summary>
    static List<string> RefreshPass(Setup s)
    {
        var changes = new List<string>();
        try
        {
            foreach (var m in DisplayConfig.GetMonitors().Where(m => m.Active))
            {
                var d = s.Displays.FirstOrDefault(x => x.Id.Length > 0 && x.Id.Equals(m.Id, StringComparison.OrdinalIgnoreCase))
                     ?? s.Displays.FirstOrDefault(x => x.Name.Equals(m.Name, StringComparison.OrdinalIgnoreCase));
                int pref = d?.RefreshRate ?? 0;   // displays outside the setup (shouldn't be on) get the highest rate
                if (pref < 0)
                {
                    continue;
                }

                var msg = DisplayConfig.ApplyRefreshRate(m.Id, m.Name, pref);
                if (msg != null) { Logger.Info("Refresh: {Change}", msg); changes.Add(msg); }
            }
        }
        catch (Exception ex) { Logger.Error(ex, "Refresh check failed"); }
        return changes;
    }

    /// <summary>Try to set the setup's playback and recording devices. Returns a message if it changed something.</summary>
    string? AudioPass(Setup s, bool quiet)
    {
        var parts = new List<string>();
        if (!_outDone && TrySet(AudioFlow.Output, s.AudioId, s.AudioName, quiet, ref _outDone))
        {
            parts.Add(UiText.Format("Audio: {{device}}", ("device", ShortAudio(s.AudioName))));
        }

        if (!_micDone && TrySet(AudioFlow.Input, s.MicId, s.MicName, quiet, ref _micDone))
        {
            parts.Add(UiText.Format("Mic: {{device}}", ("device", ShortAudio(s.MicName))));
        }

        return parts.Count == 0 ? null : string.Join("  ·  ", parts);
    }

    /// <summary>
    /// Returns true if it changed the default device. Sets <paramref name="done"/> once nothing is left to do.
    /// <paramref name="quiet"/> (background checks) skips the "not found" warning, which re-checks would repeat.
    /// </summary>
    bool TrySet(AudioFlow flow, string id, string name, bool quiet, ref bool done)
    {
        if (name.Length == 0) { done = true; return false; }
        try
        {
            switch (AudioDevices.SetDefault(flow, id, name))
            {
                case AudioResult.Done:
                    Logger.Info("{Flow}: {Device}", flow, name);
                    done = true;
                    return true;
                case AudioResult.AlreadySet:
                    done = true;
                    return false;
                case AudioResult.NotFound when _ticks == 1 && !quiet:
                    Logger.Warn("{Flow} device '{Device}' not found", flow, name);
                    return false;
                default:
                    return false;   // not ready yet (e.g. HDMI audio appears a few seconds after the display)
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "{Flow} switch failed", flow);
            done = true;
            return false;
        }
    }

    string Summary(Setup s)
    {
        var parts = new List<string>();
        if (s.Main is { } main)
        {
            int hz = 0;
            try { hz = DisplayConfig.GetCurrentRefreshRate(main.Id, main.Name); } catch { }
            if (hz > 0)
            {
                parts.Add($"{hz} Hz");
            }
        }
        if (s.AudioName.Length > 0)
        {
            parts.Add(_outDone ? UiText.Format("Audio: {{device}}", ("device", ShortAudio(s.AudioName))) : UiText.Get("Audio not available"));
        }

        if (s.MicName.Length > 0 && !_micDone)
        {
            parts.Add(UiText.Get("Mic not available"));
        }

        parts.Add(UiText.Get(_reason));
        return string.Join("  ·  ", parts);
    }

    static string SwitchingTo(Setup s) => UiText.Format("Switching to {{setup}}…", ("setup", s.Name));

    /// <summary>"LG TV (AMD High Definition Audio Device)" → "LG TV".</summary>
    public static string ShortAudio(string name)
    {
        int i = name.IndexOf(" (", StringComparison.Ordinal);
        return i > 0 ? name[..i] : name;
    }

    /// <summary>Says in the popup why a hub isn't the way the setup wants it.</summary>
    void ShowHubProblem(HubRef hub, HubProblem problem)
    {
        var name = ("hub", (object?)hub.Name);
        var (title, detail) = problem switch
        {
            HubProblem.NoOtherInputs => (UiText.Format("{{hub}} was left on", name), UiText.Get("No other keyboard and mouse is connected")),
            HubProblem.StayedOn => (UiText.Format("Couldn't turn off {{hub}}", name), UiText.Get("Check it on the setup's page")),
            _ => (UiText.Format("Couldn't turn on {{hub}}", name), UiText.Get("Unplug it and plug it back in")),
        };
        Show(title, detail, OsdState.Error);
    }

    void Show(string title, string subtitle, OsdState state)
    {
        if (Settings.ShowOsd)
        {
            Popup?.Invoke(title, subtitle, state);
        }
    }

    public void Dispose()
    {
        _step.Stop();
        _displayCheck.Stop();
        _debounce.Stop();
        _usb?.Dispose();
        _hubKeeper.Dispose();
    }
}

public sealed class NoDisplaysChosenException() : InvalidOperationException("This setup has no displays chosen");
