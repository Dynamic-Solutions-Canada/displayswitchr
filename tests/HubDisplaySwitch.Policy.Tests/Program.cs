// Portable harness for SwitchEngine's switching policy (AGENTS.md "Behaviour"): which setup applies when
// the app starts and when hubs connect or disconnect, manual switches, pausing, and the parts of the
// switch sequence that decide what the user sees. It links the real engine, Setup model and hub
// matching, and drives them with the stand-ins in Fakes.cs on a virtual clock. Exits non-zero on the
// first failed check, after printing what the engine logged.
using HubDisplaySwitch.Classes.Settings;
using HubDisplaySwitch.Models;
using HubDisplaySwitch.Policy.Tests;
using HubDisplaySwitch.Services;
using HubDisplaySwitch.Services.HomeAssistant;
using HubDisplaySwitch.Services.HubControl;
using Microsoft.UI.Dispatching;
using WinUIAppKit.Shortcuts;

// Device ids. A PnP id is "USB\VID_xxxx&PID_xxxx\<port path>"; the first two parts identify the model.
const string CouchHub = @"USB\VID_1A40&PID_0101\6&1&0&2";
const string CouchHubOtherPort = @"USB\VID_1A40&PID_0101\7&9&0&4";
const string BedroomHub = @"USB\VID_2109&PID_0817\5&3&0&1";
const string Mouse = @"USB\VID_046D&PID_C52B\5&3&0&3";

var scenarios = new List<(string Name, Action Body)>
{
    // Keyboard shortcuts
    ("by default, setups get Ctrl+Alt+Shift+1 to 9 by position, plus next and previous", ShortcutDefaults),
    ("a recorded shortcut wins, and a default that repeats it is dropped", ShortcutRecordedWins),
    ("a removed shortcut, and setups past the ninth, get none", ShortcutRemovedAndPastNine),
    ("reordering setups moves their default shortcuts", ShortcutDefaultsFollowOrder),
    ("next and previous wrap around, and start at the ends with no setup shown", ShortcutStep),
    ("a recorder's value saves as null for the default and None when removed", ShortcutSavedForm),

    // Startup
    ("with no hub connected, the app starts on the default setup", StartsOnDefault),
    ("at startup, the setup higher in the list wins when several hubs are connected", StartupListOrderWins),
    ("nothing switches at startup when the setup is already in place", StartupAlreadyApplied),
    ("with switching on start off, the app starts without switching", StartupApplyOff),
    ("with no setup using a hub, the app starts without switching and shows the setup already in place", StartupWithoutHubSetups),
    ("a display that settles on its modes just after startup gets its full rate", StartupRechecksRefresh),

    // Hubs connecting and disconnecting
    ("connecting a hub switches to its setup", HubConnectSwitches),
    ("the most recently connected hub wins", NewestHubWins),
    ("unplugging the newest hub returns to the previous connected hub's setup", FallBackToPreviousHub),
    ("unplugging the last hub returns to the default setup", FallBackToDefault),
    ("a hub matches its model on any port", HubMatchesAnyPort),
    ("a hub set to its exact port matches only that port", HubMatchesExactPort),
    ("a default setup's hubs never trigger it", DefaultSetupHubsIgnored),
    ("a pick-only setup's hubs never trigger it, but picking it switches", PickOnlySetupHubsIgnored),
    ("making the active hub setup pick-only while its hub is connected doesn't switch", HubSetupMadePickOnlyWhileActive),
    ("a failed USB query changes nothing", UsbQueryFails),

    // Manual switches, pausing, editing
    ("a USB change that leaves the desired setup alone keeps a manual switch", ManualSwitchSticks),
    ("a manual switch lasts until the desired setup changes", ManualSwitchEndsOnChange),
    ("while paused, connecting a hub doesn't switch", PausedDoesNotSwitch),
    ("editing setups re-ranks hubs without switching", SettingsChangedDoesNotSwitch),

    // Switch sequence
    ("a sleeping TV is waited for, then switched to", WaitsForSleepingDisplay),
    ("a display that never appears ends in an error", DisplayNeverAppears),
    ("a setup with no displays ends in an error", NoDisplaysChosen),
    ("HDMI audio that appears after the display is still made the default", LateAudioIsSet),
    ("a TV that drops back to 60 Hz is corrected afterwards", RefreshRestoredInBackground),

    // Displays waking up after the switch
    ("a TV that offered only 60 Hz while off is set to 120 Hz when it's turned on", RefreshFixedWhenDisplayWakes),
    ("a refresh rate changed by hand stays until a display changes", ManualRefreshKept),
    ("an unrelated USB device doesn't re-check the displays", UnrelatedUsbDoesNotRecheck),
    ("a switch doesn't re-check its own display changes", SwitchDoesNotRecheckItself),
    ("while paused, a display waking up isn't re-checked", PausedDoesNotRecheck),
    ("a switch while the PC is locked still happens, and the log says it was locked", SwitchWhileLockedIsLogged),
    ("with the popup turned off, switching shows nothing", PopupOff),

    // Captured arrangements ("Use current layout")
    ("a captured arrangement puts each display where it was, rotation included", ArrangementApplied),
    ("an arrangement Windows refuses falls back to Windows' own", ArrangementRefusedFallsBack),
    ("a display missing from an arrangement is waited for, then the others come on as Windows arranges them", ArrangementMissingDisplay),
    ("at startup, a display in the wrong place or turned the wrong way means the setup isn't in place", ArrangementCheckedAtStartup),
    ("an arrangement is used only when every display has a place and the setup doesn't mirror", ArrangementApplicability),
    ("a new main display moves the arrangement so the main one is at the origin", ArrangementNewMain),

    // Hubs a setup turns off
    ("a setup's hub is turned off once its switch is done, not before", HubOffAfterSwitch),
    ("the hub comes back on as soon as a switch to another setup starts", HubOnAsNextSwitchStarts),
    ("a hub both setups turn off stays off between them", HubOffInBothSetups),
    ("a switch that fails turns no hub off", HubStaysOnAfterFailedSwitch),
    ("a hub kept for one setup is off for every other, also one added later", HubOnlyOnForOwner),
    ("a hub that two setups keep is on for both, and one a setup turns off itself is off", HubOnlyOnForTwo),
    ("a hub kept for one setup is on while no setup is in use", HubOnlyOnWithoutSetup),
    ("deleting the setup a hub is kept for turns the hub on", HubOnlyOnOwnerDeleted),
    ("after a failed switch, a hub that was off comes back on", HubOnAfterFailedSwitch),
    ("a hub that is forced off disappears and returns without causing a switch", HubForcedOff),
    ("a hub that doesn't return while being forced off counts as unplugged", HubGoneWhileForcedOff),
    ("picking another setup while a hub is forced off keeps that setup, and the hub ends up on", HubForcedOffThenSwitched),
    ("exiting while a hub is forced off still asks for it to be turned on", HubForcedOffThenExit),
    ("another hub connecting while one is forced off still switches", HubConnectsWhileForcingOff),
    ("a hub that breaks while being turned off doesn't stop automatic switching", HubBreaksWhileForcedOff),
    ("a device that returns with its hub isn't taken for one that was plugged in", HubDeviceReturns),
    ("a hub that carries the setup's device comes back on, even when it can't be seen", HubCarriesHiddenDevice),
    ("a hub that was given up on is turned off once permission is given", HubRetriedAfterPermission),
    ("the approval of many hubs fits on a command line", HubApprovalLength),
    ("a hub is left on when no other keyboard and mouse would remain", HubLeftOnWithoutOtherInputs),
    ("a hub the setup switches on, or that carries it, is never turned off", HubThatTriggersStaysOn),
    ("a hub that is off still counts as connected, so nothing switches", HubOffDoesNotSwitch),
    ("a hub unplugged and plugged back in stays on until the next switch", HubReplugStaysOn),
    ("after the PC wakes, a hub that came back on is turned off again", HubOffAgainAfterResume),
    ("at startup, a setup already in place turns its hub off", HubOffAtStartupInPlace),
    ("at startup, a hub left off by an earlier run comes back on", HubLeftOffIsRestored),
    ("a hub an earlier run left off, still wanted off, comes back on once removed from its setup", HubLeftOffThenRemoved),
    ("adding a hub to the setup in place turns it off, removing it turns it on", HubListEdited),
    ("deleting the setup in place turns its hub back on", HubOnWhenSetupDeleted),
    ("a hub that won't turn off is retried, then reported once", HubStuckIsReported),
    ("exiting turns every hub back on", HubOnAtExit),
    ("the approval script holds no text a USB device supplies, and only takes a SID", HubScriptIsSafe),

    // The hub picker's list
    ("each hub is listed with its own devices, one line each, and nested hubs after it", TreeListsDevicesByHub),
    ("a hub is empty only when nothing is in it at any depth, and it isn't off", TreeKnowsEmptyHubs),
    ("the tree lines run from each hub to the last one in it, and no further", TreeLinesConnect),
    ("a device's name is made safe to show, and dropped when it says nothing", TreeCleansNames),

    // Home Assistant's "Setup" select
    ("Home Assistant lists the setups in order, each mapped back to its setup", HomeAssistantOptionsInOrder),
    ("repeated and blank setup names get distinct options in Home Assistant", HomeAssistantOptionsDistinct),
    ("a pick from the list Home Assistant has not re-read yet still finds its setup", HomeAssistantEarlierOptions),
};

