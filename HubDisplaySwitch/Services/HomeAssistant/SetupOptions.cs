using HubDisplaySwitch.Models;

namespace HubDisplaySwitch.Services.HomeAssistant;

/// <summary>
/// The setups as the options of Home Assistant's "Setup" select, in list order, and the setup behind each option.
/// Home Assistant needs distinct options, so a repeated name gets " (2)", " (3)" and so on (in Home Assistant only),
/// and a blank name shows as "Setup". No WinUI or Windows calls, so the switching policy harness tests it.
/// </summary>
public sealed class SetupOptions
{
    readonly Dictionary<string, string> _setupIdByOption;

    /// <summary>Options from earlier lists that these no longer have, and the setup each meant then.</summary>
    readonly Dictionary<string, string> _earlierSetupIdByOption;

    SetupOptions(IReadOnlyList<string> options, Dictionary<string, string> setupIdByOption, Dictionary<string, string> earlier)
    {
        Options = options;
        _setupIdByOption = setupIdByOption;
        _earlierSetupIdByOption = earlier;
    }

    /// <summary>No setups: an empty select.</summary>
    public static SetupOptions Empty { get; } = new([], new Dictionary<string, string>(), new Dictionary<string, string>());

    /// <summary>The option texts, in the setups' list order.</summary>
    public IReadOnlyList<string> Options { get; }

    public static SetupOptions From(IEnumerable<Setup> setups)
    {
        var options = new List<string>();
        var ids = new Dictionary<string, string>();
        foreach (var setup in setups)
        {
            string name = string.IsNullOrWhiteSpace(setup.Name) ? "Setup" : setup.Name.Trim();
            string option = name;
            for (int n = 2; ids.ContainsKey(option); n++)
            {
                option = $"{name} ({n})";
            }

            options.Add(option);
            ids[option] = setup.Id;
        }

        return new SetupOptions(options, ids, new Dictionary<string, string>());
    }

    /// <summary>
    /// These options, still able to map the options of <paramref name="earlier"/> lists. Home Assistant re-reads a
    /// changed list only once edits pause, so until then it can pick an option these no longer have (a setup renamed
    /// moments ago); this maps it to the setup it meant. These options win when a name is in both.
    /// </summary>
    public SetupOptions Remembering(SetupOptions earlier)
    {
        var remembered = new Dictionary<string, string>(earlier._earlierSetupIdByOption);
        foreach (var (option, id) in earlier._setupIdByOption)
        {
            remembered[option] = id;
        }

        foreach (var option in Options)
        {
            remembered.Remove(option);
        }

        return new SetupOptions(Options, _setupIdByOption, remembered);
    }

    /// <summary>
    /// The id of the setup behind <paramref name="option"/>: one of these options, or one an earlier list had
    /// (<see cref="Remembering"/>); null when it is neither.
    /// </summary>
    public string? SetupIdFor(string option)
    {
        if (_setupIdByOption.TryGetValue(option, out var id))
        {
            return id;
        }

        return _earlierSetupIdByOption.TryGetValue(option, out var earlier) ? earlier : null;
    }

    /// <summary>The option showing setup <paramref name="setupId"/>, or null when it is not among them.</summary>
    public string? OptionFor(string? setupId) =>
        setupId == null ? null : _setupIdByOption.FirstOrDefault(kv => kv.Value == setupId).Key;
}
