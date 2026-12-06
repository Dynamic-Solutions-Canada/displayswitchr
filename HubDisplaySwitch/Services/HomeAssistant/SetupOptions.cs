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

    SetupOptions(IReadOnlyList<string> options, Dictionary<string, string> setupIdByOption)
    {
        Options = options;
        _setupIdByOption = setupIdByOption;
    }

    /// <summary>No setups: an empty select.</summary>
    public static SetupOptions Empty { get; } = new([], new Dictionary<string, string>());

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

        return new SetupOptions(options, ids);
    }

    /// <summary>The id of the setup behind <paramref name="option"/>, or null when it is not one of these options.</summary>
    public string? SetupIdFor(string option) => _setupIdByOption.TryGetValue(option, out var id) ? id : null;

    /// <summary>The option showing setup <paramref name="setupId"/>, or null when it is not among them.</summary>
    public string? OptionFor(string? setupId) =>
        setupId == null ? null : _setupIdByOption.FirstOrDefault(kv => kv.Value == setupId).Key;

    /// <summary>
    /// True when Home Assistant would show the same list: same texts in the same order. The setups behind them may
    /// differ (one deleted and re-added under the same name); that needs no reconnect, only the new mapping.
    /// </summary>
    public bool SameListAs(SetupOptions other) => Options.SequenceEqual(other.Options);
}
