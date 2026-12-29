# Switching policy harness

Checks the switching rules in `SwitchEngine` (see "Behaviour" in [AGENTS.md](../../AGENTS.md)). It links the production engine, the `Setup` model, the hub-matching rules in `UsbDevice.cs` and the Home Assistant option mapping, and replaces the WinUI dispatcher, WMI, the display and audio APIs, settings, interface text and NLog with the stand-ins in `Fakes.cs`. Timers run on a virtual clock, so a scenario that waits a minute for a TV finishes at once and always takes the same path.

Covers:

- Startup: the default setup with no hub, list order when several hubs are connected, nothing switched when the setup is already in place (but its refresh rates checked again quietly), switching on start turned off, and no setup using a hub (screens left alone, the setup already in place recorded).
- Hubs: a hub connecting, the newest hub winning, falling back to the previous connected hub's setup and then the default, a hub matched by model on any port or only on its saved port, a default or pick-only setup's hubs never triggering it (a pick-only setup still switches when picked, and making the active hub setup pick-only doesn't switch), and a failed USB query.
- Manual switches, pausing and editing: a manual switch kept until the desired setup changes, no switching while paused, and editing setups re-ranking hubs without switching.
- Keyboard shortcuts (`Services/SetupShortcuts.cs`): the defaults by position, a recorded shortcut winning and a repeated default dropped, removed shortcuts and setups past the ninth, defaults following a reorder, next and previous wrapping and starting at the ends, and the saved form (null for the default, None for removed).
- Home Assistant's "Setup" select (`Services/HomeAssistant/SetupOptions.cs`): setups listed in order and mapped back, repeated and blank names made distinct, and a re-read only when the names or their order change (a setup re-added under the same name just remaps).
- The switch sequence: waiting for a sleeping TV, giving up on a display that never appears, a setup with no displays, HDMI audio that appears after its display, a TV dropping back to 60 Hz afterwards, and the popup turned off.
- Displays waking up after a switch: a TV that offered only 60 Hz while off set to its full rate when it's turned on, a rate changed by hand kept, no re-check for an unrelated USB device or for the switch's own display changes, and none while paused.
- Captured arrangements ("Use current layout"): each display placed and rotated as captured with no separate main-display step, Windows' own arrangement when Windows refuses it or when a display is still missing after the wait, a display in the wrong place or turned the wrong way not counting as "already in place", when an arrangement is used at all (every display placed, not mirrored), and a new main display moving the arrangement to the origin. These scenarios use two displays, because the arrangement path has no 600 ms wait.
- Hubs a setup turns off or keeps for itself (`Services/HubControl/HubKeeper.cs`): off only after a switch succeeds, back on when the next one starts, kept off between two setups that both turn it off, left on after a failed switch, without another keyboard and mouse, or when the setup switches on it or on something plugged into it; replugging, waking from sleep, startup, editing and deleting setups, retries, permission given later, and exit. A hub that is being forced off, one that breaks while it is, and devices that return with their hub never cause or stop a switch, also when another setup is picked meanwhile. Also the approval script (`HubTaskScripts.cs`): no text a USB device supplies appears in it, and each action, port and user gets its own task.
- The hub picker's list (`Services/UsbTree.cs`): devices under their own hub, nested and empty hubs, hubs that are off, and device names cleaned up, and which tree lines each item needs.
- Session locks: a switch while the PC is locked still happens and is logged as made while locked.

Does not prove:

- That the CCD display calls, `ChangeDisplaySettingsEx`, Core Audio, the undocumented `IPolicyConfig` or WMI behave as the stand-ins do. The display and audio stand-ins are small models of what the engine expects, not of Windows.
- That Windows stops and starts a hub, creates its tasks or asks for approval; those need Windows (see the manual checks).
- That Windows accepts a captured arrangement as the stand-in does, or that capture reads it back unchanged; that needs real displays (see the manual checks).
- Mirrored and multi-display layouts without a captured arrangement (the engine waits 600 ms on a real thread between the layout and the primary display, so the scenarios use one display per setup), and the "already in place" check for those.
- Anything on screen: the popup, the flyout, the settings pages or the tray. Those need the installed app; see the manual checks in [docs/development.md](../../docs/development.md).

Run with `npm test`, or alone with `external/winui-app-kit/scripts/dotnet run --project tests/HubDisplaySwitch.Policy.Tests`.
