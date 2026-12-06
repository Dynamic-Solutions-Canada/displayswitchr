using System.Net.NetworkInformation;
using HubDisplaySwitch.Classes.Settings;
using HubDisplaySwitch.Services;
using HubDisplaySwitch.Services.HomeAssistant;
using HubDisplaySwitch.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Controls;
using WinUIAppKit.Localization;
using WinUIAppKit.Settings;
using WinUIAppKit.Shortcuts;

namespace HubDisplaySwitch.Pages;

/// <summary>
/// App-wide settings (the NavigationView's built-in Settings item). Start with Windows, language and
/// theme are winui-app-kit's shared rows (UI-4); this page saves what they report. Every edit saves at
/// once, with no Save button.
/// </summary>
public sealed partial class GeneralPage : Page
{
    public UserSettings Settings => SettingsManager.Current;
    private bool _initializing = true;

    /// <summary>The Public networks found by the last check; the warning bar shows while there are any.</summary>
    private IReadOnlyList<PublicNetwork> _publicNetworks = [];

    /// <summary>The settings window, watched so the network check reruns when the user comes back from Windows Settings.</summary>
    private Window? _window;

    public GeneralPage()
    {
        InitializeComponent();

        // The kit's rows apply a change themselves and report it; the settings object saves it.
        StartupRow.Registration = MainWindow.Startup;
        StartupRow.StatusChanged += OnStartupStatus;
        LanguageRow.ChoiceChanged += identity => Settings.Language = identity ?? "";
        ThemeRow.ChoiceChanged += choice => Settings.AppTheme = choice;

        // After an unreadable settings file, say once that the defaults are in use (CONF-2).
        if (SettingsManager.TakeResetNotice() is { } notice)
        {
            NoticeHost.Content = SettingsResetNotice.Create(notice.BackupPath);
        }

        // The kit's "Reset settings" row asks and reports; the reset itself, and what it says about the
        // setups being replaced, are the app's (CONF-4).
        ResetRow.ResetAsync = ResetSettingsAsync;
        ResetRow.KeptNote = () => UiText.Get("Your setups are replaced by one default setup for the displays and audio in use now. Start with Windows stays as it is.");
        ResetRow.ResetCompleted += ShowResetSetups;

        Loaded += (_, _) =>
        {
            ResetRow.Window = SettingsWindow.GetCurrent();
            AutoSwitch.IsOn = !Settings.Paused;

            // Switching at start and automatic switching both follow hubs; with no hub setup there is nothing to set.
            var hubOnly = Settings.HasHubSetups ? Visibility.Visible : Visibility.Collapsed;
            AutoSwitch.Visibility = hubOnly;
            ApplyOnStartSwitch.Visibility = hubOnly;
            HomeAssistantSwitch.IsOn = Settings.HomeAssistant;
            ShowHomeAssistant();
            MainWindow.HomeAssistant.StatusChanged += ShowHomeAssistant;
            UiText.Changed += ShowHomeAssistant;

            // A network's category changes in Windows Settings, with no event the app can cheaply watch, so check
            // again whenever the user comes back to this window, and when the PC's networks change.
            _window = SettingsWindow.GetCurrent();
            if (_window != null)
            {
                _window.Activated += Window_Activated;
            }

            NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
            _ = CheckNetworksAsync();

            ShortcutsSwitch.IsOn = Settings.KeyboardShortcuts;
            SetUpRecorder(NextRecorder, SetupShortcuts.Next, SetupShortcuts.DefaultNext, () => Settings.NextShortcut, v => Settings.NextShortcut = v);
            SetUpRecorder(PreviousRecorder, SetupShortcuts.Previous, SetupShortcuts.DefaultPrevious, () => Settings.PreviousShortcut, v => Settings.PreviousShortcut = v);
            ShowShortcuts();
            MainWindow.Shortcuts.Changed += ShowShortcuts;
            UiText.Changed += ShowShortcuts;
            _initializing = false;
        };
        Unloaded += (_, _) =>
        {
            MainWindow.HomeAssistant.StatusChanged -= ShowHomeAssistant;
            UiText.Changed -= ShowHomeAssistant;
            NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
            MainWindow.Shortcuts.Changed -= ShowShortcuts;
            UiText.Changed -= ShowShortcuts;
            if (_window != null)
            {
                _window.Activated -= Window_Activated;
                _window = null;
            }
        };
    }

