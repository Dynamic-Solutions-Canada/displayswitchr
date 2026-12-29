using HubDisplaySwitch.Classes;
using HubDisplaySwitch.Classes.Settings;
using HubDisplaySwitch.Models;
using HubDisplaySwitch.Pages;
using HubDisplaySwitch.Services;
using HubDisplaySwitch.Services.HubControl;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using WinUIAppKit.Windowing;

namespace HubDisplaySwitch.Controls;

/// <summary>
/// The setup page's list of USB hubs that are turned off for some setups: while this one is in use, or while any other
/// is. Also shows the hubs that are off here because another setup keeps them for itself. Adding hubs explains and then
/// asks for Windows' one-time approval (<see cref="HubPermissions"/>); without it, none is added. Edits save at once.
/// </summary>
public sealed partial class TurnOffHubsCard : UserControl
{
    Setup? _setup;

    /// <summary>What the rows show now, so the engine's frequent changes rebuild them only when one differs.</summary>
    string _shown = "";

    /// <summary>Hubs whose approval was looked up, and whether it is there. One not looked up yet counts as approved.</summary>
    readonly Dictionary<string, bool> _granted = new(StringComparer.OrdinalIgnoreCase);

    public TurnOffHubsCard()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            MainWindow.Engine.StateChanged += Refresh;
            UiText.Changed += Rebuild;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            MainWindow.Engine.StateChanged -= Refresh;
            UiText.Changed -= Rebuild;
        };
    }

    /// <summary>Show a setup's hubs, and look up which of them still have their approval.</summary>
    public void Show(Setup setup)
    {
        _setup = setup;
        ShowProblem("");
        Rebuild();
        _ = LookUpPermissionsAsync(setup);
    }

    /// <summary>Bring the rows up to date when a hub turned off or on, or the setup now switches on one.</summary>
    public void Refresh()
    {
        if (_setup != null && Describe(_setup) != _shown)
        {
            Rebuild();
        }
    }

    async Task LookUpPermissionsAsync(Setup setup)
    {
        foreach (var hub in setup.ControlledHubs.ToList())
        {
            _granted[hub.DeviceId] = await HubPermissions.IsGrantedAsync(hub.DeviceId);
        }

        Refresh();
    }

    // ---- the rows ------------------------------------------------------------------------------
    string Describe(Setup setup) => string.Join("\n", [
        .. setup.ControlledHubs.Select(h => $"{h.DeviceId}|{UsbText.Names(h.Devices ?? [])}|{Status(setup, h)}|{setup.OnlyOnHubs.Contains(h)}"),
        .. HubKeeper.KeptForOthers(setup).Select(k => $"{k.Hub.DeviceId}|{Status(setup, k.Hub)}|{k.Owner.Name}")]);

    bool NeedsPermission(HubRef hub) => _granted.TryGetValue(hub.DeviceId, out bool granted) && !granted;

    /// <summary>The hub's status, in the interface language.</summary>
    string Status(Setup setup, HubRef hub)
    {
        if (!setup.OnlyOnHubs.Contains(hub) && MainWindow.Engine.SwitchesOn(setup, hub))
        {
            return UiText.Get("Stays on, because this setup switches on it");
        }

        if (NeedsPermission(hub))
        {
            return UiText.Get("Needs Windows' permission");
        }

        return HubSwitch.State(hub.DeviceId) switch
        {
            HubState.On => UiText.Get("On"),
            HubState.Off or HubState.Changing => UiText.Get("Turned off"),
            HubState.Unavailable => UiText.Get("Not working"),
            _ => UiText.Get("Not connected to this port"),
        };
    }

    void Rebuild()
    {
        if (_setup is not { } setup)
        {
            return;
        }

        _shown = Describe(setup);
        HubsPanel.Children.Clear();
        foreach (var hub in setup.ControlledHubs)
        {
            HubsPanel.Children.Add(Row(setup, hub));
        }

        foreach (var (hub, owner) in HubKeeper.KeptForOthers(setup))
        {
            string status = $"{Status(setup, hub)}  ·  {UiText.Format("Only on for {{setup}}", ("setup", owner.Name))}";
            HubsPanel.Children.Add(ListRow.Create(Glyphs.Usb, HubInfo.Create(hub, status)));
        }

        if (HubsPanel.Children.Count == 0)
        {
            HubsPanel.Children.Add(EmptyState.Create(UiText.Get("No hubs yet. Add one from the list, or detect it by unplugging it.")));
        }
    }

    Border Row(Setup setup, HubRef hub)
    {
        var info = HubInfo.Create(hub, Status(setup, hub));
        var rule = RuleChoice(setup.OnlyOnHubs.Contains(hub));
        rule.Margin = new Thickness(0, 6, 0, 4);
        rule.SelectionChanged += (_, _) => ChangeRule(setup, hub, IsOnlyOn(rule));
        info.Children.Add(rule);
        var controls = new List<FrameworkElement>();
        if (NeedsPermission(hub))
        {
            var allow = new Button { Content = UiText.Get("Allow…"), VerticalAlignment = VerticalAlignment.Center };
            allow.Click += async (_, _) =>
            {
                if (await AskAsync([hub]))
                {
                    Rebuild();
                }
            };
            controls.Add(allow);
        }

        var remove = new Button { Content = new FontIcon { Glyph = "\uE711", FontSize = 12 }, Padding = new Thickness(8), VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(remove, UiText.Get("Remove"));
        AutomationProperties.SetName(remove, UiText.Get("Remove"));
        remove.Click += (_, _) => Remove(setup, hub);
        controls.Add(remove);

        return ListRow.Create(Glyphs.Usb, info, controls.ToArray());
    }

    // ---- adding and removing -------------------------------------------------------------------
    /// <summary>The choice between the two rules; <see cref="IsOnlyOn"/> reads it.</summary>
    static ComboBox RuleChoice(bool onlyOn)
    {
        var choice = new ComboBox { SelectedIndex = -1 };
        choice.Items.Add(UiText.Get("Off while this setup is in use"));
        choice.Items.Add(UiText.Get("Only on for this setup"));
        choice.SelectedIndex = onlyOn ? 1 : 0;
        AutomationProperties.SetName(choice, UiText.Get("When it's off"));
        AutomationProperties.SetAutomationId(choice, "HubRule");
        return choice;
    }

    static bool IsOnlyOn(ComboBox rule) => rule.SelectedIndex == 1;

    async void Add_Click(object sender, RoutedEventArgs e)
    {
        // Kept, because the page can show another setup by the time the approval is answered.
        if (_setup is not { } setup)
        {
            return;
        }

        // Asked before adding, so a hub meant to stay on for the setup in use is never turned off in between.
        var rule = RuleChoice(onlyOn: false);
        var hubs = await HubPickerDialog.ShowAsync(XamlRoot, hubsOnly: true, setup.ControlledHubs.Select(h => h.DeviceId), rule);
        var unapproved = new List<HubRef>();
        foreach (var hub in hubs)
        {
            hub.ExactPort = true;
            if (!await HubPermissions.IsGrantedAsync(hub.DeviceId))
            {
                unapproved.Add(hub);
            }
        }

        if (hubs.Count == 0 || (unapproved.Count > 0 && !await AskAsync(unapproved)))
        {
            return;
        }

        foreach (var hub in hubs)
        {
            _granted[hub.DeviceId] = true;
        }

        (IsOnlyOn(rule) ? setup.OnlyOnHubs : setup.TurnOffHubs).AddRange(hubs);
        SettingsChanged();
    }

    void ChangeRule(Setup setup, HubRef hub, bool onlyOn)
    {
        setup.TurnOffHubs.Remove(hub);
        setup.OnlyOnHubs.Remove(hub);
        (onlyOn ? setup.OnlyOnHubs : setup.TurnOffHubs).Add(hub);

        // Later, because it rebuilds the row whose list is still closing.
        DispatcherQueue.TryEnqueue(SettingsChanged);
    }

    /// <summary>Explain what Windows is about to ask, then ask. False when the user says no at either step, or it failed.</summary>
    async Task<bool> AskAsync(IReadOnlyCollection<HubRef> hubs)
    {
        ShowProblem("");
        if (SettingsWindow.GetCurrent() is not { } window)
        {
            return false;
        }

        bool goOn = await ConfirmDialog.ConfirmAsync(
            window,
            hubs.Count == 1
                ? UiText.Format("Let DisplaySwitchr turn off \"{{hub}}\"?", ("hub", hubs.First().Name))
                : UiText.Format("Let DisplaySwitchr turn off {{count}} hubs?", ("count", hubs.Count)),
            UiText.Get("Everything plugged into a hub stops working while it's off, including headsets and controllers. If you're stuck at a hub that's off, unplug it and plug it back in.\n\nWindows needs an administrator's approval once and asks for it as \"Windows PowerShell\". It adds two scheduled tasks for each hub, which can only turn that hub off and on."),
            UiText.Get("Continue"));
        if (!goOn)
        {
            return false;
        }

        AddButton.IsEnabled = false;
        try
        {
            var result = await HubPermissions.RequestAsync(hubs);
            foreach (var hub in hubs)
            {
                _granted[hub.DeviceId] = result == HubPermissionResult.Granted;
            }

            if (result == HubPermissionResult.Granted)
            {
                MainWindow.Engine.RetryHubs();
            }
            else
            {
                ShowProblem(UiText.Get("Windows didn't give permission, so nothing changed."));
            }

            return result == HubPermissionResult.Granted;
        }
        finally
        {
            AddButton.IsEnabled = true;
        }
    }

    void Remove(Setup setup, HubRef hub)
    {
        setup.TurnOffHubs.Remove(hub);
        setup.OnlyOnHubs.Remove(hub);
        SettingsChanged();
        _ = HubPermissions.ReleaseUnusedAsync([hub], MainWindow.Engine.IsTurningOff);
    }

    /// <summary>Save, let the engine turn hubs off or on to match, and show the result.</summary>
    void SettingsChanged()
    {
        SettingsManager.SaveSettings();
        MainWindow.Engine.SettingsChanged();
        Rebuild();
    }

    void ShowProblem(string text)
    {
        ProblemNote.Text = text;
        ProblemNote.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