foreach (var (name, body) in scenarios)
{
    Fakes.Reset();
    try
    {
        body();
    }
    catch (Exception ex)
    {
        Console.WriteLine("FAIL: " + name);
        Console.WriteLine("  " + ex.Message);
        Console.WriteLine("  Engine log:");
        foreach (var line in NLog.Logger.Lines)
        {
            Console.WriteLine("    " + line);
        }

        return 1;
    }

    Console.WriteLine("PASS: " + name);
}

Console.WriteLine($"All {scenarios.Count} scenarios passed.");
return 0;

// ── Scenarios: hubs a setup turns off ─────────────────────────────────

// Desk turns off the couch's hub, every setup is pick-only, and the hub is plugged in, with Couch in use.
World OnCouchWithHubToTurnOff()
{
    UsbDevices.Present.Add(new UsbDevice(CouchHub, "Couch hub"));
    var world = new World();
    foreach (var setup in SettingsManager.Current.Setups)
    {
        setup.IsDefault = false;
        setup.ManualOnly = true;
    }

    world.Setup("Desk").TurnOffHubs.Add(new HubRef { DeviceId = CouchHub, Name = "Couch hub", ExactPort = true });
    world.Engine.Start();
    world.Engine.Apply(world.Setup("Couch"), SwitchReason.Manual);
    world.RunSequence();
    Check(HubSwitch.Calls.Count == 0, "a setup with no hubs to turn off leaves them alone");
    world.Popups.Clear();
    return world;
}

World OnDeskWithHubOff()
{
    var world = OnCouchWithHubToTurnOff();
    world.Engine.Apply(world.Setup("Desk"), SwitchReason.Manual);
    world.RunSequence();
    Check(IsOff(), "the scenario starts with the hub off");
    HubSwitch.Calls.Clear();
    world.Popups.Clear();
    return world;
}

static bool IsOff() => HubSwitch.State(CouchHub) == HubState.Off;

void HubOffAfterSwitch()
{
    var world = OnCouchWithHubToTurnOff();
    world.Engine.Apply(world.Setup("Desk"), SwitchReason.Manual);
    world.Queue.Advance(1000);
    Check(World.Screen("BenQ").Active && !IsOff(), "the screens switched and the hub is still on");
    world.RunSequence();
    Check(IsOff(), "the hub is off after the switch");
    Check(HubSwitch.Calls.Count == 1, "it was turned off once");
}

void HubOnAsNextSwitchStarts()
{
    var world = OnDeskWithHubOff();
    world.Engine.Apply(world.Setup("Couch"), SwitchReason.Manual);
    Check(!IsOff(), "the hub is on before the screens switch");
    world.RunSequence();
    Check(!IsOff(), "and stays on");
}

void HubOffInBothSetups()
{
    var world = OnDeskWithHubOff();
    world.Setup("Bedroom").TurnOffHubs.Add(new HubRef { DeviceId = CouchHub, Name = "Couch hub" });
    world.Engine.Apply(world.Setup("Bedroom"), SwitchReason.Manual);
    world.RunSequence();
    Check(IsOff() && HubSwitch.Calls.Count == 0, "the hub was never touched");
}

void HubStaysOnAfterFailedSwitch()
{
    var world = OnCouchWithHubToTurnOff();
    World.Screen("BenQ").Connected = false;
    world.Engine.Apply(world.Setup("Desk"), SwitchReason.Manual);
    world.RunSequence();
    Check(world.LastPopup.State == OsdState.Error, "the switch failed");
    world.Engine.SettingsChanged();
    Check(!IsOff(), "the hub is still on");
}

// Couch keeps its hub for itself and is in use; no setup turns a hub off.
World OnCouchKeepingItsHub()
{
    var world = OnCouchWithHubToTurnOff();
    world.Setup("Couch").OnlyOnHubs.AddRange(world.Setup("Desk").TurnOffHubs);
    world.Setup("Desk").TurnOffHubs.Clear();
    world.Engine.SettingsChanged();
    Check(!IsOff(), "the hub is on for its own setup");
    return world;
}

void HubOnlyOnForOwner()
{
    var world = OnCouchKeepingItsHub();
    world.Engine.Apply(world.Setup("Desk"), SwitchReason.Manual);
    world.RunSequence();
    Check(IsOff(), "the hub is off for Desk");
    Check(HubKeeper.KeptForOthers(world.Setup("Desk")).Single().Owner.Name == "Couch", "Desk's page can say why");

    var added = new Setup { Name = "Added", ManualOnly = true, Displays = world.Setup("Bedroom").Displays };
    SettingsManager.Current.Setups.Add(added);
    HubSwitch.Calls.Clear();
    world.Engine.Apply(added, SwitchReason.Manual);
    world.RunSequence();
    Check(IsOff() && HubSwitch.Calls.Count == 0, "and stays off for a setup added later");

    world.Engine.Apply(world.Setup("Couch"), SwitchReason.Manual);
    Check(!IsOff(), "it is on as soon as the switch to Couch starts");
}

void HubOnlyOnForTwo()
{
    var world = OnCouchKeepingItsHub();
    var hub = world.Setup("Couch").OnlyOnHubs[0];
    world.Setup("Bedroom").OnlyOnHubs.Add(hub);
    world.Engine.Apply(world.Setup("Bedroom"), SwitchReason.Manual);
    world.RunSequence();
    Check(!IsOff(), "the hub is on for the second setup that keeps it");
    world.Setup("Bedroom").OnlyOnHubs.Clear();
    world.Setup("Bedroom").TurnOffHubs.Add(hub);
    world.Engine.SettingsChanged();
    Check(IsOff(), "and off once that setup turns it off instead");
    Check(HubKeeper.KeptForOthers(world.Setup("Bedroom")).Count == 0, "which its page shows as its own choice only");
}

void HubOnlyOnWithoutSetup()
{
    UsbDevices.Present.Add(new UsbDevice(CouchHub, "Couch hub"));
    HubSwitch.TurnedOff.Add(CouchHub);
    var world = new World();
    foreach (var setup in SettingsManager.Current.Setups)
    {
        setup.IsDefault = false;
        setup.ManualOnly = true;
    }

    world.Setup("Couch").OnlyOnHubs.Add(new HubRef { DeviceId = CouchHub, Name = "Couch hub" });
    world.Engine.Start();
    world.RunSequence();
    Check(world.Engine.Active == null, "no setup matches the screens");
    Check(!IsOff(), "the hub is on");
}

void HubOnlyOnOwnerDeleted()
{
    var world = OnCouchKeepingItsHub();
    world.Engine.Apply(world.Setup("Desk"), SwitchReason.Manual);
    world.RunSequence();
    SettingsManager.Current.Setups.Remove(world.Setup("Couch"));
    world.Engine.SettingsChanged();
    Check(!IsOff(), "the hub is on");
}

void HubOnAfterFailedSwitch()
{
    var world = OnDeskWithHubOff();
    world.Setup("Bedroom").TurnOffHubs.Add(new HubRef { DeviceId = CouchHub, Name = "Couch hub" });
    World.Screen("Projector").Connected = false;
    world.Engine.Apply(world.Setup("Bedroom"), SwitchReason.Manual);
    world.RunSequence();
    Check(world.LastPopup.State == OsdState.Error, "the switch failed");
    Check(!IsOff(), "the hub is on, though both setups turn it off");
}

// Couch switches automatically on its hub and keeps it for itself. Desk is picked, and the hub is slow to turn off.
World OnDeskTurningOffCouchHub()
{
    UsbDevices.Present.Add(new UsbDevice(CouchHub, "Couch hub"));
    var world = new World();
    world.Setup("Couch").Hubs = [new HubRef { DeviceId = CouchHub, Name = "Couch hub" }];
    world.Setup("Couch").OnlyOnHubs.Add(new HubRef { DeviceId = CouchHub, Name = "Couch hub" });
    world.Engine.Start();
    world.RunSequence();
    HubSwitch.Stuck = true;
    world.Engine.Apply(world.Setup("Desk"), SwitchReason.Manual);
    for (int i = 0; i < 200 && HubSwitch.Calls.Count == 0; i++)
    {
        world.Queue.Advance(100);
    }

    Check(HubSwitch.Calls.Count == 1, "the hub is being turned off");
    UsbDevices.Unplug(CouchHub);
    world.Queue.Advance(1000);
    return world;
}

