using HubDisplaySwitch.Classes;
using HubDisplaySwitch.Models;
using HubDisplaySwitch.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;

namespace HubDisplaySwitch.Pages;

/// <summary>
/// "Which hubs?": the USB hubs plugged in now, each with the devices in it, since people know their keyboard but not
/// their hub. Hubs with nothing in them, and single devices where those can be chosen, are shown on request. Several can be ticked. Leads
/// on to <see cref="DetectHubDialog"/> for a hub that can't be told apart this way.
/// </summary>
internal sealed class HubPickerDialog
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(2);

    /// <summary>True from the click until the picker closes: only one dialog can be open, and reading the devices comes first.</summary>
    static bool _open;

    readonly bool _hubsOnly;
    readonly HashSet<string> _added;
    readonly ContentDialog _dialog;
    readonly TextBlock _nothing = EmptyState.Create(UiText.Get("No USB hubs found"));
    readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.Multiple, MaxHeight = 360 };
    readonly HyperlinkButton _more = new() { Padding = new Thickness(0, 4, 0, 4), Visibility = Visibility.Collapsed };

    List<UsbNode> _tree = [];
    IReadOnlyList<TreePosition> _positions = [];

    /// <summary>Hubs ticked and locked because the hub they are plugged into is ticked, and goes off with everything in it.</summary>
    readonly HashSet<string> _covered = new(StringComparer.OrdinalIgnoreCase);
    bool _updating;
    string _shown = "";
    List<string> _shownIds = [];
    bool _showAll;
    bool _reading;
    bool _detect;

    HubPickerDialog(XamlRoot root, bool hubsOnly, IEnumerable<string> added, UIElement? choice)
    {
        _hubsOnly = hubsOnly;
        _added = added.ToHashSet(StringComparer.OrdinalIgnoreCase);
        AutomationProperties.SetAutomationId(_list, "HubPickerList");
        AutomationProperties.SetName(_list, UiText.Get("USB hubs"));
        _nothing.Visibility = Visibility.Collapsed;

        var detect = new Button { Content = UiText.Get("Detect by unplugging…") };
        var panel = new StackPanel { Width = 440, Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = UiText.Get("Look for the devices you know and choose the hubs they're plugged into."), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(_nothing);
        panel.Children.Add(_list);
        panel.Children.Add(_more);
        panel.Children.Add(detect);
        if (choice != null)
        {
            panel.Children.Add(choice);
        }

        _dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = UiText.Get("Which hubs?"),
            Content = panel,
            PrimaryButtonText = UiText.Get("Add"),
            CloseButtonText = UiText.Get("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };

        _list.SelectionChanged += (_, _) => SelectionChanged();
        _more.Click += (_, _) =>
        {
            _showAll = true;
            Show();
        };
        detect.Click += (_, _) =>
        {
            _detect = true;
            _dialog.Hide();
        };
    }

    /// <summary>Let the user choose hubs, from the list or by unplugging one.</summary>
    /// <param name="root">Where to show the dialogs.</param>
    /// <param name="hubsOnly">True when a single device won't do, because the hub is to be turned off.</param>
    /// <param name="added">Device ids the setup already has.</param>
    /// <param name="choice">Shown under the list: what the caller also wants to know about the chosen hubs.</param>
    /// <returns>The new hubs and what is in them, not limited to their port; empty when cancelled.</returns>
    public static async Task<List<HubRef>> ShowAsync(XamlRoot root, bool hubsOnly, IEnumerable<string> added, UIElement? choice = null)
    {
        if (_open)
        {
            return [];
        }

        _open = true;
        try
        {
            var picker = new HubPickerDialog(root, hubsOnly, added, choice);
            return (await picker.ChooseAsync())
                .DistinctBy(c => c.DeviceId, StringComparer.OrdinalIgnoreCase)
                .Where(c => !picker._added.Contains(c.DeviceId))
                .Select(UsbChoiceItem.ToHubRef)
                .ToList();
        }
        finally
        {
            _open = false;
        }
    }

    async Task<List<UsbChoice>> ChooseAsync()
    {
        // Follows devices that come and go while the dialog is open.
        var timer = _dialog.DispatcherQueue.CreateTimer();
        timer.Interval = RefreshEvery;
        timer.Tick += (_, _) => _ = RefreshAsync();
        await RefreshAsync();
        timer.Start();

        var result = await _dialog.ShowAsync();
        timer.Stop();
        if (_detect)
        {
            var detected = await DetectHubDialog.ShowAsync(_dialog.XamlRoot, _hubsOnly);
            return detected == null ? [] : [.. Chosen(), detected];
        }

        return result == ContentDialogResult.Primary ? Chosen() : [];
    }

    IEnumerable<ListViewItem> Items => _list.Items.Cast<ListViewItem>();

    static UsbChoice ChoiceOf(ListViewItem item) => (UsbChoice)item.Tag;

    /// <summary>The ticked hubs, without those that come with another ticked one.</summary>
    List<UsbChoice> Chosen() => Items.Where(i => i.IsSelected).Select(ChoiceOf).Where(c => !_covered.Contains(c.DeviceId)).ToList();

    void SelectionChanged()
    {
        if (_updating)
        {
            return;
        }

        _updating = true;
        if (_hubsOnly)
        {
            LockCovered();
        }

        _updating = false;
        _dialog.IsPrimaryButtonEnabled = Chosen().Count > 0;
    }

    /// <summary>
    /// A hub that is turned off takes the hubs in it along, so ticking it ticks and locks those. Unticking it gives them
    /// back, unticked.
    /// </summary>
    void LockCovered()
    {
        var items = Items.ToList();
        for (int i = 0; i < items.Count; i++)
        {
            string id = ChoiceOf(items[i]).DeviceId;
            if (IsAdded(i))
            {
                continue;
            }

            int parent = UsbTree.Parent(_positions, i);
            bool covered = parent >= 0 && items[parent].IsSelected;
            if (covered == _covered.Contains(id))
            {
                continue;
            }

            _ = covered ? _covered.Add(id) : _covered.Remove(id);
            items[i].IsSelected = covered;
            items[i].IsEnabled = !covered;
        }
    }

    /// <summary>True for a hub the setup has already, and, when turning off, for the hubs in it.</summary>
    bool IsAdded(int index)
    {
        for (int i = index; i >= 0; i = _hubsOnly ? UsbTree.Parent(_positions, i) : -1)
        {
            if (_added.Contains(_shownIds[i]))
            {
                return true;
            }
        }

        return false;
    }

    async Task RefreshAsync()
    {
        if (_reading)
        {
            return;
        }

        _reading = true;
        try
        {
            _tree = await Task.Run(UsbTreeReader.Read);
            Show();
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Couldn't read the USB devices");
        }
        finally
        {
            _reading = false;
        }
    }

    /// <summary>Fill the list, unless it shows the same already, and keep the selection.</summary>
    void Show()
    {
        var hubs = UsbTree.Hubs(_tree);
        var empty = hubs.Where(h => h.IsEmpty).ToList();
        var devices = _hubsOnly ? [] : UsbTree.Devices(_tree);

        var choices = _showAll ? hubs.Concat(devices).ToList() : hubs.Except(empty).ToList();
        _nothing.Visibility = choices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _more.Visibility = !_showAll && empty.Count + devices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _more.Content = UiText.Get(_hubsOnly ? "Show hubs with nothing plugged in" : "Show single devices and hubs with nothing plugged in");

        string description = string.Join("\n", choices.Select(UsbChoiceItem.Describe));
        if (description == _shown)
        {
            return;
        }

        _shown = description;
        var ticked = Chosen().Select(c => c.DeviceId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _positions = UsbTree.Positions(choices.Select(c => c.Depth).ToList());
        _shownIds = choices.Select(c => c.DeviceId).ToList();

        _updating = true;
        _covered.Clear();
        _list.Items.Clear();
        for (int i = 0; i < choices.Count; i++)
        {
            var item = UsbChoiceItem.Create(choices[i], _positions[i], IsAdded(i));
            _list.Items.Add(item);
            item.IsSelected = item.IsEnabled && ticked.Contains(_shownIds[i]);
        }

        _updating = false;
        SelectionChanged();
    }
}
