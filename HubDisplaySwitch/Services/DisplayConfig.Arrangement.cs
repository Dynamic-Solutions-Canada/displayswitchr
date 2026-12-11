using HubDisplaySwitch.Models;
using HubDisplaySwitch.Services.Demo;

namespace HubDisplaySwitch.Services;

/// <summary>One display that is on, as "Use current layout" captures it.</summary>
/// <param name="Placement">Where it sits, its resolution and rotation; null when Windows reported no desktop for it.</param>
/// <param name="Hz">Its current refresh rate (0 when unknown).</param>
/// <param name="MaxHz">The highest rate it offers at its current resolution (0 when unknown).</param>
public sealed record CapturedDisplay(string Id, string Name, DisplayPlacement? Placement, int Hz, int MaxHz);

/// <summary>The displays that are on, main display first, and whether they show the same picture.</summary>
/// <param name="Mirror">True when every display shows one shared picture.</param>
/// <param name="MixedMirror">
/// True when only some displays share a picture (two mirrored plus one extended, say), which a setup can't describe.
/// </param>
public sealed record CapturedLayout(IReadOnlyList<CapturedDisplay> Displays, bool Mirror, bool MixedMirror);

public static partial class DisplayConfig
{
    /// <summary>
    /// The displays that are on right now: where each sits, its resolution, rotation and refresh rate, the main
    /// display first. Windows reports a rotated display's resolution before rotation (3840 × 2160 turned 90°), and
    /// that is what is kept, because it is what <see cref="ApplyArrangement"/> hands back.
    /// </summary>
    public static CapturedLayout CaptureLayout()
    {
        if (DemoHardware.On)
        {
            return DemoDisplays.CaptureLayout();
        }

        var (paths, modes) = QueryWithModes(QDC_ONLY_ACTIVE_PATHS);

        // Mirrored displays are paths that share one desktop (source).
        var sources = paths.GroupBy(p => Key(p.source.adapterId, p.source.id)).ToList();
        bool anyShared = sources.Any(g => g.Count() > 1);
        bool allShared = sources.Count == 1 && paths.Length > 1;

        var displays = new List<CapturedDisplay>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in paths)
        {
            var n = GetTargetName(p.target);
            string id = MonitorId(p.target, n);
            if (!seen.Add(id))
            {
                continue;
            }

            string name = FriendlyName(n);
            var state = ReadState(new MonitorInfo(id, name, true));
            displays.Add(new CapturedDisplay(id, name, ReadPlacement(p, modes), state.Hz, state.MaxHz));
        }

        // Main display first: the one at the desktop's origin.
        var ordered = displays.OrderByDescending(d => d.Placement is { X: 0, Y: 0 }).ToList();
        return new CapturedLayout(ordered, allShared, anyShared && !allShared);
    }

    /// <summary>A path's place on the desktop, or null when its source mode is missing.</summary>
    static DisplayPlacement? ReadPlacement(PathInfo path, ModeInfo[] modes)
    {
        uint index = path.source.modeInfoIdx;
        if (index == IDX_INVALID || index >= modes.Length || modes[index].infoType != MODE_INFO_TYPE_SOURCE)
        {
            return null;
        }

        var mode = modes[index];
        return new DisplayPlacement
        {
            X = mode.sourceX,
            Y = mode.sourceY,
            Width = (int)mode.sourceWidth,
            Height = (int)mode.sourceHeight,
            Rotation = RotationDegrees(path.target.rotation),
        };
    }

    /// <summary>
    /// Turn on exactly these displays, each where it was captured, with its resolution and rotation, everything else
    /// off. Windows picks the timing for each resolution, and the refresh rates are set afterwards as for any switch.
    /// </summary>
    /// <param name="displays">The displays, main first; its placement is expected at (0, 0).</param>
    /// <returns>
    /// False when Windows refused the arrangement (a resolution a display no longer offers, say, or no free video
    /// output), so the caller can let Windows arrange the displays instead. The refusal is logged.
    /// </returns>
    /// <exception cref="MonitorNotFoundException">One of the displays isn't connected or is switched off.</exception>
    public static bool ApplyArrangement(IReadOnlyList<(string? id, string name, DisplayPlacement placement)> displays)
    {
        if (DemoHardware.On)
        {
            return DemoDisplays.ApplyArrangement(displays);
        }

        if (displays.Count == 0)
        {
            throw new ArgumentException("No displays chosen");
        }

        var picker = new PathPicker(Query(QDC_ALL_PATHS));
        var submitted = new List<SubmittedPath>();
        var modes = new List<ModeInfo>();

        foreach (var (id, name, placement) in displays)
        {
            if (picker.Pick(id, name, null) is not { } picked)
            {
                Logger.Info("No free video output for {Name}", name);
                return false;
            }

            // One desktop (source mode) per display, built from the capture; the timing (target mode) is Windows'.
            var path = picked.Path;
            path.flags = PATH_ACTIVE;
            path.source.modeInfoIdx = (uint)modes.Count;
            path.target.modeInfoIdx = IDX_INVALID;
            path.target.rotation = RotationValue(placement.Rotation);
            modes.Add(new ModeInfo
            {
                infoType = MODE_INFO_TYPE_SOURCE,
                id = path.source.id,
                adapterId = path.source.adapterId,
                sourceWidth = (uint)placement.Width,
                sourceHeight = (uint)placement.Height,
                pixelFormat = PIXEL_FORMAT_32BPP,
                sourceX = placement.X,
                sourceY = placement.Y,
            });
            submitted.Add(new SubmittedPath(path, picked.Name, picked.WasActive));
        }

        var pathArray = submitted.Select(s => s.Path).ToArray();
        var modeArray = modes.ToArray();
        int r = SetDisplayConfig((uint)pathArray.Length, pathArray, (uint)modeArray.Length, modeArray,
                                 SDC_APPLY | SDC_USE_SUPPLIED | SDC_ALLOW_CHANGES | SDC_SAVE);
        if (r != 0)
        {
            var described = submitted.Zip(displays, (s, d) => $"{DescribePath(s)} at {Describe(d.placement)}");
            Logger.Info("Captured arrangement not applied ({Result}) for: {Paths}", r, string.Join(" · ", described));
            return false;
        }

        return true;
    }

    /// <summary>A placement for the log: position, resolution and rotation.</summary>
    static string Describe(DisplayPlacement p) => $"({p.X},{p.Y}) {p.Width}x{p.Height} rotated {p.Rotation}";

    /// <summary>DISPLAYCONFIG_ROTATION (1 to 4) as clockwise degrees; anything unknown counts as unrotated.</summary>
    static int RotationDegrees(uint rotation) => rotation switch
    {
        2 => 90,
        3 => 180,
        4 => 270,
        _ => 0,
    };

    /// <summary>Clockwise degrees as DISPLAYCONFIG_ROTATION; anything but 90, 180 or 270 is unrotated.</summary>
    static uint RotationValue(int degrees) => degrees switch
    {
        90 => 2,
        180 => 3,
        270 => 4,
        _ => 1,
    };
}
