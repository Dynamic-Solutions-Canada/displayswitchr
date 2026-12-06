using HubDisplaySwitch.Models;
using WinUIAppKit.Shortcuts;

namespace HubDisplaySwitch.Services;

/// <summary>
/// Which global keyboard shortcut does what: one per setup, plus next and previous setup. Defaults use
/// Ctrl+Alt+Shift, which apps and games almost never use, and avoid Ctrl+Alt alone (AltGr on many European
/// keyboards). A setup's default follows its position in the list (1 to 9), so reordering setups moves it.
/// <para>
/// A saved value of null means "the default"; <see cref="None"/> means "no shortcut". No WinUI or Windows calls, so
/// the switching policy harness tests it.
/// </para>
/// </summary>
public static class SetupShortcuts
{
    /// <summary>The registration names for next and previous; a setup's is <see cref="SetupName"/>.</summary>
    public const string Next = "next", Previous = "previous";

    /// <summary>Saved for a shortcut the user removed, as opposed to null, which follows the default.</summary>
    public static Shortcut None { get; } = new(0, 0);

    const uint Modifiers = Shortcut.Control | Shortcut.Alt | Shortcut.Shift;

    /// <summary>Next setup by default: Ctrl+Alt+Shift+] (the key right of P on a US keyboard).</summary>
    public static Shortcut DefaultNext { get; } = new(Modifiers, 0xDD);

    /// <summary>Previous setup by default: Ctrl+Alt+Shift+[.</summary>
    public static Shortcut DefaultPrevious { get; } = new(Modifiers, 0xDB);

    /// <summary>What a recorder shows for a saved shortcut: the default for null, nothing (null) for <see cref="None"/>.</summary>
    public static Shortcut? Shown(Shortcut? saved, Shortcut? fallback) =>
        saved == null ? fallback : saved == None ? null : saved;

    /// <summary>
    /// What to save for a recorder's value: null when it is the default, so it keeps following the default (a setup's
    /// moves with its position); <see cref="None"/> when the user removed it; otherwise the recorded shortcut.
    /// </summary>
    public static Shortcut? Saved(Shortcut? shown, Shortcut? fallback) =>
        shown == fallback ? null : shown ?? None;

    /// <summary>The registration name for a setup's shortcut.</summary>
    public static string SetupName(Setup setup) => "setup:" + setup.Id;

    /// <summary>The default for the setup at <paramref name="index"/> (0-based): Ctrl+Alt+Shift+1 to 9, or none after the ninth.</summary>
    public static Shortcut? DefaultForPosition(int index) => index is >= 0 and < 9 ? new Shortcut(Modifiers, (uint)('1' + index)) : null;

    /// <summary>
    /// Every shortcut to register, by name. A recorded shortcut wins over a default; a default that repeats a
    /// recorded shortcut (or an earlier default) is dropped rather than registered twice, which Windows would report
    /// as taken by another app. Removed shortcuts and setups past the ninth without one of their own get none.
    /// </summary>
    public static Dictionary<string, Shortcut> Effective(IReadOnlyList<Setup> setups, Shortcut? next, Shortcut? previous)
    {
        var wanted = new List<(string Name, Shortcut? Saved, Shortcut? Default)>
        {
            (Next, next, DefaultNext),
            (Previous, previous, DefaultPrevious),
        };
        for (int i = 0; i < setups.Count; i++)
        {
            wanted.Add((SetupName(setups[i]), setups[i].Shortcut, DefaultForPosition(i)));
        }

        // Recorded shortcuts first, so a default never pushes one out.
        var result = new Dictionary<string, Shortcut>();
        var used = new HashSet<Shortcut>();
        foreach (var (name, saved, _) in wanted)
        {
            if (saved != null && saved != None && used.Add(saved))
            {
                result[name] = saved;
            }
        }

        foreach (var (name, saved, fallback) in wanted)
        {
            if (saved == null && fallback != null && used.Add(fallback))
            {
                result[name] = fallback;
            }
        }

        return result;
    }

    /// <summary>
    /// The setup a next or previous press moves to, in list order and wrapping around: from the setup being shown or
    /// switched to, or, when none is, the first for next and the last for previous. Null when there are no setups.
    /// </summary>
    public static Setup? Step(IReadOnlyList<Setup> setups, Setup? current, int direction)
    {
        if (setups.Count == 0)
        {
            return null;
        }

        int index = current == null ? -1 : IndexOf(setups, current.Id);
        if (index < 0)
        {
            return direction > 0 ? setups[0] : setups[^1];
        }

        return setups[((index + direction) % setups.Count + setups.Count) % setups.Count];
    }

    static int IndexOf(IReadOnlyList<Setup> setups, string id)
    {
        for (int i = 0; i < setups.Count; i++)
        {
            if (setups[i].Id == id)
            {
                return i;
            }
        }

        return -1;
    }
}
