# Turning USB hubs off

**Read when:** changing how a hub is turned off or on, its approval, its scheduled tasks, or how hubs are listed and chosen.

**Governs:** `HubDisplaySwitch/Services/HubControl/**`, `HubDisplaySwitch/Services/PnpDevices.cs`, `HubDisplaySwitch/Services/UsbTree*.cs`, `HubDisplaySwitch/Controls/TurnOffHubsCard.xaml(.cs)`, `HubDisplaySwitch/Pages/HubPickerDialog.cs`

## Which hubs are off (`HubKeeper`)

- A setup turns a hub off while it is in use (`Setup.TurnOffHubs`), or keeps it for itself (`Setup.OnlyOnHubs`: off while any other setup is in use, also one added later, unless that one keeps it too). Always on an exact port.
- While no setup is in use, and after a failed switch, every hub is on.
- Hubs come back on as soon as a switch starts, and go off only once it has succeeded. They also come back on when the app exits, the user signs out, the PC restarts, or the hub is unplugged and plugged back in. After that it stays on until the next switch or until the PC wakes from sleep.
- A hub is left on, with a popup, when no other keyboard and mouse would remain. Virtual ones that a program installs don't count, but a receiver or headset that also calls itself a keyboard does.
- A hub is never turned off when the setup switches on it or on something plugged into it.
- After waking from sleep, hubs are turned off again, and for 30 s one that disappears doesn't count as unplugged.
- Three tries of 20 s each, then a popup. Giving permission afterwards tries again.

## Never a reason to switch (`HiddenDevices`)

A hub that is off, one that is just being forced off, and everything plugged into either still count as connected, and for 10 s after the hub is on again, while Windows finds the devices. Without this, a hub coming back would look like somebody plugging it in, and its setup would be switched to. Unplugging the hub ends it at once.

A turn-off that has started can't be called back. Until it has ended, `IsTurningOff` is true even when the hub is wanted on by now: its tasks are kept, and it is turned on when it has gone off.

## How a hub is turned off (`HubTaskScripts`, `HubPermissions`)

- **Stopped in place** (`CM_Query_And_Remove_SubTree`). Windows refuses to disable a hub with a keyboard on it (`pnputil /disable-device`, `CM_Disable_DevNode`), a removed hub returns as soon as anything is plugged into the PC, and an ejected one can't be started again.
- **Forced when refused.** Windows also refuses while any program has a device on the hub open, and many keep theirs. The task then power-cycles the hub's port and stops the hub as it returns, but never with a drive on the hub.
- **Two scheduled tasks for each hub and user**, created by one administrator approval, do the work as SYSTEM. The "turn on" task waits for a "turn off" task that is still running, so the app can exit in the middle.
- **Never put a device's name or serial number into a script or command line as text.** A USB device chooses both.

Read the comments in `HubTaskScripts` before changing the tasks. The portable tests can't run them: repeat the hub checks in `docs/development.md` in a Windows test VM with emulated hubs.