void HubForcedOff()
{
    var world = OnDeskTurningOffCouchHub();
    Check(world.Engine.IsHubConnected(world.Setup("Couch")), "it still counts as connected while it is gone");
    UsbDevices.Plug(CouchHub, "Couch hub");
    HubSwitch.TurnedOff.Add(CouchHub);
    world.RunSequence();
    Check(IsOff(), "it stays off when it returns");
    Check(world.Engine.Active?.Name == "Desk", "and nothing switches to Couch");
    Check(HubSwitch.Calls.Count == 1, "one try was enough");
}

void HubGoneWhileForcedOff()
{
    var world = OnDeskTurningOffCouchHub();
    world.Queue.Advance(30_000);
    Check(!world.Engine.IsHubConnected(world.Setup("Couch")), "the hub counts as disconnected");
    HubSwitch.Stuck = false;
    UsbDevices.Plug(CouchHub, "Couch hub");
    world.RunSequence();
    Check(world.Engine.Active?.Name == "Couch" && !IsOff(), "plugging it in switches to Couch");
}

void HubForcedOffThenSwitched()
{
    var world = OnDeskTurningOffCouchHub();
    world.Engine.Apply(world.Setup("Bedroom"), SwitchReason.Manual);
    world.Setup("Couch").OnlyOnHubs.Clear();
    world.Engine.SettingsChanged();
    world.Queue.Advance(3000);
    Check(world.Engine.IsTurningOff(CouchHub), "its permission is kept until it can no longer go off");
    HubSwitch.Stuck = false;
    UsbDevices.Plug(CouchHub, "Couch hub");
    HubSwitch.TurnedOff.Add(CouchHub);
    world.RunSequence();
    Check(world.Engine.Active?.Name == "Bedroom", "the setup that was picked stays");
    Check(!IsOff(), "the hub is on");
    Check(!world.Engine.IsTurningOff(CouchHub), "and stays on");
}

void HubForcedOffThenExit()
{
    var world = OnDeskTurningOffCouchHub();
    world.Engine.Dispose();
    Check(HubSwitch.Calls[^1] == "on:" + CouchHub, "the task that turns it on was started");
}

void HubConnectsWhileForcingOff()
{
    var world = OnDeskTurningOffCouchHub();
    UsbDevices.Plug(BedroomHub, "Bedroom hub");
    world.Queue.Advance(1000);
    Check(world.Engine.Active?.Name == "Bedroom", "Bedroom is switched to at once");
}

void HubBreaksWhileForcedOff()
{
    var world = OnDeskTurningOffCouchHub();
    HubSwitch.Broken.Add(CouchHub);
    UsbDevices.Plug(CouchHub, "Couch hub");
    world.RunSequence();
    Check(!world.Engine.IsTurningOff(CouchHub), "the hub is left alone");
    world.Plug(BedroomHub);
    Check(world.Engine.Active?.Name == "Bedroom", "Bedroom's hub still switches");
}

// Couch switches on a mouse in the couch hub; Desk, in use, has turned that hub off.
World OnDeskWithMouseHidden()
{
    UsbDevices.Present.Add(new UsbDevice(CouchHub, "Couch hub"));
    UsbDevices.Present.Add(new UsbDevice(Mouse, "Mouse"));
    HubSwitch.PluggedInto[Mouse] = CouchHub;
    var world = new World();
    world.Setup("Couch").Hubs = [new HubRef { DeviceId = Mouse, Name = "Mouse" }];
    world.Setup("Desk").TurnOffHubs.Add(new HubRef { DeviceId = CouchHub, Name = "Couch hub" });
    world.Engine.Start();
    world.RunSequence();
    world.Engine.Apply(world.Setup("Desk"), SwitchReason.Manual);
    world.RunSequence();
    Check(IsOff() && UsbDevices.List().All(d => d.DeviceId != Mouse), "the hub is off, and the mouse can't be seen");
    return world;
}

void HubDeviceReturns()
{
    var world = OnDeskWithMouseHidden();
    world.Plug(BedroomHub);
    Check(!IsOff() && world.Engine.Active?.Name == "Bedroom", "Bedroom is in use and the hub is on");
    world.Plug(CouchHubOtherPort);
    Check(world.Engine.Active?.Name == "Bedroom", "the mouse coming back doesn't switch to Couch");

    world.Unplug(Mouse);
    world.Plug(Mouse);
    Check(world.Engine.Active?.Name == "Couch", "plugging it in later does");
}

void HubCarriesHiddenDevice()
{
    var world = OnDeskWithMouseHidden();
    world.Setup("Couch").TurnOffHubs.Add(new HubRef { DeviceId = CouchHub, Name = "Couch hub" });
    world.Engine.Apply(world.Setup("Couch"), SwitchReason.Manual);
    world.RunSequence();
    Check(!IsOff() && world.Engine.Active?.Name == "Couch", "Couch needs the mouse on it, so the hub is on");
}

void HubRetriedAfterPermission()
{
    var world = OnCouchWithHubToTurnOff();
    HubSwitch.Stuck = true;
    world.Engine.Apply(world.Setup("Desk"), SwitchReason.Manual);
    world.RunSequence();
    HubSwitch.Stuck = false;
    world.Engine.RetryHubs();
    world.Queue.Advance(2000);
    Check(IsOff(), "the hub is off without another switch");
}

void HubApprovalLength()
{
    var hubs = Enumerable.Range(1, 8).Select(i => new HubRef { DeviceId = $@"{CouchHub}&{i}", Name = new string('x', 60) });
    int length = HubTaskScripts.ApprovalArguments(hubs, "S-1-5-21-1234567890-1234567890-1234567890-1001").Length;
    Check(length < 32_000, $"8 hubs make {length} characters; Windows allows 32,767");
}

void HubLeftOnWithoutOtherInputs()
{
    var world = OnCouchWithHubToTurnOff();
    HubSwitch.OtherInputs = false;
    world.Engine.Apply(world.Setup("Desk"), SwitchReason.Manual);
    world.RunSequence();
    Check(!IsOff() && HubSwitch.Calls.Count == 0, "the hub was left alone");
    Check(world.Popups.Count(p => p.Title == "Couch hub was left on") == 1, "the popup says so once");
}

void HubThatTriggersStaysOn()
{
    var world = OnCouchWithHubToTurnOff();
    var desk = world.Setup("Desk");
    desk.ManualOnly = false;
    desk.Hubs.Add(new HubRef { DeviceId = CouchHub, Name = "Couch hub" });
    world.Engine.Apply(desk, SwitchReason.Manual);
    world.RunSequence();
    Check(!IsOff(), "a hub the setup switches on stays on");

    desk.Hubs[0] = new HubRef { DeviceId = Mouse, Name = "Mouse" };
    HubSwitch.PluggedInto[Mouse] = CouchHub;
    world.Plug(Mouse);
    Check(!IsOff(), "so does a hub that carries the device the setup switches on");
}

void HubOffDoesNotSwitch()
{
    UsbDevices.Present.Add(new UsbDevice(CouchHub, "Couch hub"));
    var world = new World();
    var desk = world.Setup("Desk");
    desk.TurnOffHubs.Add(new HubRef { DeviceId = CouchHub, Name = "Couch hub" });
    world.Engine.Start();
    world.RunSequence();
    Check(world.Engine.Active?.Name == "Couch", "the plugged-in hub's setup starts");
    world.Engine.Apply(desk, SwitchReason.Manual);
    world.RunSequence();
    Check(IsOff(), "the hub is off");
    world.Plug(Mouse);
    Check(world.Engine.Active?.Name == "Desk" && IsOff(), "another USB device changes neither the setup nor the hub");
}

void HubReplugStaysOn()
{
    var world = OnDeskWithHubOff();
    world.Unplug(CouchHub);
    world.Plug(CouchHub);
    Check(!IsOff(), "the hub stays on after it was plugged back in");
    world.Engine.SettingsChanged();
    Check(!IsOff(), "editing setups doesn't turn it off");
    world.Engine.Apply(world.Setup("Desk"), SwitchReason.Manual);
    world.Queue.Advance(1000);
    Check(!IsOff(), "the next switch leaves it on until it has succeeded");
    world.RunSequence();
    Check(IsOff(), "then turns it off");
}

