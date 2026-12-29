using HubDisplaySwitch.Classes.Settings;
using HubDisplaySwitch.Services;
using HubDisplaySwitch.Services.HubControl;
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

        // The kit's Home Assistant row applies the switch through the host itself; the page only saves it.
        HomeAssistantRow.Host = MainWindow.HomeAssistant.Host;
        HomeAssistantRow.Window = SettingsWindow.GetCurrent();
        HomeAssistantRow.Header = () => UiText.Get("Let Home Assistant switch setups");
        HomeAssistantRow.IsOn = Settings.HomeAssistant;
        HomeAssistantRow.EnabledChanged += on =>
        {
            Settings.HomeAssistant = on;
            SettingsManager.SaveSettings();
        };

        Loaded += (_, _) =>
        {
            ResetRow.Window = SettingsWindow.GetCurrent();
            HomeAssistantRow.Window ??= SettingsWindow.GetCurrent();
            AutoSwitch.IsOn = !Settings.Paused;

            // Switching at start and automatic switching both follow hubs; with no hub setup there is nothing to set.
            var hubOnly = Settings.HasHubSetups ? Visibility.Visible : Visibility.Collapsed;
            AutoSwitch.Visibility = hubOnly;
            ApplyOnStartSwitch.Visibility = hubOnly;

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
            MainWindow.Shortcuts.Changed -= ShowShortcuts;
            UiText.Changed -= ShowShortcuts;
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
        var controlledHubs = SettingsManager.Current.Setups.SelectMany(s => s.ControlledHubs).ToList();
        SettingsManager.Reset();
        MainWindow.Engine.SettingsChanged();
        _ = HubPermissions.ReleaseUnusedAsync(controlledHubs, MainWindow.Engine.IsTurningOff);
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
