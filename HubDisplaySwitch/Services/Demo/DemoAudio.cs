namespace HubDisplaySwitch.Services.Demo;

/// <summary>
/// The capture demo's audio endpoints and which is the default for each direction, kept in memory.
/// <see cref="AudioDevices"/> forwards to it while <see cref="DemoHardware.On"/>; <c>CurrentDefault</c>
/// needs nothing of its own, because it reads <see cref="List"/>. Every endpoint is active, so a switch
/// never waits for one.
/// </summary>
public static class DemoAudio
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>One endpoint, as the fixture gives it.</summary>
    sealed record Endpoint(AudioFlow Flow, string Id, string Name);

    static readonly List<Endpoint> Endpoints = new();
    static readonly Dictionary<AudioFlow, string> Defaults = new();

    /// <summary>Replace the endpoints with the fixture's, and their starting defaults.</summary>
    internal static void Load(IEnumerable<DemoAudioEndpoint> endpoints)
    {
        lock (DemoHardware.Sync)
        {
            Endpoints.Clear();
            Defaults.Clear();
            foreach (var e in endpoints)
            {
                var flow = e.Recording ? AudioFlow.Input : AudioFlow.Output;
                Endpoints.Add(new Endpoint(flow, e.Id, e.Name));
                if (e.Default)
                {
                    Defaults[flow] = e.Id;
                }
            }
        }
    }

    /// <summary>As <see cref="AudioDevices.List"/>: every endpoint of one direction, sorted by name, all active.</summary>
    public static List<AudioDevice> List(AudioFlow flow)
    {
        lock (DemoHardware.Sync)
        {
            string? defaultId = Defaults.GetValueOrDefault(flow);
            return Endpoints
                .Where(e => e.Flow == flow)
                .Select(e => new AudioDevice(e.Id, e.Name, Active: true, IsDefault: e.Id == defaultId))
                .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    /// <summary>
    /// As <see cref="AudioDevices.SetDefault"/>: makes the endpoint with this id (else this full name) the
    /// default for its direction.
    /// </summary>
    /// <returns>Done when it changed, AlreadySet when it was the default already, NotFound when there is no such endpoint.</returns>
    public static AudioResult SetDefault(AudioFlow flow, string id, string name)
    {
        lock (DemoHardware.Sync)
        {
            var candidates = Endpoints.Where(e => e.Flow == flow).ToList();
            var pick = candidates.FirstOrDefault(e => id.Length > 0 && e.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                    ?? candidates.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (pick == null)
            {
                return AudioResult.NotFound;
            }

            if (Defaults.GetValueOrDefault(flow) == pick.Id)
            {
                return AudioResult.AlreadySet;
            }

            Defaults[flow] = pick.Id;
            Logger.Info("Demo {Flow} default: {Name}", flow, pick.Name);
            return AudioResult.Done;
        }
    }
}
