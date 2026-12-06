using HubDisplaySwitch.Classes.Settings;
using WinUIAppKit.Shortcuts;

namespace HubDisplaySwitch.Services;

/// <summary>
/// Switches setups with global keyboard shortcuts (Settings, off by default): registers the set
/// <see cref="SetupShortcuts.Effective"/> works out, through the kit's <see cref="GlobalShortcuts"/>, and turns a
/// press into a manual switch. Re-registers whenever settings or the setups change, since a setup's default follows
/// its place in the list. Runs on the UI thread.
/// </summary>
public sealed class ShortcutSwitching : IDisposable
{
    static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    readonly GlobalShortcuts _shortcuts;
    readonly SwitchEngine _engine;
    Dictionary<string, Shortcut> _registered = new();

    /// <param name="hwnd">The resident host window.</param>
    public ShortcutSwitching(IntPtr hwnd, SwitchEngine engine)
    {
        _engine = engine;
        _shortcuts = new GlobalShortcuts(hwnd);
        _shortcuts.Pressed += OnPressed;
    }

    /// <summary>Raised when <see cref="Taken"/> changes, for the Settings page's note.</summary>
    public event Action? Changed;

    /// <summary>The registration names another app already holds, so they don't reach DisplaySwitchr.</summary>
    public IReadOnlyList<string> Taken { get; private set; } = [];

    /// <summary>Every shortcut as it is meant to work now, by name, whether or not shortcuts are on.</summary>
    public static Dictionary<string, Shortcut> Wanted()
    {
        var settings = SettingsManager.Current;
        return SetupShortcuts.Effective(settings.Setups, settings.NextShortcut, settings.PreviousShortcut);
    }

    /// <summary>
    /// Registers what the settings say: every shortcut while they are on, none while off. Skips Windows when the set
    /// hasn't changed, because this runs on every engine state change.
    /// </summary>
    public void Sync()
    {
        var wanted = SettingsManager.Current.KeyboardShortcuts ? Wanted() : new Dictionary<string, Shortcut>();
        if (SameSet(wanted, _registered))
        {
            return;
        }

        _registered = wanted;
        SetTaken(_shortcuts.Apply(wanted));
    }

    /// <summary>Releases every shortcut while one is being recorded, so its keys reach the recorder.</summary>
    public void Suspend() => _shortcuts.Suspend();

    /// <summary>Registers them again once recording ends.</summary>
    public void Resume() => SetTaken(_shortcuts.Resume());

    /// <summary>Releases every shortcut; an exit step.</summary>
    public void Dispose() => _shortcuts.Dispose();

    /// <summary>A press: next or previous moves through the list from the setup shown or being switched to; a setup's own shortcut switches to it.</summary>
    void OnPressed(string name)
    {
        var setups = SettingsManager.Current.Setups;
        var target = name switch
        {
            SetupShortcuts.Next => SetupShortcuts.Step(setups, _engine.Active, +1),
            SetupShortcuts.Previous => SetupShortcuts.Step(setups, _engine.Active, -1),
            _ => setups.FirstOrDefault(s => SetupShortcuts.SetupName(s) == name),
        };

        if (target == null)
        {
            Logger.Warn("Shortcut {Name} has no setup to switch to", name);
            return;
        }

        _engine.Apply(target, SwitchReason.Shortcut);
    }

    void SetTaken(IReadOnlyList<string> taken)
    {
        if (!taken.SequenceEqual(Taken))
        {
            Taken = taken;
            Changed?.Invoke();
        }
    }

    static bool SameSet(Dictionary<string, Shortcut> a, Dictionary<string, Shortcut> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var other) && other == kv.Value);
}