void HubOffAgainAfterResume()
{
    var world = OnDeskWithHubOff();
    world.Engine.Resumed();
    UsbDevices.Unplug(CouchHub);
    world.Queue.Advance(2000);
    UsbDevices.Plug(CouchHub);
    world.Queue.Advance(5000);
    Check(IsOff(), "the hub is off again");
}

void HubOffAtStartupInPlace()
{
    UsbDevices.Present.Add(new UsbDevice(CouchHub, "Couch hub"));
    var world = new World();
    world.Setup("Couch").ManualOnly = true;
    world.Setup("Desk").TurnOffHubs.Add(new HubRef { DeviceId = CouchHub, Name = "Couch hub" });
    World.Screen("BenQ").Active = true;
    World.Screen("BenQ").Hz = 144;
    AudioDevices.Defaults[AudioFlow.Output] = "speakers";
    world.Engine.Start();
    world.RunSequence();
    Check(DisplayConfig.Calls.Count == 0, "nothing switched");
    Check(IsOff(), "the hub is off");
}

void HubLeftOffIsRestored()
{
    UsbDevices.Present.Add(new UsbDevice(CouchHub, "Couch hub"));
    HubSwitch.TurnedOff.Add(CouchHub);
    var world = new World();
    SettingsManager.Current.ApplyOnStart = false;
    world.Setup("Desk").TurnOffHubs.Add(new HubRef { DeviceId = CouchHub, Name = "Couch hub" });
    world.Engine.Start();
    world.RunSequence();
    Check(!IsOff(), "the hub is on");
}

void HubLeftOffThenRemoved()
{
    UsbDevices.Present.Add(new UsbDevice(CouchHub, "Couch hub"));
    HubSwitch.TurnedOff.Add(CouchHub);
    var world = new World();
    world.Setup("Couch").ManualOnly = true;
    world.Setup("Desk").TurnOffHubs.Add(new HubRef { DeviceId = CouchHub, Name = "Couch hub" });
    World.Screen("BenQ").Active = true;
    World.Screen("BenQ").Hz = 144;
    AudioDevices.Defaults[AudioFlow.Output] = "speakers";
    world.Engine.Start();
    world.RunSequence();
    Check(IsOff() && HubSwitch.Calls.Count == 0, "the hub was already off, so nothing was done");
    world.Setup("Desk").TurnOffHubs.Clear();
    world.Engine.SettingsChanged();
    Check(!IsOff(), "removing the hub turned it on");
}

void HubListEdited()
{
    var world = OnDeskWithHubOff();
    var hubs = world.Setup("Desk").TurnOffHubs;
    var hub = hubs[0];
    hubs.Clear();
    world.Engine.SettingsChanged();
    Check(!IsOff(), "removing the hub turned it on");
    hubs.Add(hub);
    world.Engine.SettingsChanged();
    Check(IsOff(), "adding it turned it off");
}

void HubOnWhenSetupDeleted()
{
    var world = OnDeskWithHubOff();
    SettingsManager.Current.Setups.Remove(world.Setup("Desk"));
    world.Engine.SettingsChanged();
    Check(!IsOff(), "the hub is on");
}

void HubStuckIsReported()
{
    var world = OnCouchWithHubToTurnOff();
    HubSwitch.Stuck = true;
    world.Engine.Apply(world.Setup("Desk"), SwitchReason.Manual);
    world.RunSequence();
    world.Engine.SettingsChanged();
    world.RunSequence();
    Check(HubSwitch.Calls.Count == 3, "three tries");
    Check(world.Popups.Count(p => p.Title == "Couldn't turn off Couch hub") == 1, "reported once");
}

void HubOnAtExit()
{
    var world = OnDeskWithHubOff();
    world.Engine.Dispose();
    Check(!IsOff(), "the hub is on");
}

void HubScriptIsSafe()
{
    const string Sid = "S-1-5-21-1-2-3-1001";
    const string BadId = @"USB\VID_1A40&PID_0101\x';calc;'";
    string script = HubTaskScripts.ApprovalScript([new HubRef { DeviceId = BadId, Name = "Hub ’;calc;‘ $(calc)" }, new HubRef { DeviceId = CouchHub, Name = "Couch hub" }], Sid);
    Check(!script.Contains("calc"), "neither the name nor the id appears as text");
    Check(new[] { BadId, CouchHub }.All(id => new[] { true, false }.All(off => script.Contains(HubTaskScripts.TaskPath(id, Sid, off).Split('\\')[^1]))), "one approval creates both tasks for every hub");
    Check(script.Contains($"(A;;GRGXSD;;;{Sid})"), "the user may read, run and delete, not change");

    bool refused = false;
    try
    {
        HubTaskScripts.ApprovalScript([new HubRef { DeviceId = CouchHub, Name = "Hub" }], "S-1');calc");
    }
    catch (ArgumentException)
    {
        refused = true;
    }

    Check(refused, "a SID with anything else in it is refused");

    var paths = new[]
    {
        HubTaskScripts.TaskPath(CouchHub, Sid, off: true),
        HubTaskScripts.TaskPath(CouchHub, Sid, off: false),
        HubTaskScripts.TaskPath(CouchHubOtherPort, Sid, off: true),
        HubTaskScripts.TaskPath(CouchHub, Sid + "2", off: true),
    };
    Check(paths.Distinct().Count() == 4, "each action, port and user has its own task");
    Check(paths[0] == HubTaskScripts.TaskPath(CouchHub.ToLowerInvariant(), Sid, off: true), "the id's case doesn't matter");
}

// ── Scenarios: the hub picker's list ──────────────────────────────────

static UsbNode Hub(string id, params UsbNode[] children) => new(id, "Generic USB Hub", "") { IsHub = true, Children = children };
static UsbNode Device(string id, string reported, UsbKinds kinds = UsbKinds.None) => new(id, "USB Composite Device", reported) { Kinds = kinds };

void TreeListsDevicesByHub()
{
    var tree = new[]
    {
        Device("speakers", "Speakers", UsbKinds.Sound),
        Hub("monitor", Device("cam", "Webcam", UsbKinds.Camera), Hub("inner", Device("receiver", "Receiver", UsbKinds.Keyboard | UsbKinds.Mouse))),
        Hub("couch", Device(@"USB\VID_0000&PID_0002\5", ""), Device("headset", "Headset", UsbKinds.Sound)),
    };
    var hubs = UsbTree.Hubs(tree);
    Check(string.Join(",", hubs.Select(h => $"{h.DeviceId}{h.Depth}")) == "monitor0,inner1,couch0", "a nested hub follows the one it is in");
    Check(hubs[0].Devices.Single().Name == "Webcam", "a hub shows only its own devices");
    Check(string.Join(",", hubs[0].AllDevices.Select(d => d.Name)) == "Webcam,Receiver", "but knows all that go off with it");
    Check(hubs[2].Devices.Single().Name == "Headset", "a device Windows couldn't identify is left out");
    Check(string.Join(",", UsbTree.Devices(tree).Select(d => d.DeviceId)) == "speakers,cam,receiver,headset", "single devices are found at any depth");
}

void TreeKnowsEmptyHubs()
{
    var hubs = UsbTree.Hubs([Hub("outer", Hub("empty"), Hub("full", Device("d", "Mouse"))), Hub("off") with { IsOff = true }]);
    Check(string.Join(",", hubs.Where(h => h.IsEmpty).Select(h => h.DeviceId)) == "empty", "only the hub with nothing in it is empty");
    Check(!UsbTree.Hubs([Hub("outer", Hub("off") with { IsOff = true })])[0].IsEmpty, "a hub that holds one that is off isn't empty");
}

void TreeLinesConnect()
{
    // Two hubs in the first, the first of them holding one more; then a hub on its own.
    static string Draw(params int[] depths) => string.Join(" ", UsbTree.Positions(depths)
        .Select(p => $"{p.Depth}{(p.HasChildren ? "v" : "")}{string.Concat(p.Continues.Select(c => c ? "|" : "."))}"));
    Check(Draw(0, 1, 2, 1, 0) == "0v 1v| 2|. 1. 0", "lines pass items that have later siblings and end at the last one");
    Check(Draw(2, 3, 0) == "0v 1. 0", "items whose parents aren't listed move up");

    var positions = UsbTree.Positions([0, 1, 2, 1, 0]);
    Check(string.Join(" ", Enumerable.Range(0, 5).Select(i => UsbTree.Parent(positions, i))) == "-1 0 1 0 -1", "each item knows which one it is under");
}

