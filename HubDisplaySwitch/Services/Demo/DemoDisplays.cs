using HubDisplaySwitch.Models;

namespace HubDisplaySwitch.Services.Demo;

/// <summary>
/// The capture demo's displays: which are on, where each sits and its refresh rate, kept in memory and
/// changed the way Windows would change them. <see cref="DisplayConfig"/> forwards each of its members
/// here while <see cref="DemoHardware.On"/>, with the same arguments, results and exceptions, so the
/// switch engine and the settings window run unchanged. Matching is by id, then by name, as in the real
/// code. Every display stays connected, so a switch never waits for one. The policy tests' stand-in
/// (<c>tests/HubDisplaySwitch.Policy.Tests/Fakes.cs</c>) models the same rules for the engine's sake.
/// </summary>
public static class DemoDisplays
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>One display and its current state.</summary>
    sealed class Screen(DemoDisplay display)
    {
        public string Id { get; } = display.Id;
        public string Name { get; } = display.Name;
        public int Width { get; } = display.Width;
        public int Height { get; } = display.Height;

        /// <summary>The rates offered at its resolution, highest first; never empty.</summary>
        public int[] Rates { get; } = display.RefreshRates.Count > 0
            ? display.RefreshRates.Distinct().OrderByDescending(r => r).ToArray()
            : new[] { 60 };

        public int Hz { get; set; }
        public bool Active { get; set; }

        /// <summary>Where it sits while on; null while off.</summary>
        public DisplayPlacement? Placement { get; set; }

        /// <summary>Its placement in landscape at (x, y), as Windows arranges a display it turns on.</summary>
        public DisplayPlacement PlacedAt(int x, int y) => new() { X = x, Y = y, Width = Width, Height = Height };
    }

    static readonly List<Screen> Screens = new();

    /// <summary>True while every display on shows one shared picture.</summary>
    static bool _mirror;

    /// <summary>Replace the displays with the fixture's, in their starting state.</summary>
    internal static void Load(IEnumerable<DemoDisplay> displays)
    {
        lock (DemoHardware.Sync)
        {
            Screens.Clear();
            _mirror = false;
            foreach (var display in displays)
            {
                var screen = new Screen(display);
                screen.Hz = screen.Rates.Contains(display.Hz) ? display.Hz : screen.Rates[0];
                screen.Active = display.Active;
                screen.Placement = display.Active ? screen.PlacedAt(display.X, display.Y) : null;
                Screens.Add(screen);
            }
        }
    }

    // ---- reading --------------------------------------------------------------------------------

    /// <summary>As <see cref="DisplayConfig.GetMonitors"/>: every display, on or off.</summary>
    public static List<MonitorInfo> GetMonitors()
    {
        lock (DemoHardware.Sync)
        {
            return Screens.Select(s => new MonitorInfo(s.Id, s.Name, s.Active)).ToList();
        }
    }

    /// <summary>As <see cref="DisplayConfig.GetDisplayStates"/>: zeros for a display that is off.</summary>
    public static List<DisplayState> GetDisplayStates()
    {
        lock (DemoHardware.Sync)
        {
            return Screens.Select(s => s.Active
                    ? new DisplayState(s.Id, s.Name, true, s.Width, s.Height, s.Hz, s.Rates[0], s.Width, s.Height)
                    : new DisplayState(s.Id, s.Name, false, 0, 0, 0, 0, 0, 0))
                .ToList();
        }
    }

    /// <summary>As <see cref="DisplayConfig.GetRefreshRates"/>: highest first, empty while the display is off.</summary>
    public static List<int> GetRefreshRates(string? id, string name)
    {
        lock (DemoHardware.Sync)
        {
            return Find(id, name) is { Active: true } screen ? screen.Rates.ToList() : new List<int>();
        }
    }

    /// <summary>As <see cref="DisplayConfig.GetCurrentRefreshRate"/>: 0 while the display is off.</summary>
    public static int GetCurrentRefreshRate(string? id, string name)
    {
        lock (DemoHardware.Sync)
        {
            return Find(id, name) is { Active: true } screen ? screen.Hz : 0;
        }
    }

    /// <summary>As <see cref="DisplayConfig.IsPrimary"/>: on, and at the desktop's origin.</summary>
    public static bool IsPrimary(string? id, string name)
    {
        lock (DemoHardware.Sync)
        {
            return Find(id, name) is { Active: true, Placement: { X: 0, Y: 0 } };
        }
    }

    /// <summary>As <see cref="DisplayConfig.CaptureLayout"/>: the displays that are on, the main one first.</summary>
    public static CapturedLayout CaptureLayout()
    {
        lock (DemoHardware.Sync)
        {
            var displays = Screens
                .Where(s => s.Active)
                .OrderByDescending(s => s.Placement is { X: 0, Y: 0 })
                .Select(s => new CapturedDisplay(s.Id, s.Name, Copy(s.Placement), s.Hz, s.Rates[0]))
                .ToList();
            return new CapturedLayout(displays, _mirror, MixedMirror: false);
        }
    }

    // ---- switching ------------------------------------------------------------------------------

    /// <summary>
    /// As <see cref="DisplayConfig.SetActive"/>: turns on exactly these displays, side by side in the order
    /// given (or all at the origin when mirrored), the first one main, and turns the rest off.
    /// </summary>
    /// <exception cref="MonitorNotFoundException">A display isn't there and <paramref name="skipMissing"/> is false, or none is.</exception>
    public static void SetActive(IReadOnlyList<(string? id, string name)> monitors, bool mirror, bool skipMissing = false)
    {
        if (monitors.Count == 0)
        {
            throw new ArgumentException("No displays chosen");
        }

        lock (DemoHardware.Sync)
        {
            var found = FindAll(monitors, skipMissing);
            TurnOnOnly(found);

            // Windows' own arrangement: side by side in the order given, or one shared picture when mirrored.
            int x = 0;
            foreach (var screen in found)
            {
                screen.Placement = screen.PlacedAt(mirror ? 0 : x, 0);
                x += screen.Width;
            }

            _mirror = mirror && found.Count > 1;
            Logger.Info("Demo displays on: {Displays}{Mirror}", Describe(found), _mirror ? " (mirrored)" : "");
        }
    }

    /// <summary>As <see cref="DisplayConfig.ShowOnly"/>.</summary>
    public static void ShowOnly(string? id, string name) => SetActive(new[] { (id, name) }, mirror: false);

    /// <summary>As <see cref="DisplayConfig.ExtendWithPrimary"/>: every display on, this one main.</summary>
    public static void ExtendWithPrimary(string? id, string name)
    {
        lock (DemoHardware.Sync)
        {
            var main = Find(id, name) ?? throw new MonitorNotFoundException(name);
            var order = Screens.Where(s => s != main).Prepend(main).Select(s => ((string?)s.Id, s.Name)).ToList();
            SetActive(order, mirror: false);
        }
    }

    /// <summary>As <see cref="DisplayConfig.Duplicate"/>: every display on, showing one picture.</summary>
    public static void Duplicate()
    {
        lock (DemoHardware.Sync)
        {
            SetActive(Screens.Select(s => ((string?)s.Id, s.Name)).ToList(), mirror: true);
        }
    }

    /// <summary>
    /// As <see cref="DisplayConfig.SetPrimary"/>: moves this display to the origin and every other display
    /// by the same amount, so the arrangement is otherwise kept.
    /// </summary>
    /// <exception cref="MonitorNotFoundException">The display isn't on.</exception>
    public static void SetPrimary(string? id, string name)
    {
        lock (DemoHardware.Sync)
        {
            if (Find(id, name) is not { Active: true, Placement: { } main })
            {
                throw new MonitorNotFoundException(name);
            }

            int dx = main.X, dy = main.Y;
            foreach (var screen in Screens.Where(s => s.Placement != null))
            {
                screen.Placement!.X -= dx;
                screen.Placement.Y -= dy;
            }
        }
    }

    /// <summary>
    /// As <see cref="DisplayConfig.ApplyArrangement"/>: turns on exactly these displays, each where it was
    /// captured. Refused (false) when a placement asks for a resolution the display doesn't offer, as Windows
    /// would refuse it.
    /// </summary>
    /// <exception cref="MonitorNotFoundException">One of the displays isn't there.</exception>
    public static bool ApplyArrangement(IReadOnlyList<(string? id, string name, DisplayPlacement placement)> displays)
    {
        if (displays.Count == 0)
        {
            throw new ArgumentException("No displays chosen");
        }

        lock (DemoHardware.Sync)
        {
            var found = displays
                .Select(d => (screen: Find(d.id, d.name) ?? throw new MonitorNotFoundException(d.name), d.placement))
                .ToList();
            if (found.Any(f => f.placement.Width != f.screen.Width || f.placement.Height != f.screen.Height))
            {
                Logger.Info("Demo arrangement refused: a resolution a display doesn't offer");
                return false;
            }

            TurnOnOnly(found.Select(f => f.screen).ToList());
            foreach (var (screen, placement) in found)
            {
                screen.Placement = Copy(placement);
            }

            _mirror = false;
            Logger.Info("Demo displays arranged: {Displays}", Describe(found.Select(f => f.screen)));
            return true;
        }
    }

    /// <summary>
    /// As <see cref="DisplayConfig.ApplyRefreshRate(string?, string, int)"/>: 0 prefers the highest rate,
    /// a positive rate that one or the closest lower one. Returns a description when the rate changed.
    /// </summary>
    public static string? ApplyRefreshRate(string? id, string name, int preferred)
    {
        lock (DemoHardware.Sync)
        {
            if (Find(id, name) is not { Active: true } screen)
            {
                return null;
            }

            int target = TargetRate(screen, preferred);
            if (target == screen.Hz)
            {
                return null;
            }

            string change = $"{screen.Name}: {screen.Hz} → {target} Hz";
            screen.Hz = target;
            return change;
        }
    }

    /// <summary>As <see cref="DisplayConfig.RefreshRateNeedsChange"/>.</summary>
    public static bool RefreshRateNeedsChange(string? id, string name, int preferred)
    {
        lock (DemoHardware.Sync)
        {
            return preferred >= 0 && Find(id, name) is { Active: true } screen && TargetRate(screen, preferred) != screen.Hz;
        }
    }

    // ---- helpers --------------------------------------------------------------------------------

    /// <summary>The display with this id, else this name; null when there is none. Call inside the lock.</summary>
    static Screen? Find(string? id, string name) =>
        Screens.FirstOrDefault(s => !string.IsNullOrEmpty(id) && s.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
        ?? Screens.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The listed displays that are there, in order; missing ones throw unless skipped. Call inside the lock.</summary>
    /// <exception cref="MonitorNotFoundException">A display is missing and not skipped, or none is there.</exception>
    static List<Screen> FindAll(IReadOnlyList<(string? id, string name)> monitors, bool skipMissing)
    {
        var found = new List<Screen>();
        foreach (var (id, name) in monitors)
        {
            if (Find(id, name) is { } screen)
            {
                found.Add(screen);
            }
            else if (!skipMissing)
            {
                throw new MonitorNotFoundException(name);
            }
        }

        if (found.Count == 0)
        {
            throw new MonitorNotFoundException(monitors[0].name);
        }

        return found;
    }

    /// <summary>Turns these displays on and every other one off, clearing every placement. Call inside the lock.</summary>
    static void TurnOnOnly(List<Screen> on)
    {
        foreach (var screen in Screens)
        {
            screen.Active = on.Contains(screen);
            screen.Placement = null;
        }
    }

    /// <summary>The rate a preference picks: 0 the highest, otherwise that rate or the closest lower one (else the lowest).</summary>
    static int TargetRate(Screen screen, int preferred) =>
        preferred == 0
            ? screen.Rates[0]
            : screen.Rates.Where(r => r <= preferred).DefaultIfEmpty(screen.Rates[^1]).First();

    /// <summary>A copy, so a caller's placement (a setup's, say) never shares an object with the fake's state.</summary>
    static DisplayPlacement? Copy(DisplayPlacement? p) =>
        p == null ? null : new DisplayPlacement { X = p.X, Y = p.Y, Width = p.Width, Height = p.Height, Rotation = p.Rotation };

    /// <summary>The displays' names for the log.</summary>
    static string Describe(IEnumerable<Screen> screens) => string.Join(" + ", screens.Select(s => s.Name));
}