    private void Persist(object sender, RoutedEventArgs e)
    {
        if (!_initializing)
        {
            SettingsManager.SaveSettings();
        }
    }

    private void AutoSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        MainWindow.Engine.SetPaused(!AutoSwitch.IsOn);
    }

    private void HomeAssistant_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        MainWindow.HomeAssistant.SetEnabled(HomeAssistantSwitch.IsOn);
        ShowHomeAssistant();
        _ = CheckNetworksAsync();
    }

    /// <summary>
    /// Shows the Home Assistant details while the feature is on: where the connection stands, and the key to paste
    /// into Home Assistant. Built in code, so it is also called on a language change.
    /// </summary>
    private void ShowHomeAssistant()
    {
        var bridge = MainWindow.HomeAssistant;
        bool on = Settings.HomeAssistant;
        HomeAssistantDetails.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        ShowPublicNetworks();
        HomeAssistantKeyBox.Text = bridge.Key;
        HomeAssistantStatusText.Text = bridge.Status switch
        {
            HomeAssistantStatus.Connected => UiText.Get("Connected to Home Assistant."),
            HomeAssistantStatus.PortInUse => UiText.Get("Couldn't start: another app is using port 6053. Turn this off and on again to retry."),
            HomeAssistantStatus.Failed => UiText.Get("Couldn't start the connection. The log has the details. Turn this off and on again to retry."),
            _ => UiText.Get("Waiting for Home Assistant. It shows this PC as a discovered ESPHome device under Settings, Devices & services."),
        };
    }

    /// <summary>
    /// Warns while the feature is on and a network Home Assistant could use is Public: the package's firewall rule only
    /// opens the port on Private and Domain networks, so Home Assistant may discover the PC there but can't connect.
    /// </summary>
    private void ShowPublicNetworks()
    {
        bool show = Settings.HomeAssistant && _publicNetworks.Count > 0;
        PublicNetworkBar.IsOpen = show;
        if (show)
        {
            PublicNetworkBar.Title = UiText.Get("Home Assistant can't connect on a public network");
            PublicNetworkBar.Message = UiText.Format(
                "Windows treats \"{{networks}}\" as public, which blocks Home Assistant. Change the network profile type to Private in network settings.",
                ("networks", string.Join(", ", _publicNetworks.Select(n => n.Name))));
        }
    }

    /// <summary>Asks Windows which networks are Public (blocking COM calls, so off the UI thread), then updates the warning.</summary>
    private async Task CheckNetworksAsync()
    {
        if (!Settings.HomeAssistant)
        {
            _publicNetworks = [];
            ShowPublicNetworks();
            return;
        }

        _publicNetworks = await Task.Run(PublicNetworks.Find);
        ShowPublicNetworks();
    }

    private void Window_Activated(object sender, WindowActivatedEventArgs e)
    {
        if (e.WindowActivationState != WindowActivationState.Deactivated)
        {
            _ = CheckNetworksAsync();
        }
    }

    /// <summary>Raised on a network thread; the check runs from the UI thread.</summary>
    private void OnNetworkAddressChanged(object? sender, EventArgs e) =>
        DispatcherQueue.TryEnqueue(() => _ = CheckNetworksAsync());

    /// <summary>Opens the Windows Settings page (Wi-Fi or Ethernet) where the first Public network can be made Private.</summary>
    private async void OpenNetworkSettings_Click(object sender, RoutedEventArgs e)
    {
        if (_publicNetworks.FirstOrDefault() is { } network)
        {
            await global::Windows.System.Launcher.LaunchUriAsync(network.SettingsPage);
        }
    }

    private void CopyKey_Click(object sender, RoutedEventArgs e)
    {
        var package = new global::Windows.ApplicationModel.DataTransfer.DataPackage();
        package.SetText(MainWindow.HomeAssistant.Key);
        global::Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
    }

    /// <summary>Replaces the encryption key after asking (the kit's dialog, which defaults to Cancel, UI-6).</summary>
    private async void NewKey_Click(object sender, RoutedEventArgs e)
    {
        if (SettingsWindow.GetCurrent() is not { } window)
        {
            return;
        }

        bool confirmed = await WinUIAppKit.Windowing.ConfirmDialog.ConfirmAsync(
            window,
            UiText.Get("Make a new encryption key?"),
            UiText.Get("Home Assistant stops working with this PC until you give it the new key. The device and its entities stay as they are."),
            UiText.Get("New key"));
        if (confirmed)
        {
            MainWindow.HomeAssistant.NewKey();
            ShowHomeAssistant();
        }
    }

    // ── Keyboard shortcuts ─────────────────────────────────────────────

    private void ShortcutsSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        Settings.KeyboardShortcuts = ShortcutsSwitch.IsOn;
        SettingsManager.SaveSettings();
        MainWindow.Shortcuts.Sync();
        ShowShortcuts();
    }

    /// <summary>
    /// Connects a recorder to one saved shortcut. Saved null follows the default and SetupShortcuts.None means
    /// removed, so the recorder shows the default for null and "None" for None; restoring the default saves null.
    /// </summary>
    private void SetUpRecorder(ShortcutRecorder recorder, string name, Shortcut fallback, Func<Shortcut?> get, Action<Shortcut?> set)
    {
        recorder.Label = UiText.Get(name == SetupShortcuts.Next ? "Next setup" : "Previous setup");
        recorder.Default = fallback;
        recorder.AllowClear = true;
        recorder.Value = SetupShortcuts.Shown(get(), fallback);
        recorder.OthersInUse = () => ShortcutSwitching.Wanted().Where(kv => kv.Key != name).Select(kv => (Shortcut?)kv.Value);
        recorder.RecordingStarted += MainWindow.Shortcuts.Suspend;
        recorder.RecordingEnded += MainWindow.Shortcuts.Resume;
        recorder.Changed += value =>
        {
            set(SetupShortcuts.Saved(value, fallback));
            SettingsManager.SaveSettings();
            MainWindow.Shortcuts.Sync();
        };
    }

    /// <summary>The note under the switch: what the shortcuts do, or that another app holds one of them.</summary>
    private void ShowShortcuts()
    {
        NextRecorder.Label = UiText.Get("Next setup");
        PreviousRecorder.Label = UiText.Get("Previous setup");
        ShortcutsNote.Text = !Settings.KeyboardShortcuts
            ? UiText.Get("Switch setups from any app. While this is on, other apps don't get these keys.")
            : MainWindow.Shortcuts.Taken.Count > 0
                ? UiText.Get("Another app is already using one of these shortcuts, so it doesn't reach DisplaySwitchr. Choose a different one here.")
                : UiText.Get("Next and previous go through your setups in list order. Each setup's own shortcut is on its page.");
    }

    /// <summary>
    /// Keep the saved "Start with Windows" in step with Windows' real state, which the row reports when it
    /// loads and after every change (the user or a policy may have decided in Windows Settings).
    /// </summary>
    private void OnStartupStatus(bool isOn)
    {
        if (Settings.Startup != isOn)
        {
            Settings.Startup = isOn;
            SettingsManager.SaveSettings();
        }
    }

    /// <summary>
    /// The reset the kit's row runs after the user confirms: new defaults (one default setup for the
    /// displays and audio in use now), then the engine picks up the new setups. Start with Windows is
    /// left as it is.
    /// </summary>
    private static Task ResetSettingsAsync()
    {
        SettingsManager.Reset();
        MainWindow.Engine.SettingsChanged();
        return Task.CompletedTask;
    }

    /// <summary>
    /// After a reset, the settings window rebuilds its menu and opens the new default setup, which also
    /// leaves this page and its bindings to the old settings object.
    /// </summary>
    private static void ShowResetSetups()
    {
        SettingsWindow.GetCurrent()?.RebuildSetupItems(null);
    }
}
