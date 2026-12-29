using HubDisplaySwitch.Classes;
using HubDisplaySwitch.Classes.Settings;
using HubDisplaySwitch.Services;
using HubDisplaySwitch.Services.HomeAssistant;
using HubDisplaySwitch.Windows;
using Microsoft.UI.Xaml;
using Microsoft.Win32;
using WinUIAppKit;
using WinUIAppKit.Hosting;
using WinUIAppKit.Logging;
using WinUIAppKit.Localization;
using WinUIAppKit.Startup;
using WinUIAppKit.Theming;
using WinUIAppKit.Tray;
using static WinUIAppKit.Interop.NativeMethods;

namespace HubDisplaySwitch;

/// <summary>
/// Hidden, resident host window (1×1, off-screen, never closes). Owns the tray icon, the
/// <see cref="SwitchEngine"/>, the switcher flyout and the on-screen popup. Exit happens only from the
/// tray menu. Tray, single-instance and startup plumbing come from the WinUI App Kit.
/// </summary>
public sealed partial class MainWindow : Window
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    // App identity. Never reuse a sibling app's values: a shared tray GUID or mutex makes the apps
    // collide. These are unchanged from before the kit so Windows keeps the tray icon's show/hide choice.
    public const string HostTitle = "Hub Display Switch Host";
    private const string MutexName = "HubDisplaySwitch";
    private const string ShowSettingsMessageName = "HubDisplaySwitch_ShowSettings";
    private static readonly Guid TrayGuid = new("5b0f1c7e-3c1a-4e8e-9a35-6f1d2a7c4b11");

    /// <summary>"Start with Windows" (manifest task id / unpackaged Run value).</summary>
    public static StartupRegistration Startup { get; } = new("HubDisplaySwitchStartup", "DisplaySwitchr");

    public static SwitchEngine Engine { get; private set; } = null!;

    /// <summary>Home Assistant control (Settings, off by default).</summary>
    public static HomeAssistantBridge HomeAssistant { get; private set; } = null!;

    /// <summary>Switching setups with keyboard shortcuts (Settings, off by default).</summary>
    public static ShortcutSwitching Shortcuts { get; private set; } = null!;

    public static MainWindow Instance { get; private set; } = null!;

    private readonly HostWindow _host;
    private readonly TrayIcon _tray;
    private readonly SwitcherWindow _switcher;
    private readonly OsdWindow _osd;
    private readonly global::Windows.UI.ViewManagement.UISettings _uiSettings = new();

    /// <summary>
    /// Single instance: if another copy is running, hand it "show settings" (unless this is a sign-in
    /// launch) and return false. Called by <see cref="App"/> before settings load, so a second launch
    /// never touches the settings file.
    /// </summary>
    public static bool ClaimSingleInstance()
    {
        if (SingleInstance.TryClaim(MutexName))
        {
            return true;
        }

        if (!Startup.IsSilentLaunch())
        {
            SingleInstance.SignalRunningInstance(HostTitle, ShowSettingsMessageName);
        }

        return false;
    }

    public MainWindow()
    {
        InitializeComponent();
        Instance = this;

        // The kit's hidden host (TRAY-7): 1x1 off-screen tool window that answers a second launch.
        _host = new HostWindow(this, HostTitle, ShowSettingsMessageName);
        _host.ShowRequested += SettingsWindow.ShowInstance;
        RegisterApplicationRestart("--silent", 0);

        Engine = new SwitchEngine(DispatcherQueue);
        HomeAssistant = new HomeAssistantBridge(DispatcherQueue, Engine);
        Shortcuts = new ShortcutSwitching(_host.Hwnd, Engine);
        _osd = new OsdWindow();   // its OsdController registers it with HostWindow.CloseOnExit
        _switcher = new SwitcherWindow();
        Engine.Popup += (title, subtitle, state) => _osd.Present(title, subtitle, state);
        Engine.StateChanged += () => { UpdateTrayIcon(); _switcher.Refresh(); Shortcuts.Sync(); };

        _tray = new TrayIcon(_host.Hwnd, TrayGuid, "HubDisplaySwitch_TrayCallback");
        _tray.Clicked += a => _switcher.Toggle(a.X, a.Y);
        _tray.DoubleClicked += a => _switcher.ShowAt(a.X, a.Y);   // the first click already opened it; keep it open
        _tray.ContextMenuRequested += ShowContextMenu;
        _tray.RenderNeeded += UpdateTrayIcon;
        // Follow the new layout: re-centre a visible popup and re-park the hidden windows. The engine also
        // re-checks refresh rates when a display wakes up (a TV turned on long after the switch).
        _tray.DisplayChanged += () => { _osd.Reposition(); _switcher.OnDisplayChanged(); Engine.DisplaysChanged(); };

        // Locks and unlocks are logged, so a sign-in screen that comes up broken can be matched with a
        // switch made while the PC was locked.
        SystemEvents.SessionSwitch += OnSessionSwitch;

        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        AppTheme.Changed += UpdateTrayIcon;
        UiText.Changed += () => { UpdateTrayIcon(); _switcher.Refresh(); };
        // The shared "Our other apps" page has its own strings; point it at our language choice.
        TechnicallyReal.Promo.PromoLocalization.LocaleProvider = () => UiText.Locale;
        UiText.Changed += TechnicallyReal.Promo.PromoLocalization.Refresh;
        _uiSettings.ColorValuesChanged += (_, _) => DispatcherQueue.TryEnqueue(UpdateTrayIcon);

        // Exit steps run in this order when the user picks Exit (HostWindow.Exit), and when Windows signs out,
        // shuts down or closes the app for an update.
        _host.AddExitStep("save settings", SettingsManager.SaveSettings);
        _host.AddExitStep("stop the Home Assistant connection", HomeAssistant.Dispose);
        _host.AddExitStep("release the keyboard shortcuts", Shortcuts.Dispose);
        _host.AddExitStep("stop watching session locks", () => SystemEvents.SessionSwitch -= OnSessionSwitch);
        _host.AddExitStep("stop watching for wake-ups", () => SystemEvents.PowerModeChanged -= OnPowerModeChanged);
        _host.AddExitStep("stop the switch engine and turn USB hubs back on", Engine.Dispose);
        _host.AddExitStep("remove the tray icon", _tray.Dispose);

        if (SettingsManager.IsFirstRun && SettingsManager.Current.Startup)
        {
            _ = Startup.RegisterOnFirstRunAsync();
        }

        Startup.RemoveUnpackagedEntries("HubDisplaySwitch", "Hub Display Switch", "Display Switchr");   // the original watcher's Run value, and the names before each rename

        Logger.Info("Started v{Version}, {Count} setup(s), packaged={Packaged}",
            AppEnvironment.Version, SettingsManager.Current.Setups.Count, AppEnvironment.IsPackaged);
        Engine.Start();
        HomeAssistant.Sync();   // after the engine, so Home Assistant first sees the setup the app started on
        Shortcuts.Sync();

        // The icon is added on its first Update, and Explorer keeps that first tooltip as the icon's
        // screen-reader name, so it is added only once the engine knows the active setup (kit gotcha).
        UpdateTrayIcon();

        // An unreadable settings file was replaced by defaults: say so on this launch, even a silent one,
        // because the next launch loads the new file normally (CONF-2). The Settings page shows the notice.
        if (SettingsManager.NeedsResetNotice)
        {
            SettingsWindow.ShowSettings();
        }
        else if (!Startup.IsSilentLaunch() || SettingsManager.IsFirstRun)
        {
            SettingsWindow.ShowInstance();
        }
    }

    // ── Tray icon ───────────────────────────────────────────────────────
    public void UpdateTrayIcon()
    {
        var png = TrayIconRenderer.Render(SettingsManager.Current.ShowsPaused, TrayIcon.TaskbarIsDark(), TrayIcon.IconPixelSize);
        _tray.Update(png, TrayTooltip());
    }

    private static string TrayTooltip()
    {
        string setup = Engine.Active?.Name ?? UiText.Get("no setup");
        return "DisplaySwitchr – " + (SettingsManager.Current.ShowsPaused ? UiText.Format("{{setup}} (paused)", ("setup", setup)) : setup);
    }

    /// <summary>
    /// Passes Windows' lock and unlock to the engine, which logs them with the displays. Other session
    /// changes (remote connections, console switches) are only logged. Raised on a SystemEvents thread.
    /// </summary>
    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
                DispatcherQueue.TryEnqueue(() => Engine.SessionLockChanged(locked: true));
                break;
            case SessionSwitchReason.SessionUnlock:
                DispatcherQueue.TryEnqueue(() => Engine.SessionLockChanged(locked: false));
                break;
            default:
                Logger.Info("Session change: {Reason}", e.Reason);
                break;
        }
    }

    /// <summary>Tells the engine when the PC wakes up. Raised on a SystemEvents thread.</summary>
    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            DispatcherQueue.TryEnqueue(Engine.Resumed);
        }
    }

    private void ShowContextMenu(int x, int y)
    {
        var s = SettingsManager.Current;
        var menu = new TrayMenu();
        foreach (var setup in s.Setups.ToList())
        {
            menu.Add(setup.Name, () => Engine.Apply(setup, SwitchReason.Manual), isChecked: Engine.Active?.Id == setup.Id);
        }

        menu.AddSeparator();

        // Pausing only means something while a setup switches on its hubs.
        if (s.HasHubSetups)
        {
            menu.Add(UiText.Get(s.Paused ? "Resume auto-switching" : "Pause auto-switching"), () => Engine.SetPaused(!SettingsManager.Current.Paused));
        }

        menu.Add(UiText.Get("kit.settings.title"), SettingsWindow.ShowInstance)
            .Add(UiText.Get("kit.about.open-logs-folder"), AppLogging.OpenLogsFolder)
            .AddSeparator()
            .Add(UiText.Get("Exit"), ExitApp)
            .Show(_host.Hwnd, x, y);
    }

    /// <summary>Exits through the host: the exit steps run in order, the log is flushed, then the process ends.</summary>
    public void ExitApp() => _host.Exit();
}