void TreeCleansNames()
{
    static HubDevice Shown(string reported, UsbKinds kinds) => UsbTree.Devices([Device("d", reported, kinds)])[0].Devices[0];
    Check(Shown(" Keychron\tLink-KM\u202E\0 ", UsbKinds.None).Name == "Keychron Link-KM", "spaces are tidied and control and direction characters dropped");
    Check(Shown(new string('x', 200), UsbKinds.None).Name.Length == 60, "a long name is cut");
    Check(Shown("USB Device", UsbKinds.Mouse).Name == "", "a meaningless name gives way to what the device does");
    Check(Shown("0001", UsbKinds.None).Name == "USB Composite Device", "with nothing else known, Windows' name is used");
}

// ── Scenarios: captured arrangements ───────────────────────────────────

// The Couch setup as captured: the TV as main, landscape, and the desk monitor to its right in portrait.
static void CaptureCouch(World world)
{
    var couch = world.Setup("Couch");
    couch.Displays = new List<DisplayRef>
    {
        new() { Id = "tv", Name = "LG TV", Placement = new DisplayPlacement { X = 0, Y = 0, Width = 3840, Height = 2160 } },
        new() { Id = "desk", Name = "BenQ", Placement = new DisplayPlacement { X = 3840, Y = 0, Width = 3840, Height = 2160, Rotation = 90 } },
    };
    couch.MainDisplayId = "tv";
}

void ArrangementApplied()
{
    var world = World.StartedOnDesk();
    CaptureCouch(world);
    DisplayConfig.Calls.Clear();
    world.Plug(CouchHub);

    Check(DisplayConfig.Calls.SequenceEqual(new[] { "arrangement:LG TV+BenQ" }), "the arrangement was applied, with no separate main-display step: " + string.Join(", ", DisplayConfig.Calls));
    Check(World.Screen("BenQ").Placement is { X: 3840, Rotation: 90 }, "the desk monitor is to the right, in portrait");
    Check(DisplayConfig.PrimaryId == "tv", "the TV is the main display");
    Check(World.Screen("LG TV").Hz == 120, "the TV still gets its highest rate");
    Check(world.LastPopup.State == OsdState.Done, "the switch finished");
}

void ArrangementRefusedFallsBack()
{
    var world = World.StartedOnDesk();
    CaptureCouch(world);
    DisplayConfig.RefuseArrangement = true;
    DisplayConfig.Calls.Clear();
    world.Plug(CouchHub);

    Check(DisplayConfig.Calls.SequenceEqual(new[] { "arrangement refused", "layout:LG TV+BenQ", "primary:LG TV" }), "Windows arranged the displays instead: " + string.Join(", ", DisplayConfig.Calls));
    Check(World.Screen("LG TV").Active && World.Screen("BenQ").Active, "both displays are on");
    Check(world.LastPopup.State == OsdState.Done, "the switch finished without an error");
}

void ArrangementMissingDisplay()
{
    var world = World.StartedOnDesk();
    CaptureCouch(world);
    World.Screen("LG TV").Connected = false;
    DisplayConfig.Calls.Clear();
    world.Plug(CouchHub, settle: false);
    world.Queue.Advance(6_000);
    Check(world.LastPopup.Title == "Waiting for LG TV…", "the popup says it's waiting for the TV");

    world.RunSequence();
    Check(DisplayConfig.Calls.Contains("layout:BenQ"), "after the wait, the desk monitor came on as Windows arranges it: " + string.Join(", ", DisplayConfig.Calls));
    Check(!DisplayConfig.Calls.Any(c => c.StartsWith("arrangement:")), "no arrangement with a gap in it was applied");
}

void ArrangementCheckedAtStartup()
{
    // Desk captured with the monitor in portrait; it is on and main, at its rate, but Windows shows it landscape.
    var world = new World();
    var desk = World.Screen("BenQ");
    world.Setup("Desk").Displays[0].Placement = new DisplayPlacement { Width = 3840, Height = 2160, Rotation = 90 };
    desk.Active = true;
    desk.Hz = 144;
    desk.Placement = new DisplayPlacement { Width = 3840, Height = 2160 };
    DisplayConfig.PrimaryId = desk.Id;
    AudioDevices.Defaults[AudioFlow.Output] = "speakers";

    world.Engine.Start();
    world.RunSequence();
    Check(DisplayConfig.Calls.SequenceEqual(new[] { "arrangement:BenQ" }), "the setup was applied to turn the monitor: " + string.Join(", ", DisplayConfig.Calls));
    Check(desk.Placement is { Rotation: 90 }, "the monitor is in portrait");

    // Started again with everything in place, nothing changes.
    var again = new World();
    again.Setup("Desk").Displays[0].Placement = new DisplayPlacement { Width = 3840, Height = 2160, Rotation = 90 };
    DisplayConfig.Screens.Clear();
    DisplayConfig.Screens.Add(desk);
    DisplayConfig.Calls.Clear();
    again.Engine.Start();
    again.RunSequence();
    Check(DisplayConfig.Calls.Count == 0, "a setup already in place was left alone: " + string.Join(", ", DisplayConfig.Calls));
}

void ArrangementApplicability()
{
    var world = new World();
    CaptureCouch(world);
    var couch = world.Setup("Couch");
    Check(couch.HasArrangement, "every display has a place");

    couch.Mirror = true;
    Check(!couch.HasArrangement, "a mirrored setup leaves the arrangement to Windows");
    couch.Mirror = false;

    couch.Displays.Add(new DisplayRef { Id = "proj", Name = "Projector" });
    Check(!couch.HasArrangement, "a display added by hand, with no place, leaves the arrangement to Windows");

    couch.ForgetArrangement();
    Check(couch.Displays.All(d => d.Placement == null), "forgetting the arrangement clears every place");
    Check(!world.Setup("Bedroom").HasArrangement, "a setup never captured has no arrangement");
}

void ArrangementNewMain()
{
    var world = new World();
    CaptureCouch(world);
    var couch = world.Setup("Couch");
    var desk = couch.Displays.Single(d => d.Id == "desk");
    couch.SetMain(desk);

    Check(couch.MainDisplayId == "desk", "the desk monitor is the main display");
    Check(desk.Placement is { X: 0, Y: 0 }, "it sits at the origin");
    Check(couch.Displays.Single(d => d.Id == "tv").Placement is { X: -3840, Y: 0 }, "the TV kept its place to the left");
}

// ── Scenarios: Home Assistant's "Setup" select ──────────────────────────

void HomeAssistantOptionsInOrder()
{
    var desk = new Setup { Name = "Desk" };
    var tv = new Setup { Name = " TV " };
    var options = SetupOptions.From([desk, tv]);

    Check(options.Options.SequenceEqual(["Desk", "TV"]), "the options are the names, trimmed, in list order");
    Check(options.SetupIdFor("TV") == tv.Id, "an option maps back to its setup");
    Check(options.OptionFor(desk.Id) == "Desk", "a setup maps to its option");
    Check(options.SetupIdFor("Bedroom") == null, "an option that is no longer listed maps to nothing");
    Check(options.OptionFor(null) == null && options.OptionFor("gone") == null, "no active setup, or one not listed, has no option");
}

void HomeAssistantOptionsDistinct()
{
    var first = new Setup { Name = "TV" };
    var second = new Setup { Name = "TV" };
    var third = new Setup { Name = "TV" };
    var blank = new Setup { Name = "  " };
    var options = SetupOptions.From([first, second, third, blank]);

    Check(options.Options.SequenceEqual(["TV", "TV (2)", "TV (3)", "Setup"]), "repeats are numbered and a blank name shows as Setup: " + string.Join(", ", options.Options));
    Check(options.SetupIdFor("TV (2)") == second.Id && options.SetupIdFor("TV (3)") == third.Id, "each numbered option maps to its own setup");
}

void HomeAssistantEarlierOptions()
{
    var desk = new Setup { Name = "Desk" };
    var tv = new Setup { Name = "TV" };
    var listed = SetupOptions.From([desk, tv]);

    // TV renamed to Couch, typed a letter at a time; Home Assistant still shows the list from before the edit.
    tv.Name = "C";
    var typing = SetupOptions.From([desk, tv]).Remembering(listed);
    tv.Name = "Couch";
    var renamed = SetupOptions.From([desk, tv]).Remembering(typing);
    Check(renamed.Options.SequenceEqual(["Desk", "Couch"]), "the options are today's names");
    Check(renamed.SetupIdFor("TV") == tv.Id, "the old name still finds the renamed setup");
    Check(renamed.OptionFor(tv.Id) == "Couch", "the setup shows under its new name");

    // A new setup takes the old name: today's options win over remembered ones.
    var newTv = new Setup { Name = "TV" };
    var reused = SetupOptions.From([desk, tv, newTv]).Remembering(renamed);
    Check(reused.SetupIdFor("TV") == newTv.Id, "a name in use today means today's setup");

    // A setup deleted and re-added under the same name maps to the new one.
    var readded = new Setup { Name = "TV" };
    Check(SetupOptions.From([desk, readded]).Remembering(listed).SetupIdFor("TV") == readded.Id, "a re-added setup takes over its name");
}

