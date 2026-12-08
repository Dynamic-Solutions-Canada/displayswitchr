using HubDisplaySwitch.Models;

namespace HubDisplaySwitch.Services;

/// <summary>
/// Fills a setup from how the PC is set up right now: "Use current layout" on a setup's page, "Add setup", and the
/// first-run "Desk" setup.
/// </summary>
public static class CurrentLayout
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>
    /// Replace the setup's displays, main display, mirroring, refresh rates and audio devices with the ones in use.
    /// Its name, icon, hubs, switching and shortcut are kept. Each display gets its captured place, resolution and
    /// rotation, unless the displays mirror each other; then Windows arranges them.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Windows didn't report the displays, or reported none on; the setup is left unchanged.
    /// </exception>
    public static void CaptureInto(Setup setup)
    {
        var layout = DisplayConfig.CaptureLayout();
        if (layout.Displays.Count == 0)
        {
            throw new InvalidOperationException("Windows reported no displays on");
        }

        if (layout.MixedMirror)
        {
            Logger.Info("Some displays mirror each other and some extend; the capture leaves the arrangement to Windows");
        }

        bool keepPlacements = !layout.Mirror && !layout.MixedMirror;
        setup.Displays = layout.Displays.Select(d => new DisplayRef
        {
            Id = d.Id,
            Name = d.Name,
            RefreshRate = RefreshPreference(d),
            Placement = keepPlacements ? d.Placement : null,
        }).ToList();
        setup.Mirror = layout.Mirror;
        setup.MainDisplayId = setup.Displays.FirstOrDefault()?.Id ?? "";

        CaptureAudio(setup);
        Logger.Info("Captured the current layout into '{Setup}': {Displays}", setup.Name, setup.DescribeDisplays());
    }

    /// <summary>
    /// The refresh preference that keeps a display's current rate: "highest" when it already runs at its highest (so a
    /// TV that later offers more gets it), otherwise that rate.
    /// </summary>
    static int RefreshPreference(CapturedDisplay d) => d.Hz <= 0 || d.Hz >= d.MaxHz ? 0 : d.Hz;

    /// <summary>
    /// Take the default playback and recording devices. A failure is logged and leaves both as they were, because the
    /// displays are already captured.
    /// </summary>
    static void CaptureAudio(Setup setup)
    {
        try
        {
            var output = AudioDevices.CurrentDefault(AudioFlow.Output);
            var input = AudioDevices.CurrentDefault(AudioFlow.Input);
            (setup.AudioId, setup.AudioName) = output is null ? ("", "") : (output.Id, output.Name);
            (setup.MicId, setup.MicName) = input is null ? ("", "") : (input.Id, input.Name);
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Couldn't read the default audio devices");
        }
    }
}
