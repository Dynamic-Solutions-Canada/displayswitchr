using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using HubDisplaySwitch.Services.Demo;

namespace HubDisplaySwitch.Services;

/// <summary>A monitor Windows can see. Id is the connector's device path (stable across reboots).</summary>
public sealed record MonitorInfo(string Id, string Name, bool Active);

/// <summary>
/// What Windows reports for one connected display: used to log what a display offered, and to notice when
/// one wakes up or starts offering different modes. Every size and rate is 0 while the display is off.
/// </summary>
/// <param name="Hz">The current refresh rate.</param>
/// <param name="MaxHz">The highest refresh rate offered at the current resolution.</param>
/// <param name="LargestWidth">Width of the largest resolution offered (with <paramref name="LargestHeight"/>).</param>
public sealed record DisplayState(string Id, string Name, bool Active, int Width, int Height, int Hz, int MaxHz, int LargestWidth, int LargestHeight);

/// <summary>
/// Display layout control via the Windows CCD API (QueryDisplayConfig / SetDisplayConfig, the same API Win+P uses)
/// plus the legacy ChangeDisplaySettingsEx API for refresh rate changes. Capturing and applying a whole arrangement
/// ("Use current layout") is in DisplayConfig.Arrangement.cs. In a capture demo every public member answers from
/// <see cref="DemoDisplays"/> instead, and nothing here changes Windows' display settings (<see cref="DemoHardware"/>).
/// </summary>
public static partial class DisplayConfig
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    // ---- Win32 structs -------------------------------------------------------------------------
    [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Low; public int High; }

    [StructLayout(LayoutKind.Sequential)]
    struct SourceInfo { public LUID adapterId; public uint id; public uint modeInfoIdx; public uint statusFlags; }

    [StructLayout(LayoutKind.Sequential)]
    struct TargetInfo
    {
        public LUID adapterId; public uint id; public uint modeInfoIdx; public uint outputTechnology; public uint rotation;
        public uint scaling; public uint refreshNum; public uint refreshDen; public uint scanLineOrdering;
        public int targetAvailable; public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PathInfo { public SourceInfo source; public TargetInfo target; public uint flags; }

    /// <summary>
    /// DISPLAYCONFIG_MODE_INFO. Only a source mode (a display's desktop: its size, pixel format and position) is read
    /// or written here; the rest of the union (target timings, desktop image) passes through untouched.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    struct ModeInfo
    {
        [FieldOffset(0)] public uint infoType;
        [FieldOffset(4)] public uint id;
        [FieldOffset(8)] public LUID adapterId;
        [FieldOffset(16)] public uint sourceWidth;
        [FieldOffset(20)] public uint sourceHeight;
        [FieldOffset(24)] public uint pixelFormat;
        [FieldOffset(28)] public int sourceX;
        [FieldOffset(32)] public int sourceY;
    }

    const uint MODE_INFO_TYPE_SOURCE = 1, PIXEL_FORMAT_32BPP = 4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct TargetName
    {
        public uint type; public uint size; public LUID adapterId; public uint id;
        public uint flags; public uint outputTechnology; public ushort edidManufactureId; public ushort edidProductCodeId;
        public uint connectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string friendlyName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string devicePath;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SourceName
    {
        public uint type; public uint size; public LUID adapterId; public uint id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string gdiName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields;
        public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    // ---- Win32 functions -----------------------------------------------------------------------
    const uint QDC_ALL_PATHS = 1, QDC_ONLY_ACTIVE_PATHS = 2, PATH_ACTIVE = 1, IDX_INVALID = 0xffffffff;
    const uint SDC_TOPOLOGY_CLONE = 2, SDC_TOPOLOGY_EXTEND = 8, SDC_TOPOLOGY_SUPPLIED = 0x10, SDC_USE_SUPPLIED = 0x20,
               SDC_APPLY = 0x80, SDC_SAVE = 0x200, SDC_ALLOW_CHANGES = 0x400, SDC_ALLOW_PATH_ORDER_CHANGES = 0x2000;
    const int ENUM_CURRENT_SETTINGS = -1;
    const uint CDS_UPDATEREGISTRY = 1;
    const int DM_PELSWIDTH = 0x80000, DM_PELSHEIGHT = 0x100000, DM_DISPLAYFREQUENCY = 0x400000;

    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint nPath, out uint nMode);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint nPath, [Out] PathInfo[] paths, ref uint nMode, [Out] ModeInfo[] modes, IntPtr topo);
    [DllImport("user32.dll", EntryPoint = "SetDisplayConfig")] static extern int NativeSetDisplayConfig(uint nPath, [In] PathInfo[]? paths, uint nMode, [In] ModeInfo[]? modes, uint flags);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref TargetName req);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SourceName req);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string dev, int mode, ref DEVMODE dm);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "ChangeDisplaySettingsEx")] static extern int NativeChangeDisplaySettingsEx(string dev, ref DEVMODE dm, IntPtr hwnd, uint flags, IntPtr param);

    // The two calls that change Windows' display settings go through these, so the capture demo can refuse them even
    // if a member forgot its demo guard: on the capture VM a real change would replace the desktop being captured.

    /// <summary>SetDisplayConfig, refused while the capture demo is on.</summary>
    static int SetDisplayConfig(uint nPath, PathInfo[]? paths, uint nMode, ModeInfo[]? modes, uint flags)
    {
        DemoHardware.RefuseNative(nameof(SetDisplayConfig));
        return NativeSetDisplayConfig(nPath, paths, nMode, modes, flags);
    }

    /// <summary>ChangeDisplaySettingsEx, refused while the capture demo is on.</summary>
    static int ChangeDisplaySettingsEx(string dev, ref DEVMODE dm, IntPtr hwnd, uint flags, IntPtr param)
    {
        DemoHardware.RefuseNative(nameof(ChangeDisplaySettingsEx));
        return NativeChangeDisplaySettingsEx(dev, ref dm, hwnd, flags, param);
    }

    // ---- helpers -------------------------------------------------------------------------------
    static PathInfo[] Query(uint flags) => QueryWithModes(flags).paths;

    /// <summary>The paths and modes Windows reports for <paramref name="flags"/>, retried if the config changes mid-query.</summary>
    static (PathInfo[] paths, ModeInfo[] modes) QueryWithModes(uint flags)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int r = GetDisplayConfigBufferSizes(flags, out uint np, out uint nm);
            if (r != 0)
            {
                throw new InvalidOperationException($"GetDisplayConfigBufferSizes failed ({r})");
            }

            var p = new PathInfo[np]; var m = new ModeInfo[nm];
            r = QueryDisplayConfig(flags, ref np, p, ref nm, m, IntPtr.Zero);
            if (r == 122)
            {
                continue; // ERROR_INSUFFICIENT_BUFFER: config changed between calls, retry
            }

            if (r != 0)
            {
                throw new InvalidOperationException($"QueryDisplayConfig failed ({r})");
            }

            Array.Resize(ref p, (int)np);
            Array.Resize(ref m, (int)nm);
            return (p, m);
        }
        throw new InvalidOperationException("QueryDisplayConfig kept changing");
    }

    static TargetName GetTargetName(TargetInfo t)
    {
        var n = new TargetName { type = 2, size = (uint)Marshal.SizeOf<TargetName>(), adapterId = t.adapterId, id = t.id };
        return DisplayConfigGetDeviceInfo(ref n) == 0 ? n : new TargetName { friendlyName = "", devicePath = "" };
    }

    static string? GetGdiName(SourceInfo s)
    {
        var n = new SourceName { type = 1, size = (uint)Marshal.SizeOf<SourceName>(), adapterId = s.adapterId, id = s.id };
        return DisplayConfigGetDeviceInfo(ref n) == 0 ? n.gdiName : null;
    }

    /// <summary>The id a monitor is known by: its device path, or adapter and target when Windows gives none.</summary>
    static string MonitorId(TargetInfo t, TargetName n) =>
        string.IsNullOrEmpty(n.devicePath) ? $"{t.adapterId.Low}:{t.id}" : n.devicePath;

    static string FriendlyName(TargetName n) => string.IsNullOrWhiteSpace(n.friendlyName) ? "Unknown display" : n.friendlyName;

    /// <summary>True if the target is the requested monitor: match by device path, else by name.</summary>
    static bool IsMonitor(TargetName n, string? id, string name, bool byIdOnly) =>
        byIdOnly ? !string.IsNullOrEmpty(id) && string.Equals(n.devicePath, id, StringComparison.OrdinalIgnoreCase)
                 : string.Equals(FriendlyName(n), name, StringComparison.OrdinalIgnoreCase);

    // ---- public API ----------------------------------------------------------------------------

    /// <summary>All monitors that are connected and available (on), active or not.</summary>
    public static List<MonitorInfo> GetMonitors()
    {
        if (DemoHardware.On)
        {
            return DemoDisplays.GetMonitors();
        }

        var result = new Dictionary<string, MonitorInfo>();
        foreach (var p in Query(QDC_ALL_PATHS))
        {
            if (p.target.targetAvailable == 0)
            {
                continue;
            }

            var n = GetTargetName(p.target);
            string key = MonitorId(p.target, n);
            bool active = (p.flags & PATH_ACTIVE) != 0;
            result[key] = result.TryGetValue(key, out var existing)
                ? existing with { Active = existing.Active || active }
                : new MonitorInfo(key, FriendlyName(n), active);
        }
        return result.Values.ToList();
    }

    /// <summary>
    /// Turn on exactly these monitors (everything else off). With <paramref name="mirror"/>, they share one
    /// picture where the GPU allows it. Missing monitors throw <see cref="MonitorNotFoundException"/> unless
    /// <paramref name="skipMissing"/> is set (then the rest are applied, as long as at least one is available).
    /// </summary>
    public static void SetActive(IReadOnlyList<(string? id, string name)> monitors, bool mirror, bool skipMissing = false)
    {
        if (DemoHardware.On)
        {
            DemoDisplays.SetActive(monitors, mirror, skipMissing);
            return;
        }

        if (monitors.Count == 0)
        {
            throw new ArgumentException("No displays chosen");
        }

        if (monitors.Count == 1 && !mirror) { ShowOnly(monitors[0].id, monitors[0].name); return; }

        var picker = new PathPicker(Query(QDC_ALL_PATHS));
        var submitted = new List<SubmittedPath>();
        (uint, int, uint)? mirrorSource = null;

        foreach (var (id, name) in monitors)
        {
            PathPicker.Picked? pick;
            try
            {
                pick = picker.Pick(id, name, mirror ? mirrorSource : null);
            }
            catch (MonitorNotFoundException) when (skipMissing)
            {
                continue;
            }

            if (pick is not { } picked)
            {
                if (skipMissing)
                {
                    continue;
                }

                throw new InvalidOperationException($"No free video output for '{name}'");
            }

            var path = picked.Path;
            mirrorSource ??= Key(path.source.adapterId, path.source.id);
            path.flags = PATH_ACTIVE;
            path.source.modeInfoIdx = IDX_INVALID;
            path.target.modeInfoIdx = IDX_INVALID;
            submitted.Add(new SubmittedPath(path, picked.Name, picked.WasActive));
        }
        if (submitted.Count == 0)
        {
            throw new MonitorNotFoundException(monitors[0].name);
        }

        ApplyPaths(submitted);
    }

    /// <summary>
    /// Turn on exactly these paths. Windows' saved arrangement for this set of displays comes first, so a display
    /// turned back on gets the rotation, position and resolution it last had alongside these same displays (a desk
    /// monitor kept in portrait, say). Windows has none the first time a set is used; then the paths go in as they
    /// are and Windows picks the modes, landscape for a display that was off. That result is saved as the set's
    /// arrangement, so a display rotated by hand afterwards keeps its rotation from the next switch on.
    /// </summary>
    /// <param name="paths">The paths to turn on, main display first, flags and mode indexes already rewritten.</param>
    /// <exception cref="InvalidOperationException">Windows rejected the paths both ways.</exception>
    static void ApplyPaths(IReadOnlyList<SubmittedPath> paths)
    {
        var array = paths.Select(p => p.Path).ToArray();

        // The saved arrangement: Microsoft's combination for "path information only, modes from the database,
        // ignore the path order". It fails when Windows has no entry for these paths.
        int saved = SetDisplayConfig((uint)array.Length, array, 0, null,
                                     SDC_APPLY | SDC_TOPOLOGY_SUPPLIED | SDC_ALLOW_PATH_ORDER_CHANGES);
        if (saved == 0)
        {
            return;
        }

        Logger.Info("Saved arrangement not applied ({Result}); Windows picks the modes", saved);

        // No SDC_ALLOW_PATH_ORDER_CHANGES here: Microsoft allows it only with SDC_TOPOLOGY_SUPPLIED. Windows 11 ignored
        // it, but Windows 10 rejected every multi-display switch with ERROR_INVALID_PARAMETER (87).
        int r = SetDisplayConfig((uint)array.Length, array, 0, null,
                                 SDC_APPLY | SDC_USE_SUPPLIED | SDC_ALLOW_CHANGES | SDC_SAVE);
        if (r != 0)
        {
            ThrowSetFailed(r, paths);
        }
    }

    /// <summary>
    /// Log the paths a rejected SetDisplayConfig was given, then throw. The detail goes to the log only, so the
    /// popup keeps its short message while a user's log still shows what Windows refused.
    /// </summary>
    /// <param name="result">The Win32 error SetDisplayConfig returned.</param>
    /// <param name="paths">The paths that were submitted, in order.</param>
    [DoesNotReturn]
    static void ThrowSetFailed(int result, IReadOnlyList<SubmittedPath> paths)
    {
        var described = paths.Select(DescribePath);
        Logger.Warn("SetDisplayConfig returned {Result} for: {Paths}", result, string.Join(" · ", described));
        throw new InvalidOperationException($"SetDisplayConfig failed ({result})");
    }

    /// <summary>A path handed to SetDisplayConfig, with what the failure log needs that the submitted copy no longer shows.</summary>
    /// <param name="Path">The path as submitted (flags and mode indexes already rewritten).</param>
    /// <param name="Name">The target's name, for the display's friendly name.</param>
    /// <param name="WasActive">Whether the path was active before the switch, i.e. the display was already on.</param>
    readonly record struct SubmittedPath(PathInfo Path, TargetName Name, bool WasActive);

    /// <summary>One submitted path for the log: the display, whether it was on, its adapter, source and target ids, and the target fields Windows reported.</summary>
    static string DescribePath(SubmittedPath s)
    {
        var p = s.Path;
        var t = p.target;
        string state = s.WasActive ? "was on" : "was off";
        return $"{FriendlyName(s.Name)} ({state}, adapter {t.adapterId.High:x}:{t.adapterId.Low:x}, source {p.source.id}, target {t.id}, " +
               $"output {t.outputTechnology}, rotation {t.rotation}, scaling {t.scaling}, " +
               $"refresh {t.refreshNum}/{t.refreshDen}, scan {t.scanLineOrdering})";
    }

    static (uint, int, uint) Key(LUID adapter, uint id) => (adapter.Low, adapter.High, id);

    /// <summary>
    /// Chooses the path that turns each display on, one display at a time, from every path Windows reports. A display
    /// can be reached through several paths (one per video output it could use); each output and each display is
    /// used once.
    /// </summary>
    sealed class PathPicker
    {
        /// <summary>A chosen path, its display's name, and whether it was on before the switch.</summary>
        public readonly record struct Picked(PathInfo Path, TargetName Name, bool WasActive);

        readonly List<(PathInfo path, TargetName name)> _available;
        readonly HashSet<(uint, int, uint)> _usedSources = new();
        readonly HashSet<(uint, int, uint)> _usedTargets = new();

        /// <param name="all">The paths from <c>QDC_ALL_PATHS</c>; those to displays Windows can't see are ignored.</param>
        public PathPicker(PathInfo[] all)
        {
            _available = all.Where(p => p.target.targetAvailable != 0)
                            .Select(p => (path: p, name: GetTargetName(p.target)))
                            .ToList();
        }

        /// <summary>
        /// The path for a display, matched by device path and then by name. Its current path comes first, then any
        /// path whose video output is still free.
        /// </summary>
        /// <param name="shareSource">For mirroring: prefer the path on this output, which an earlier display uses.</param>
        /// <returns>The path, or null when the display is there but every output that reaches it is taken.</returns>
        /// <exception cref="MonitorNotFoundException">The display isn't connected or is switched off.</exception>
        public Picked? Pick(string? id, string name, (uint, int, uint)? shareSource)
        {
            var candidates = _available.Where(x => IsMonitor(x.name, id, name, true)).ToList();
            if (candidates.Count == 0)
            {
                candidates = _available.Where(x => IsMonitor(x.name, id, name, false)).ToList();
            }

            candidates = candidates.Where(x => !_usedTargets.Contains(Key(x.path.target.adapterId, x.path.target.id)))
                                   .OrderByDescending(x => (x.path.flags & PATH_ACTIVE) != 0)
                                   .ToList();
            if (candidates.Count == 0)
            {
                throw new MonitorNotFoundException(name);
            }

            int index = -1;
            if (shareSource is { } shared)
            {
                index = candidates.FindIndex(x => Key(x.path.source.adapterId, x.path.source.id) == shared);
            }

            if (index < 0)
            {
                index = candidates.FindIndex(x => !_usedSources.Contains(Key(x.path.source.adapterId, x.path.source.id)));
            }

            if (index < 0)
            {
                return null;
            }

            var (path, pathName) = candidates[index];
            _usedSources.Add(Key(path.source.adapterId, path.source.id));
            _usedTargets.Add(Key(path.target.adapterId, path.target.id));
            return new Picked(path, pathName, (path.flags & PATH_ACTIVE) != 0);
        }
    }

    /// <summary>Show the desktop on this monitor only. Throws if the monitor is not connected/on.</summary>
    public static void ShowOnly(string? id, string name)
    {
        if (DemoHardware.On)
        {
            DemoDisplays.ShowOnly(id, name);
            return;
        }

        // A single display always has a free output, so a pick only fails when the display isn't there.
        var picked = new PathPicker(Query(QDC_ALL_PATHS)).Pick(id, name, null) ?? throw new MonitorNotFoundException(name);
        var path = picked.Path;
        path.flags = PATH_ACTIVE;
        path.source.modeInfoIdx = IDX_INVALID;
        path.target.modeInfoIdx = IDX_INVALID;
        ApplyPaths(new[] { new SubmittedPath(path, picked.Name, picked.WasActive) });
    }

    /// <summary>Extend the desktop across all connected monitors, with this one as the main display.</summary>
    public static void ExtendWithPrimary(string? id, string name)
    {
        if (DemoHardware.On)
        {
            DemoDisplays.ExtendWithPrimary(id, name);
            return;
        }

        if (!GetMonitors().Any(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new MonitorNotFoundException(name);
        }

        int r = SetDisplayConfig(0, null, 0, null, SDC_APPLY | SDC_TOPOLOGY_EXTEND);
        if (r != 0)
        {
            throw new InvalidOperationException($"SetDisplayConfig (extend) failed ({r})");
        }

        Thread.Sleep(800);
        SetPrimary(id, name);
    }

    /// <summary>Duplicate the desktop on all connected monitors.</summary>
    public static void Duplicate()
    {
        if (DemoHardware.On)
        {
            DemoDisplays.Duplicate();
            return;
        }

        int r = SetDisplayConfig(0, null, 0, null, SDC_APPLY | SDC_TOPOLOGY_CLONE);
        if (r != 0)
        {
            throw new InvalidOperationException($"SetDisplayConfig (duplicate) failed ({r})");
        }
    }

    /// <summary>GDI device name (\\.\DISPLAYn) of an active monitor, or null.</summary>
    static string? ActiveGdiName(string? id, string name)
    {
        var active = Query(QDC_ONLY_ACTIVE_PATHS).Select(p => (path: p, name: GetTargetName(p.target)));
        var hit = active.FirstOrDefault(x => IsMonitor(x.name, id, name, true));
        if (hit.name.devicePath == null)
        {
            hit = active.FirstOrDefault(x => IsMonitor(x.name, id, name, false));
        }

        return hit.name.devicePath == null ? null : GetGdiName(hit.path.source);
    }

    /// <summary>
    /// Make an active monitor the main display by moving it to (0,0) and shifting the others by the same amount,
    /// so the arrangement (rotation, resolution, refresh rate, relative positions) is otherwise kept.
    /// </summary>
    /// <remarks>
    /// This goes through SetDisplayConfig with the current modes rather than ChangeDisplaySettingsEx. After a switch to
    /// Windows' saved arrangement, the ChangeDisplaySettingsEx route was refused (DISP_CHANGE_BADPARAM) and left half
    /// applied: one display at 60 Hz with the other's resolution, and the main display unchanged. A failure here is
    /// logged and not thrown, because the displays the setup asked for are already on.
    /// </remarks>
    public static void SetPrimary(string? id, string name)
    {
        if (DemoHardware.On)
        {
            DemoDisplays.SetPrimary(id, name);
            return;
        }

        var (paths, modes) = QueryWithModes(QDC_ONLY_ACTIVE_PATHS);
        int main = FindPath(paths, id, name);
        if (main < 0)
        {
            throw new MonitorNotFoundException(name);
        }

        uint sourceMode = paths[main].source.modeInfoIdx;
        if (sourceMode == IDX_INVALID || sourceMode >= modes.Length)
        {
            Logger.Warn("Can't make {Name} the main display: Windows reported no position for it", name);
            return;
        }

        int dx = modes[sourceMode].sourceX, dy = modes[sourceMode].sourceY;
        if (dx == 0 && dy == 0)
        {
            return; // already the main display
        }

        // Shift every desktop by the same amount. Mirrored displays share a source mode, so each is moved once.
        for (int i = 0; i < modes.Length; i++)
        {
            if (modes[i].infoType == MODE_INFO_TYPE_SOURCE)
            {
                modes[i].sourceX -= dx;
                modes[i].sourceY -= dy;
            }
        }

        int r = SetDisplayConfig((uint)paths.Length, paths, (uint)modes.Length, modes,
                                 SDC_APPLY | SDC_USE_SUPPLIED | SDC_ALLOW_CHANGES | SDC_SAVE);
        if (r != 0)
        {
            Logger.Warn("Making {Name} the main display failed ({Result})", name, r);
        }
    }

    /// <summary>Index of the path that drives this monitor (by device path, else by name), or -1.</summary>
    static int FindPath(PathInfo[] paths, string? id, string name)
    {
        var names = paths.Select(p => GetTargetName(p.target)).ToList();
        int index = names.FindIndex(n => IsMonitor(n, id, name, true));
        return index >= 0 ? index : names.FindIndex(n => IsMonitor(n, id, name, false));
    }

    static DEVMODE NewDevMode() => new() { dmSize = (short)Marshal.SizeOf<DEVMODE>(), dmDeviceName = "", dmFormName = "" };

    /// <summary>Refresh rates available at the monitor's current resolution (empty if it's not active).</summary>
    public static List<int> GetRefreshRates(string? id, string name)
    {
        if (DemoHardware.On)
        {
            return DemoDisplays.GetRefreshRates(id, name);
        }

        var gdi = ActiveGdiName(id, name);
        if (gdi == null)
        {
            return new();
        }

        var cur = NewDevMode();
        if (!EnumDisplaySettings(gdi, ENUM_CURRENT_SETTINGS, ref cur))
        {
            return new();
        }

        var rates = new SortedSet<int>();
        var dm = NewDevMode();
        for (int i = 0; EnumDisplaySettings(gdi, i, ref dm); i++)
        {
            if (dm.dmPelsWidth == cur.dmPelsWidth && dm.dmPelsHeight == cur.dmPelsHeight && (dm.dmDisplayFlags & 2) == 0)
            {
                rates.Add(dm.dmDisplayFrequency);
            }
        }

        return rates.Reverse().ToList();
    }

    /// <summary>
    /// Every connected display with its current mode and what it offers. A TV in standby can still be
    /// connected but offer fewer modes, so these values show what Windows saw at a given moment.
    /// </summary>
    public static List<DisplayState> GetDisplayStates() =>
        DemoHardware.On ? DemoDisplays.GetDisplayStates() : GetMonitors().Select(ReadState).ToList();

    /// <summary>Reads one display's current mode and the best modes it offers (zeros when it's off).</summary>
    static DisplayState ReadState(MonitorInfo monitor)
    {
        var off = new DisplayState(monitor.Id, monitor.Name, monitor.Active, 0, 0, 0, 0, 0, 0);
        if (!monitor.Active)
        {
            return off;
        }

        var gdi = ActiveGdiName(monitor.Id, monitor.Name);
        var cur = NewDevMode();
        if (gdi == null || !EnumDisplaySettings(gdi, ENUM_CURRENT_SETTINGS, ref cur))
        {
            return off;
        }

        // Walk the offered modes once: the best rate at the current resolution, and the largest resolution.
        int maxHz = 0, largestWidth = 0, largestHeight = 0;
        var dm = NewDevMode();
        for (int i = 0; EnumDisplaySettings(gdi, i, ref dm); i++)
        {
            bool currentSize = dm.dmPelsWidth == cur.dmPelsWidth && dm.dmPelsHeight == cur.dmPelsHeight;
            if (currentSize && (dm.dmDisplayFlags & 2) == 0 && dm.dmDisplayFrequency > maxHz)
            {
                maxHz = dm.dmDisplayFrequency;
            }

            if ((long)dm.dmPelsWidth * dm.dmPelsHeight > (long)largestWidth * largestHeight)
            {
                largestWidth = dm.dmPelsWidth;
                largestHeight = dm.dmPelsHeight;
            }
        }

        return off with
        {
            Width = cur.dmPelsWidth,
            Height = cur.dmPelsHeight,
            Hz = cur.dmDisplayFrequency,
            MaxHz = maxHz,
            LargestWidth = largestWidth,
            LargestHeight = largestHeight,
        };
    }

    /// <summary>Current refresh rate of an active monitor, or 0.</summary>
    public static int GetCurrentRefreshRate(string? id, string name)
    {
        if (DemoHardware.On)
        {
            return DemoDisplays.GetCurrentRefreshRate(id, name);
        }

        var gdi = ActiveGdiName(id, name);
        var cur = NewDevMode();
        return gdi != null && EnumDisplaySettings(gdi, ENUM_CURRENT_SETTINGS, ref cur) ? cur.dmDisplayFrequency : 0;
    }

    /// <summary>
    /// Apply a refresh-rate preference to an active monitor at its current resolution.
    /// preferred: 0 = highest available, >0 = that rate (or the closest lower one). Returns a description if it changed.
    /// </summary>
    public static string? ApplyRefreshRate(string? id, string name, int preferred) =>
        DemoHardware.On ? DemoDisplays.ApplyRefreshRate(id, name, preferred) : ApplyRefreshRate(id, name, preferred, dryRun: false);

    /// <summary>True if <see cref="ApplyRefreshRate(string?, string, int)"/> would change anything right now.</summary>
    public static bool RefreshRateNeedsChange(string? id, string name, int preferred) =>
        DemoHardware.On
            ? DemoDisplays.RefreshRateNeedsChange(id, name, preferred)
            : preferred >= 0 && ApplyRefreshRate(id, name, preferred, dryRun: true) != null;

    /// <summary>True if the monitor is active and is the main display (at 0,0).</summary>
    public static bool IsPrimary(string? id, string name)
    {
        if (DemoHardware.On)
        {
            return DemoDisplays.IsPrimary(id, name);
        }

        var gdi = ActiveGdiName(id, name);
        var dm = NewDevMode();
        return gdi != null && EnumDisplaySettings(gdi, ENUM_CURRENT_SETTINGS, ref dm) && dm.dmPositionX == 0 && dm.dmPositionY == 0;
    }

    private static string? ApplyRefreshRate(string? id, string name, int preferred, bool dryRun)
    {
        var gdi = ActiveGdiName(id, name);
        if (gdi == null)
        {
            return null;
        }

        var cur = NewDevMode();
        if (!EnumDisplaySettings(gdi, ENUM_CURRENT_SETTINGS, ref cur))
        {
            return null;
        }

        DEVMODE? best = null;
        var dm = NewDevMode();
        for (int i = 0; EnumDisplaySettings(gdi, i, ref dm); i++)
        {
            if (dm.dmPelsWidth != cur.dmPelsWidth || dm.dmPelsHeight != cur.dmPelsHeight || (dm.dmDisplayFlags & 2) != 0)
            {
                continue;
            }

            if (preferred > 0 && dm.dmDisplayFrequency > preferred)
            {
                continue;
            }

            if (best == null || dm.dmDisplayFrequency > best.Value.dmDisplayFrequency)
            {
                best = dm;
            }
        }
        if (best == null || best.Value.dmDisplayFrequency == cur.dmDisplayFrequency)
        {
            return null;
        }

        if (dryRun)
        {
            return $"{name}: {cur.dmDisplayFrequency} → {best.Value.dmDisplayFrequency} Hz";
        }

        var target = best.Value;
        target.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;
        int r = ChangeDisplaySettingsEx(gdi, ref target, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
        return $"{name}: {cur.dmDisplayFrequency} → {target.dmDisplayFrequency} Hz" + (r == 0 ? "" : $" (error {r})");
    }
}

public sealed class MonitorNotFoundException(string name)
    : Exception($"'{name}' isn't connected or is switched off")
{
    public string DisplayName { get; } = name;
}