// ── Scenarios: startup ──────────────────────────────────────────────────

// ── Scenarios: keyboard shortcuts ───────────────────────────────────

static List<Setup> NamedSetups(int count) =>
    Enumerable.Range(1, count).Select(i => new Setup { Id = "s" + i, Name = "Setup " + i }).ToList();

static Shortcut Cas(char key) => new(Shortcut.Control | Shortcut.Alt | Shortcut.Shift, key);

void ShortcutDefaults()
{
    var setups = NamedSetups(3);
    var map = SetupShortcuts.Effective(setups, null, null);
    Check(map["setup:s1"] == Cas('1') && map["setup:s3"] == Cas('3'), "setups 1 and 3 get Ctrl+Alt+Shift+1 and 3");
    Check(map[SetupShortcuts.Next] == SetupShortcuts.DefaultNext && map[SetupShortcuts.Previous] == SetupShortcuts.DefaultPrevious, "next and previous get ] and [");
    Check(map.Count == 5, "nothing else is registered");
}

void ShortcutRecordedWins()
{
    var setups = NamedSetups(2);
    setups[0].Shortcut = Cas('2');   // the first setup takes the second's default
    var map = SetupShortcuts.Effective(setups, null, null);
    Check(map["setup:s1"] == Cas('2'), "the recorded shortcut is registered");
    Check(!map.ContainsKey("setup:s2"), "the second setup's default, now taken, is dropped instead of registered twice");
}

void ShortcutRemovedAndPastNine()
{
    var setups = NamedSetups(11);
    setups[0].Shortcut = SetupShortcuts.None;
    var map = SetupShortcuts.Effective(setups, SetupShortcuts.None, null);
    Check(!map.ContainsKey("setup:s1") && !map.ContainsKey(SetupShortcuts.Next), "removed shortcuts aren't registered");
    Check(map.ContainsKey("setup:s9") && !map.ContainsKey("setup:s10"), "the ninth setup has a default and the tenth none");
    setups[10].Shortcut = Cas('Z');
    Check(SetupShortcuts.Effective(setups, null, null)["setup:s11"] == Cas('Z'), "a setup past the ninth can have its own");
}

void ShortcutDefaultsFollowOrder()
{
    var setups = NamedSetups(2);
    (setups[0], setups[1]) = (setups[1], setups[0]);
    var map = SetupShortcuts.Effective(setups, null, null);
    Check(map["setup:s2"] == Cas('1') && map["setup:s1"] == Cas('2'), "after a swap, each default follows the new position");
}

void ShortcutStep()
{
    var setups = NamedSetups(3);
    Check(SetupShortcuts.Step(setups, setups[2], +1) == setups[0], "next after the last is the first");
    Check(SetupShortcuts.Step(setups, setups[0], -1) == setups[2], "previous before the first is the last");
    Check(SetupShortcuts.Step(setups, null, +1) == setups[0] && SetupShortcuts.Step(setups, null, -1) == setups[2], "with nothing shown, next starts at the first and previous at the last");
    Check(SetupShortcuts.Step([], null, +1) == null, "no setups, no target");
}

void ShortcutSavedForm()
{
    var fallback = Cas('1');
    Check(SetupShortcuts.Saved(fallback, fallback) == null, "the default saves as null, so it keeps following the position");
    Check(SetupShortcuts.Saved(null, fallback) == SetupShortcuts.None, "removed saves as None");
    Check(SetupShortcuts.Saved(null, null) == null, "nothing past the ninth stays null");
    Check(SetupShortcuts.Shown(null, fallback) == fallback && SetupShortcuts.Shown(SetupShortcuts.None, fallback) == null, "null shows the default and None shows nothing");
}

void StartsOnDefault()
{
    var world = new World();
    world.Engine.Start();
    world.RunSequence();

    Check(world.Engine.Active?.Name == "Desk", "the default setup is active");
    Check(world.FirstPopupReason == "App started", "the popup says the app started");
    Check(DisplayConfig.Calls.SequenceEqual(new[] { "layout:BenQ" }), "only the desk monitor was turned on");
    Check(World.Screen("BenQ").Hz == 144, "the desk monitor runs at its highest rate");
    Check(AudioDevices.Defaults[AudioFlow.Output] == "speakers", "the speakers are the default playback device");
    Check(world.LastPopup.State == OsdState.Done, "the last popup says it's done");
}

void StartupListOrderWins()
{
    UsbDevices.Present.Add(new UsbDevice(BedroomHub, "Bedroom hub"));
    UsbDevices.Present.Add(new UsbDevice(CouchHub, "Couch hub"));
    var world = new World();
    world.Engine.Start();
    world.RunSequence();

    Check(world.Engine.Active?.Name == "Couch", "Couch, listed above Bedroom, wins at startup");
    Check(world.Engine.IsHubConnected(world.Setup("Bedroom")), "Bedroom's hub is still seen as connected");
}

void StartupAlreadyApplied()
{
    var world = new World();
    var desk = World.Screen("BenQ");
    desk.Active = true;
    desk.Hz = 144;
    DisplayConfig.PrimaryId = desk.Id;
    AudioDevices.Defaults[AudioFlow.Output] = "speakers";

    world.Engine.Start();
    world.RunSequence();

    Check(world.Engine.Active?.Name == "Desk", "Desk is recorded as the active setup");
    Check(DisplayConfig.Calls.Count == 0, "the layout was left alone");
    Check(world.Popups.Count == 0, "no popup was shown");
}

void StartupWithoutHubSetups()
{
    // The screens are already showing the TV layout (left there by the last session), and nothing uses a hub.
    var world = new World();
    foreach (var setup in SettingsManager.Current.Setups.Where(x => !x.IsDefault))
    {
        setup.ManualOnly = true;
    }

    var tv = World.Screen("LG TV");
    tv.Active = true;
    tv.Hz = 120;
    DisplayConfig.PrimaryId = tv.Id;
    AudioDevices.Defaults[AudioFlow.Output] = "tv-audio";

    world.Engine.Start();
    world.RunSequence();

    Check(DisplayConfig.Calls.Count == 0, "the layout was left alone");
    Check(world.Popups.Count == 0, "no popup was shown");
    Check(world.Engine.Active?.Name == "Couch", "the setup already in place (Couch) is recorded as active");
}

void StartupRechecksRefresh()
{
    // After a restart the TV is already the only display, at 60 Hz, and offers nothing higher yet.
    UsbDevices.Present.Add(new UsbDevice(CouchHub, "Couch hub"));
    var world = new World();
    var tv = World.Screen("LG TV");
    tv.Active = true;
    tv.Rates = new[] { 60 };
    DisplayConfig.PrimaryId = tv.Id;
    AudioDevices.Defaults[AudioFlow.Output] = "tv-audio";

    world.Engine.Start();
    Check(DisplayConfig.Calls.Count == 0, "the layout was left alone");

    // A few seconds later it offers 120 Hz, without Windows reporting a display change.
    world.Queue.Advance(4_000);
    tv.Rates = new[] { 60, 120 };
    world.RunSequence();

    Check(tv.Hz == 120, "the startup re-check set the TV to 120 Hz");
    Check(DisplayConfig.Calls.Count == 0, "it didn't switch the layout");
}

void StartupApplyOff()
{
    UsbDevices.Present.Add(new UsbDevice(CouchHub, "Couch hub"));
    var world = new World();
    SettingsManager.Current.ApplyOnStart = false;
    world.Engine.Start();
    world.RunSequence();

    Check(world.Engine.Active?.Name == "Couch", "Couch is recorded as the setup that should be active");
    Check(DisplayConfig.Calls.Count == 0, "the layout was left alone");
    Check(world.Popups.Count == 0, "no popup was shown");
}

// ── Scenarios: hubs ─────────────────────────────────────────────────────

void HubConnectSwitches()
{
    var world = World.StartedOnDesk();
    world.Plug(CouchHub);

    Check(world.Engine.Active?.Name == "Couch", "Couch is active");
    Check(world.FirstPopupReason == "Hub connected", "the popup says a hub connected");
    Check(World.Screen("LG TV").Active && !World.Screen("BenQ").Active, "only the TV is on");
    Check(AudioDevices.Defaults[AudioFlow.Output] == "tv-audio", "the TV's audio is the default playback device");
}

void NewestHubWins()
{
    var world = World.StartedOnDesk();
    world.Plug(CouchHub);
    world.Plug(BedroomHub);

    Check(world.Engine.Active?.Name == "Bedroom", "Bedroom, connected last, is active");
}

