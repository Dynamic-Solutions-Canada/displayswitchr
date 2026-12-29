# Capture demo harness

Checks the capture demo the Store screenshots are taken with (`HubDisplaySwitch/Services/Demo/`, and `store-assets/README.md`). It links the demo and the app's real device facades (`DisplayConfig`, `AudioDevices`, `UsbDevices`) unchanged; only the interface text is a stand-in (`Stubs.cs`). It runs on Linux, where user32, Core Audio and WMI don't exist, so a facade call that reached Windows would throw: a switch that passes here changed only the demo's in-memory state.

Covers:

- The capture's fixture (`store-assets/capture/demo-hardware.json`): it reads with the options the kit's `CaptureDemo` uses, shows what the screenshots need (the DELL U2723QE on and main, the LG TV off with 120 Hz to switch to, the desk speakers as the default, the hub out), has the display, audio and hub ids `settings.base.json`'s setups use, and is read without regard to case.
- Switching through the real facades in demo mode: the Desk setup in place at the start, turning on the TV, its refresh rate and audio, a captured arrangement applied or refused, a missing display throwing `MonitorNotFoundException` (or skipped on the last try), and a new main display moving the arrangement.
- The plug trigger's effect: plugging the hub in or out raises `UsbDevices.Changed` once, the hub then counts as present, and a disposed `UsbDevices` hears nothing. Turning the hub off (`HubSwitch`) changes only the demo's own hub, which stays present, and plugging it in again turns it on.
- The backstop: a call that would change Windows' display or audio settings is refused while the demo is on, and with the demo off the facades do go to Windows (here, they throw).

Does not prove:

- That `CaptureDemo.TryLoad` allows the demo only in a package signed with the shared development certificate; that is the kit's, and needs Windows.
- That the named events (`DemoPlugTrigger`) reach the packaged app from the capture script, or that the switch engine shows the popup; that needs the installed app on the capture VM.
- That the backstop covers a Windows call added later outside `SetDisplayConfig`, `ChangeDisplaySettingsEx` and `IPolicyConfig`.

Run with `npm test`, or alone with `external/winui-app-kit/scripts/dotnet run --project tests/HubDisplaySwitch.Demo.Tests`.
