using HubDisplaySwitch.Classes;
using HubDisplaySwitch.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;

namespace HubDisplaySwitch.Pages;

/// <summary>
/// "Unplug the hub, then plug it back in": polls USB devices and lists the ones that disappeared,
/// hubs first, so the user can pick the hub. Shown from the settings window (large enough for a ContentDialog).
/// </summary>
internal static class DetectHubDialog
{
    /// <summary>Ask the user to unplug the hub.</summary>
    /// <param name="root">Where to show the dialog.</param>
    /// <param name="hubsOnly">True to ignore single devices that disappear.</param>
    /// <returns>The hub or device chosen, with what was in it before it was unplugged; null when cancelled.</returns>
    public static async Task<UsbChoice?> ShowAsync(XamlRoot root, bool hubsOnly)
    {
        var info = new TextBlock { Text = UiText.Get("Unplug the USB hub now…"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        var list = new ListView { SelectionMode = ListViewSelectionMode.Single, MinHeight = 120, MaxHeight = 240 };
        var panel = new StackPanel { Width = 440 };
        panel.Children.Add(info);
        panel.Children.Add(list);

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = UiText.Get("Detect USB hub"),
            Content = panel,
            PrimaryButtonText = UiText.Get("Use this device"),
            CloseButtonText = UiText.Get("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };
        list.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = list.SelectedItem != null;

        // Hubs and their devices as last seen plugged in, and those that have disappeared since the dialog opened.
        var seen = new Dictionary<string, UsbChoice>(StringComparer.OrdinalIgnoreCase);
        var removed = new List<UsbChoice>();
        bool busy = false;

        var timer = dialog.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1);
        timer.Tick += async (_, _) =>
        {
            if (busy)
            {
                return;
            }

            busy = true;
            try
            {
                var now = (await Task.Run(() => Present(hubsOnly))).ToDictionary(c => c.DeviceId, StringComparer.OrdinalIgnoreCase);
                var gone = seen.Values
                    .Where(c => !now.ContainsKey(c.DeviceId) && removed.All(r => r.DeviceId != c.DeviceId))
                    .ToList();
                removed.AddRange(gone);

                foreach (var choice in now.Values)
                {
                    seen[choice.DeviceId] = choice;
                }

                if (gone.Count > 0)
                {
                    list.Items.Clear();
                    var ordered = removed.OrderByDescending(r => r.IsHub).ToList();   // otherwise as in the tree
                    foreach (var (choice, position) in ordered.Zip(UsbTree.Positions(ordered.Select(c => c.Depth).ToList())))
                    {
                        list.Items.Add(UsbChoiceItem.Create(choice, position));
                    }

                    list.SelectedIndex = 0;
                    info.Text = UiText.Format("Got it. These devices disappeared, with the hub selected. Plug it back in, then choose \"{{button}}\".",
                        ("button", UiText.Get("Use this device")));
                }
            }
            catch { /* Windows couldn't list the devices; try again next tick */ }
            finally { busy = false; }
        };
        timer.Start();

        var result = await dialog.ShowAsync();
        timer.Stop();
        return result == ContentDialogResult.Primary ? (list.SelectedItem as ListViewItem)?.Tag as UsbChoice : null;
    }

    static List<UsbChoice> Present(bool hubsOnly)
    {
        var tree = UsbTreeReader.Read();
        return hubsOnly ? UsbTree.Hubs(tree) : UsbTree.Hubs(tree).Concat(UsbTree.Devices(tree)).ToList();
    }
}