void FallBackToPreviousHub()
{
    var world = World.StartedOnDesk();
    world.Plug(CouchHub);
    world.Plug(BedroomHub);
    world.Unplug(BedroomHub);

    Check(world.Engine.Active?.Name == "Couch", "Couch, whose hub is still connected, is active again");
    Check(world.FirstPopupReason == "Hub disconnected · previous setup", "the popup says it went back to the previous setup");
}

void FallBackToDefault()
{
    var world = World.StartedOnDesk();
    world.Plug(CouchHub);
    world.Unplug(CouchHub);

    Check(world.Engine.Active?.Name == "Desk", "Desk, the default, is active again");
    Check(world.FirstPopupReason == "Hub disconnected", "the popup says the hub disconnected");
}

void HubMatchesAnyPort()
{
    var world = World.StartedOnDesk();
    world.Plug(CouchHubOtherPort);

    Check(world.Engine.Active?.Name == "Couch", "the same hub model on another port switches to Couch");
}

void HubMatchesExactPort()
{
    var world = World.StartedOnDesk(couchExactPort: true);
    world.Plug(CouchHubOtherPort);
    Check(world.Engine.Active?.Name == "Desk", "the same model on another port is ignored");

    world.Plug(CouchHub);
    Check(world.Engine.Active?.Name == "Couch", "the saved port switches to Couch");
}

void DefaultSetupHubsIgnored()
{
    var world = World.StartedOnDesk();
    world.Setup("Desk").Hubs.Add(new HubRef { DeviceId = Mouse, Name = "Mouse" });
    world.Engine.Apply(world.Setup("Couch"), SwitchReason.Manual);
    world.RunSequence();
    world.Plug(Mouse);

    Check(world.Engine.Active?.Name == "Couch", "plugging in the default setup's hub doesn't switch to it");
    Check(!world.Engine.IsHubConnected(world.Setup("Desk")), "the default setup is never seen as hub-connected");
}

void PickOnlySetupHubsIgnored()
{
    var world = World.StartedOnDesk();
    world.Setup("Couch").ManualOnly = true;
    world.Engine.SettingsChanged();
    world.Plug(CouchHub);

    Check(world.Engine.Active?.Name == "Desk", "plugging in a pick-only setup's hub doesn't switch to it");
    Check(!world.Engine.IsHubConnected(world.Setup("Couch")), "a pick-only setup is never seen as hub-connected");

    world.Engine.Apply(world.Setup("Couch"), SwitchReason.HomeAssistant);
    world.RunSequence();
    Check(world.Engine.Active?.Name == "Couch", "picking it still switches to it");
}

void HubSetupMadePickOnlyWhileActive()
{
    var world = World.StartedOnDesk();
    world.Plug(CouchHub);
    world.RunSequence();
    Check(world.Engine.Active?.Name == "Couch", "the couch hub switched to Couch");
    int layouts = DisplayConfig.Calls.Count;

    world.Setup("Couch").ManualOnly = true;
    world.Engine.SettingsChanged();
    world.RunSequence();

    Check(world.Engine.Active?.Name == "Couch", "Couch stays active");
    Check(DisplayConfig.Calls.Count == layouts, "nothing switched");
    Check(!world.Engine.IsHubConnected(world.Setup("Couch")), "Couch is no longer seen as hub-connected");
}

void UsbQueryFails()
{
    var world = World.StartedOnDesk();
    UsbDevices.FailList = true;
    world.Plug(CouchHub);

    Check(world.Engine.Active?.Name == "Desk", "Desk stays active");
    Check(NLog.Logger.Lines.Any(l => l.StartsWith("ERROR USB query failed")), "the failure is logged");
}

// ── Scenarios: manual switches, pausing, editing ────────────────────────

void ManualSwitchSticks()
{
    var world = World.StartedOnDesk();
    world.Engine.Apply(world.Setup("Couch"), SwitchReason.Manual);
    world.RunSequence();
    int layouts = DisplayConfig.Calls.Count;
    world.Plug(Mouse);

    Check(world.Engine.Active?.Name == "Couch", "Couch, chosen by hand, stays active");
    Check(DisplayConfig.Calls.Count == layouts, "the layout wasn't changed again");
}

void ManualSwitchEndsOnChange()
{
    var world = World.StartedOnDesk();
    world.Engine.Apply(world.Setup("Couch"), SwitchReason.Manual);
    world.RunSequence();
    world.Plug(BedroomHub);

    Check(world.Engine.Active?.Name == "Bedroom", "a hub connecting replaces the manual choice");
}

void PausedDoesNotSwitch()
{
    var world = World.StartedOnDesk();
    world.Engine.SetPaused(true);
    int layouts = DisplayConfig.Calls.Count;
    world.Plug(CouchHub);

    Check(SettingsManager.Current.Paused, "the paused setting is on");
    Check(SettingsManager.Saves == 1, "pausing saved the settings");
    Check(world.Engine.Active?.Name == "Desk", "Desk stays active while paused");
    Check(DisplayConfig.Calls.Count == layouts, "the layout wasn't changed");
    Check(world.Engine.IsHubConnected(world.Setup("Couch")), "the hub is still tracked while paused");
}

void SettingsChangedDoesNotSwitch()
{
    var world = World.StartedOnDesk();
    world.Plug(CouchHub);
    world.Plug(BedroomHub);
    world.Engine.Apply(world.Setup("Couch"), SwitchReason.Manual);
    world.RunSequence();
    int layouts = DisplayConfig.Calls.Count;

    world.Engine.SettingsChanged();
    world.RunSequence();
    Check(DisplayConfig.Calls.Count == layouts, "editing setups didn't switch");

    // The active setup now ranks as the most recent, so losing the other hub keeps it.
    world.Unplug(BedroomHub);
    Check(world.Engine.Active?.Name == "Couch", "Couch stays active after Bedroom's hub goes");
    Check(DisplayConfig.Calls.Count == layouts, "the layout wasn't changed");
}

// ── Scenarios: switch sequence ──────────────────────────────────────────

void WaitsForSleepingDisplay()
{
    var world = World.StartedOnDesk();
    var tv = World.Screen("LG TV");
    tv.Connected = false;
    world.Plug(CouchHub, settle: false);
    world.Queue.Advance(6_000);

    Check(world.LastPopup.Title == "Waiting for LG TV…", "the popup says it's waiting for the TV");
    Check(World.Screen("BenQ").Active, "the desk monitor is still on while waiting");

    tv.Connected = true;
    world.RunSequence();
    Check(tv.Active && !World.Screen("BenQ").Active, "the TV came on once it woke");
    Check(world.LastPopup.State == OsdState.Done, "the switch finished");
}

void DisplayNeverAppears()
{
    var world = World.StartedOnDesk();
    World.Screen("LG TV").Connected = false;
    world.Plug(CouchHub);

    Check(world.LastPopup.State == OsdState.Error, "the popup shows an error");
    Check(world.LastPopup.Title == "Couldn't switch to Couch", "the error names the setup");
    Check(World.Screen("BenQ").Active, "the desk monitor stays on");
    Check(!world.Engine.IsSwitching, "the engine stopped trying");
}

void NoDisplaysChosen()
{
    var world = World.StartedOnDesk();
    world.Setup("Couch").Displays.Clear();
    world.Plug(CouchHub);

    Check(world.LastPopup.State == OsdState.Error, "the popup shows an error");
    Check(world.LastPopup.Subtitle == "This setup has no displays chosen", "the error says why");
}

void LateAudioIsSet()
{
    var world = World.StartedOnDesk();
    var tvAudio = AudioDevices.Endpoints.Single(e => e.Id == "tv-audio");
    tvAudio.Active = false;
    world.Plug(CouchHub, settle: false);

    // Past the first settle pass, which reports the TV's refresh rate change instead.
    world.Queue.Advance(5_000);

    Check(AudioDevices.Defaults[AudioFlow.Output] == "speakers", "the speakers stay default until the TV's audio appears");
    Check(world.LastPopup.Subtitle == "Waiting for audio: LG TV", "the popup says it's waiting for the TV's audio");

    tvAudio.Active = true;
    world.RunSequence();
    Check(AudioDevices.Defaults[AudioFlow.Output] == "tv-audio", "the TV's audio became the default");
}

void RefreshRestoredInBackground()
{
    var world = World.StartedOnDesk();
    world.Plug(CouchHub, settle: false);

    // Run until the Done popup, then have the TV drop back to 60 Hz as it re-syncs.
    for (int i = 0; i < 100 && world.LastPopup.State != OsdState.Done; i++)
    {
        world.Queue.Advance(500);
    }

    var tv = World.Screen("LG TV");
    Check(tv.Hz == 120, "the TV was set to its highest rate");
    tv.Hz = 60;
    world.RunSequence();

    Check(tv.Hz == 120, "the background check set it back to 120 Hz");
    Check(world.Popups.Any(p => p.Subtitle.StartsWith("Refresh rate restored")), "the popup said the rate was restored");
}

void RefreshFixedWhenDisplayWakes()
{
    var world = World.StartedOnDesk();
    var tv = World.Screen("LG TV");
    tv.Rates = new[] { 60 };   // off in deep standby: Windows still sees it, with only basic modes
    world.Plug(CouchHub);
    Check(tv.Active && tv.Hz == 60, "while off, the TV could only be set to 60 Hz");

    // Turned on hours later: it offers 120 Hz again and Windows reports a display change.
    world.Popups.Clear();
    tv.Rates = new[] { 60, 120 };
    world.Engine.DisplaysChanged();
    world.RunSequence();

    Check(tv.Hz == 120, "the TV was set to 120 Hz once it offered it");
    Check(world.Popups.Any(p => p.Subtitle.StartsWith("Refresh rate restored")), "the popup said the rate was restored");
}

void ManualRefreshKept()
{
    var world = World.StartedOnDesk();
    world.Plug(CouchHub);
    var tv = World.Screen("LG TV");
    Check(tv.Hz == 120, "the switch set the TV to 120 Hz");

    // The user picks 60 Hz in Windows' settings, which raises a display change.
    tv.Hz = 60;
    world.Engine.DisplaysChanged();
    world.RunSequence();

    Check(tv.Hz == 60, "the rate chosen by hand was kept");
    Check(!Rechecked(), "nothing was re-checked");
}

void UnrelatedUsbDoesNotRecheck()
{
    var world = World.StartedOnDesk();
    world.Plug(CouchHub);
    var tv = World.Screen("LG TV");
    tv.Hz = 60;   // chosen by hand

    world.Plug(Mouse);

    Check(tv.Hz == 60, "the rate chosen by hand was kept");
    Check(!Rechecked(), "nothing was re-checked");
}

void SwitchDoesNotRecheckItself()
{
    var world = World.StartedOnDesk();
    world.Plug(CouchHub);   // the USB notice also schedules a display check while the switch runs
    world.Engine.DisplaysChanged();   // the switch's own display change arriving afterwards
    world.RunSequence();

    Check(world.Engine.Active?.Name == "Couch", "it switched");
    Check(!Rechecked(), "the switch's own display changes didn't start a re-check");
}

void PausedDoesNotRecheck()
{
    var world = World.StartedOnDesk();
    var tv = World.Screen("LG TV");
    tv.Rates = new[] { 60 };
    world.Plug(CouchHub);
    world.Engine.SetPaused(true);

    tv.Rates = new[] { 60, 120 };
    world.Engine.DisplaysChanged();
    world.RunSequence();

    Check(tv.Hz == 60, "nothing changed while paused");
    Check(!Rechecked(), "nothing was re-checked");
}

void SwitchWhileLockedIsLogged()
{
    var world = World.StartedOnDesk();
    world.Engine.SessionLockChanged(locked: true);
    world.Plug(CouchHub);

    Check(world.Engine.Active?.Name == "Couch", "it switched while locked");
    Check(NLog.Logger.Lines.Any(l => l.StartsWith("INFO PC locked")), "the lock was logged");
    Check(NLog.Logger.Lines.Any(l => l.Contains("while the PC is locked")), "the switch was logged as made while locked");

    world.Engine.SessionLockChanged(locked: false);
    NLog.Logger.Lines.Clear();
    world.Unplug(CouchHub);
    Check(!NLog.Logger.Lines.Any(l => l.Contains("while the PC is locked")), "a switch after unlocking isn't marked as locked");
}

void PopupOff()
{
    var world = World.StartedOnDesk();
    SettingsManager.Current.ShowOsd = false;
    world.Popups.Clear();
    world.Plug(CouchHub);

    Check(world.Engine.Active?.Name == "Couch", "it still switched");
    Check(world.Popups.Count == 0, "no popup was shown");
}

// ── Helpers ─────────────────────────────────────────────────────────────

/// <summary>True if the engine logged a re-check of the active setup after a display change.</summary>
static bool Rechecked() => NLog.Logger.Lines.Any(l => l.Contains("Re-checking"));

static void Check(bool condition, string what)
{
    if (!condition)
    {
        throw new Exception("FAILED: " + what);
    }
}

/// <summary>
/// One scenario's world: a desk monitor, a TV and a projector; speakers, the TV's HDMI audio and a mic;
/// and three setups in list order: Desk (default), Couch (hub on the couch, TV) and Bedroom (hub in
/// the bedroom, projector). The engine records every popup.
/// </summary>
sealed class World
{
    public DispatcherQueue Queue { get; } = new();
    public SwitchEngine Engine { get; }
    public List<(string Title, string Subtitle, OsdState State)> Popups { get; } = new();

    public World(bool couchExactPort = false)
    {
        DisplayConfig.Screens.Add(new DisplayConfig.Screen("desk", "BenQ", 60, 144));
        DisplayConfig.Screens.Add(new DisplayConfig.Screen("tv", "LG TV", 60, 120));
        DisplayConfig.Screens.Add(new DisplayConfig.Screen("proj", "Projector", 60));
        AudioDevices.Endpoints.Add(new AudioDevices.Endpoint(AudioFlow.Output, "speakers", "Speakers (Realtek Audio)"));
        AudioDevices.Endpoints.Add(new AudioDevices.Endpoint(AudioFlow.Output, "tv-audio", "LG TV (AMD High Definition Audio Device)"));

        SettingsManager.Current.Setups = new List<Setup>
        {
            new()
            {
                Name = "Desk",
                IsDefault = true,
                Displays = { new DisplayRef { Id = "desk", Name = "BenQ" } },
                AudioId = "speakers",
                AudioName = "Speakers (Realtek Audio)",
            },
            new()
            {
                Name = "Couch",
                Hubs = { new HubRef { DeviceId = @"USB\VID_1A40&PID_0101\6&1&0&2", Name = "Couch hub", ExactPort = couchExactPort } },
                Displays = { new DisplayRef { Id = "tv", Name = "LG TV" } },
                AudioId = "tv-audio",
                AudioName = "LG TV (AMD High Definition Audio Device)",
            },
            new()
            {
                Name = "Bedroom",
                Hubs = { new HubRef { DeviceId = @"USB\VID_2109&PID_0817\5&3&0&1", Name = "Bedroom hub" } },
                Displays = { new DisplayRef { Id = "proj", Name = "Projector" } },
            },
        };

        Engine = new SwitchEngine(Queue);
        Engine.Popup += (title, subtitle, state) => Popups.Add((title, subtitle, state));
    }

    /// <summary>A world whose engine has started on the Desk setup and finished switching to it.</summary>
    public static World StartedOnDesk(bool couchExactPort = false)
    {
        var world = new World(couchExactPort);
        world.Engine.Start();
        world.RunSequence();
        Check(world.Engine.Active?.Name == "Desk", "the scenario starts on Desk");
        world.Popups.Clear();
        return world;
    }

    public Setup Setup(string name) => SettingsManager.Current.Setups.Single(s => s.Name == name);

    public static DisplayConfig.Screen Screen(string name) => DisplayConfig.Screens.Single(s => s.Name == name);

    public (string Title, string Subtitle, OsdState State) LastPopup =>
        Popups.Count > 0 ? Popups[^1] : ("", "", OsdState.Working);

    static readonly string[] Reasons =
    {
        SwitchReason.Manual, SwitchReason.AppStarted, SwitchReason.HubConnected,
        SwitchReason.HubDisconnected, SwitchReason.PreviousSetup,
    };

    /// <summary>The reason the latest switch gave: the subtitle of its first popup.</summary>
    public string? FirstPopupReason =>
        Popups.LastOrDefault(p => p.State == OsdState.Working && Reasons.Contains(p.Subtitle)).Subtitle;

    /// <summary>
    /// Runs well past a whole switch: up to 60 s waiting for a display, 30 s settling and 30 s of
    /// background checks.
    /// </summary>
    public void RunSequence() => Queue.Advance(180_000);

    public void Plug(string deviceId, bool settle = true)
    {
        UsbDevices.Plug(deviceId);
        if (settle)
        {
            RunSequence();
        }
    }

    public void Unplug(string deviceId)
    {
        UsbDevices.Unplug(deviceId);
        RunSequence();
    }

    static void Check(bool condition, string what)
    {
        if (!condition)
        {
            throw new Exception("FAILED: " + what);
        }
    }
}
