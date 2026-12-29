# DisplaySwitchr: Agent Instructions

DisplaySwitchr is a resident WinUI 3 tray app for people who move between a desk and a TV: it switches the display layout, refresh rates and default audio device when the USB hub for a keyboard, mouse or controller connects or disconnects. It ships as an MSIX (`HubDisplaySwitchMSIX/`) built from WSL through the shared Windows build bridge. Shared plumbing comes from the WinUI App Kit (`external/winui-app-kit`) and the "Our other apps" page from apps-promo (`external/promo`).

## Standards

This repo follows the shared standards at https://github.com/Dynamic-Solutions-Canada/app-standards. Read the index for this stack, https://github.com/Dynamic-Solutions-Canada/app-standards/blob/main/stacks/windows.md, then the topic file for the area you are changing. Where this file differs from the standards, this file wins and says why.

## Architecture

| Area | Files |
|---|---|
| Startup order | `App.xaml.cs` (kit `AppBootstrap`) |
| Host (hidden, resident, owns tray + engine, exit steps) | `MainWindow.xaml(.cs)` (kit `HostWindow`) |
| Tray flyout (click tray icon) | `Windows/SwitcherWindow.xaml(.cs)` |
| On-screen popup | `Windows/OsdWindow.xaml(.cs)` (kit `OsdController`) |
| Settings window (kit `SettingsShell`) + pages | `SettingsWindow.xaml(.cs)`, `Pages/SetupPage`, `Pages/GeneralPage` (kit Startup, Language and Theme rows), `Pages/DetectHubDialog.cs` |
| Setup model, including a captured arrangement (`DisplayPlacement`) | `Models/Setup.cs` |
| Arbitration and switch sequence | `Services/SwitchEngine.cs` |
| Keyboard shortcuts: which shortcut does what (defaults, next and previous), and registering them (kit `GlobalShortcuts`) | `Services/SetupShortcuts.cs`, `Services/ShortcutSwitching.cs`; recorders (kit `ShortcutRecorder`) on `Pages/GeneralPage` and `Pages/SetupPage` |
| Displays (CCD `SetDisplayConfig`, `ChangeDisplaySettingsEx`) | `Services/DisplayConfig.cs`; capturing and applying a whole arrangement in `Services/DisplayConfig.Arrangement.cs` |
| "Use current layout": filling a setup from the displays and audio in use (the button, Add setup, the first-run Desk setup) | `Services/CurrentLayout.cs` |
| Layout map on the setup page | `Controls/LayoutMap.cs` |
| USB presence + change events (WMI) | `Services/UsbDevices.cs`; the device record and hub matching in `Services/UsbDevice.cs` |
| Choosing a hub by what is plugged into it: Windows' device tree, the rules that simplify it, and the dialogs | `Services/UsbTreeReader.cs`, `Services/PnpDevices.cs`, `Services/UsbTree.cs`; `Pages/HubPickerDialog.cs`, `Pages/DetectHubDialog.cs`, `Classes/UsbChoiceItem.cs` |
| Turning USB hubs off: the rules (`HubKeeper`), what can't be seen meanwhile (`HiddenDevices`), one hub (`HubSwitch`), Windows' approval (`HubPermissions`) and its tasks (`HubTaskScripts`) | `Services/HubControl/`; the setup page's card is `Controls/TurnOffHubsCard.xaml(.cs)` |
| Capture demo for the Store screenshots (development-signed builds only): fake displays, audio and hub from `capture-demo.json`, which the display, audio and USB services forward to, and the hub plug trigger | `Services/Demo/` (`DemoStartup`, `DemoHardware`, `DemoDisplays`, `DemoAudio`, `DemoUsb`, `DemoPlugTrigger`, `DemoFixture`); the kit's `CaptureDemo` decides whether it may run; `store-assets/README.md` |
| Default audio device (Core Audio + undocumented `IPolicyConfig`) | `Services/AudioDevices.cs` |
| Home Assistant control: setups, Auto-switch and switching status as ESPHome entities, and where the pairing is kept | `Services/HomeAssistant/` (`HomeAssistantBridge`, the app's entities and policy, with `SetupOptions`); the connection, encryption, discovery, port and pairing are the kit's `EspHomeHost`, and the Settings row is the kit's `HomeAssistantSetting` |
| Settings, schema steps, reset | `ViewModels/UserSettings.cs`, `Classes/Settings/SettingsManager.cs` (kit versioned `JsonSettingsStore`), `Classes/Settings/SettingsMigrations.cs` |
| Shared plumbing: tray, host, dialogs, single instance, startup, theme, chrome, logging, localization | `external/winui-app-kit` submodule, `ProjectReference` in the csproj |
| UI P/Invoke | kit `WinUIAppKit.Interop.NativeMethods` (via `using static`; an app-side `NativeMethods` must never redeclare a kit name) |
| UI text / languages | `Classes/AppLanguages.cs`, `Localization/Catalogs/*.json` (kit `UiText` / `Localize`) |
| About page (kit `AboutPage`), repository, privacy policy and update check | `Classes/AboutContent.cs` |
| Tray icon artwork | `Classes/TrayIconRenderer.cs` (kit `TrayIconRasterizer`) |
| "Our other apps" page | `external/promo` submodule (shared apps-promo catalog), imported in the csproj |

## Behaviour

- **Setup** (`Models/Setup.cs`): trigger hubs, displays (main, mirror, refresh rates, and optionally the **arrangement**: where each sits, its resolution and rotation) and playback and recording devices (and calls). "Use current layout" fills a setup from what is in use, and a new setup (Add setup, or the first-run Desk) starts that way. The arrangement is used only while every display has a place and the setup doesn't mirror; turning a display on or off in the setup drops it, and choosing another main display moves every place so the main one stays at (0, 0). A setup either switches automatically or is **pick-only** (`ManualOnly`: used only when picked in the tray, the flyout or Home Assistant; new setups start this way). Switching automatically means one of its hubs connects, or it is the **default** (devices plugged straight into the PC). At most one setup is the default, and none is allowed: then unplugging every hub leaves the screens as they are.
- **Arbitration** (`Services/SwitchEngine.cs`): the most recently connected hub's setup wins; when its hub goes, fall back to the previous still-connected hub's setup, then the default. At startup, setups higher in the list win; a setup already in place is not switched, but gets the quiet background re-checks; when no setup uses a hub, the app leaves the screens as they are and only records which setup they already match, and the Auto-switch, Pause and switch-on-start controls are hidden. Manual switches (flyout, tray menu, "Switch now") stick until the desired setup next changes.
- **Switch sequence:** popup, then the layout (retried for about 60 s while a TV wakes; a setup's captured arrangement first, then, without one or when Windows refuses it, Windows' saved arrangement for that set of displays, so a display turned back on keeps its rotation, position and resolution, then Windows' own choice when it has none; after the wait, a missing display's setup turns on the rest the way Windows arranges them), then *Settle* (refresh rates and audio until stable; TV HDMI audio appears after its display), then the Done popup, then *Background* re-checks (TVs often drop back to 60 Hz). Later, when a display connects, wakes up or offers different modes (a TV switched to while off and turned on hours later), the active setup gets the same background re-checks; a rate changed by hand stays until then, and nothing is re-checked while paused. The displays are logged at start, after each switch, on each change and when the PC locks or unlocks; a switch made while locked says so.
- **Hubs turned off** (`HubKeeper`): a setup can turn USB hubs off while it is in use, or keep them on for itself only. A hub never goes off when that would leave no keyboard and mouse, or when the setup switches on it, and turning one off or on never causes a switch. The rules are in [.agents/guides/usb-hubs.md](.agents/guides/usb-hubs.md).
- Windows doesn't allow display changes before sign-in; the sign-in screen uses the last layout.
- **Keyboard shortcuts** (Settings, off by default, the kit's convention): each setup has one, by default Ctrl+Alt+Shift+1 to 9 by its place in the list (so reordering moves it), plus next and previous setup (Ctrl+Alt+Shift+] and [, wrapping around in list order). A recorded shortcut wins over a default, and a default that repeats one is dropped. A saved null follows the default and `SetupShortcuts.None` means removed. A press is a manual switch.
- **Home Assistant** (Settings, off by default): the PC appears as an ESPHome device with a Setup select, an Auto-switch switch and a Switching sensor. A pick in Home Assistant is a manual switch (also while the PC is locked); setup edits reach it by making it reconnect. Every connection is encrypted with the key the user pastes into Home Assistant; there is no plaintext mode. The app prefers TCP 6720, its port in the family's block (TRAY-12); when another program has it, the kit uses a free port and Home Assistant follows through discovery. Releases before the kit used 6053, and the first start after the update moves to 6720. Entity names are fixed English, never translated, because Home Assistant builds entity ids from them.

## Conventions and gotchas

- **WinUI App Kit** owns the shared plumbing and build configuration; its README "Gotchas" apply here and are not repeated. The app's identity values (tray GUID, mutex, message names, startup task id) live in `MainWindow` and never change. Behaviour the app needs from the kit goes into the kit's own repo as a general option or event, never as an edit under `external/`.
- **The popup must never activate:** it is driven only through the kit's `OsdController`; details in [.agents/guides/ui-conventions.md](.agents/guides/ui-conventions.md).
- **Turning a hub off** runs a script as SYSTEM: read [.agents/guides/usb-hubs.md](.agents/guides/usb-hubs.md) first, and never put a USB device's name or serial number, which it chooses itself, into a script or command line as text.
- **Every user-visible string goes through the catalogs** (`UiText` in code, `l10n:Localize.*` in XAML, every key in all seven catalogs, then `npm run check:l10n`). Never translate logs, settings values, device names or setup names. Details in [.agents/guides/localization.md](.agents/guides/localization.md).
- **Packaging** is winui-app-kit's `build/build-msix.ps1`, driven by `windows-build.json` and `HubDisplaySwitchMSIX/Package.appxmanifest`; it keeps every language in one `resources.pri`, and the product name is never translated. Icons come from `assets/brand/` through `npm run icons` (committed output, never edited by hand). Build files, icons and notices are covered in `docs/development.md`.
- **Settings:** read [.agents/guides/settings.md](.agents/guides/settings.md) before changing `UserSettings` or `SettingsManager`; a change to the file's shape is a new step in `SettingsMigrations`.
- **PowerShell build scripts must be ASCII.**
- **Product name:** users see "DisplaySwitchr", one word (history in `store-assets/microsoft/listings.md`). The package identities, Store ID, exe, project and namespace names, data folder `HubDisplaySwitch`, mutex, tray GUID, startup task id and host window title "Hub Display Switch Host" keep the old name so installs and settings carry over; never rename them. Release notes from before the rename stay as written.
- **Package identities** (Store `DynamicSolutionsCA.HubDisplaySwitch`, dev `TechnicallyReal.HubDisplaySwitch`) live in the manifest and `windows-build.json`; change both together. Details in `docs/development.md`.

## Commands

Clone with submodules (`git submodule update --init`). Windows commands go through winui-app-kit's `scripts/windows-build`, never Windows tools run against the WSL source; setup and the platform override are in `docs/development.md`.

| Command | Proves | Does not prove |
| --- | --- | --- |
| `npm run verify:desktop` | The app compiles on Windows (Debug), XAML included | That it packages or runs |
| `npm run package:desktop:dev` | A signed dev package builds | That it installs or runs |
| `npm run install:desktop` | The dev package updates in place and launches | Behaviour; check it in the running app |
| `npm run package:desktop` | An unsigned Store package builds, with every declared language in one `resources.pri` | Signing; that it runs |
| `npm test` | Every portable harness under `tests/` passes on Linux: the switching policy, the settings file and the capture demo | Anything needing Windows or real devices |
| `npm run validate` | The Linux gate: format, gitignore, icon, l10n, listing, notices, screenshot and hero checks, then `npm test` | A Windows compile; also run `verify:desktop` |
| `npm run format` | Rewrites C# (not `external/`) to the root `.editorconfig`, winui-app-kit's copied unchanged | Behaviour; review the diff |

`docs/development.md` covers each check `validate` runs and the generators (`icons`, `hero`, `shots:render`). Before finishing a change, run `npm run validate` and `npm run verify:desktop`; use the `desktop` skill for builds and installs.

## Release

Use the `release` skill. `<Version>` in `Directory.Build.props` is the only version source. A `v*` tag creates a notes-only GitHub Release (`build-msix.yml`; a paid Store app attaches no package) and uploads a Store draft (`store-publish.yml`); submitting the draft is a separate manual run, described in `docs/development.md`. The skill ends by bringing the website's DisplaySwitchr pages (product page, privacy policy, images) in line with the release and deploying them (REL-9, D-133), without waiting to be asked.

## Guidance map

| Guide, doc, or skill | Read or use when | Governs |
| --- | --- | --- |
| [docs/development.md](docs/development.md) | Building, checking, or changing where the app writes data | Build setup, data locations |
| [.agents/guides/ui-conventions.md](.agents/guides/ui-conventions.md) | Any window, page, flyout, tile, popup or card | `HubDisplaySwitch/**/*.xaml(.cs)`, `HubDisplaySwitch/Windows/**`, `HubDisplaySwitch/Pages/**` |
| [.agents/guides/localization.md](.agents/guides/localization.md) | Adding or changing text, a language, or the language setting | `HubDisplaySwitch/Localization/**`, `Classes/AppLanguages.cs`, `release-notes/**` |
| [.agents/guides/settings.md](.agents/guides/settings.md) | Changing a setting, the settings file or how it loads | `HubDisplaySwitch/ViewModels/UserSettings.cs`, `HubDisplaySwitch/Classes/Settings/**` |
| [.agents/guides/usb-hubs.md](.agents/guides/usb-hubs.md) | Turning a USB hub off or on, or choosing one | `HubDisplaySwitch/Services/HubControl/**`, `HubDisplaySwitch/Services/UsbTree*.cs`, `HubDisplaySwitch/Services/PnpDevices.cs` |
| [WinUI App Kit README](external/winui-app-kit/README.md), including its Gotchas | Using any kit API, shared XAML or build file | `external/winui-app-kit/**` (read only) |
| [Windows build tools README](https://github.com/Dynamic-Solutions-Canada/windows-build-tools) | A Windows build, install or packaging problem | `windows-build.json` |
| `desktop` skill | Building, verifying or installing locally | Local Windows builds |
| `release` skill | Releasing a version | `release-notes/**`, `<Version>`, `build-msix.yml`, `store-publish.yml` |
| [store-assets/microsoft/listings.md](store-assets/microsoft/listings.md), [store-assets/README.md](store-assets/README.md) | Changing the Store listing, a claim it makes, or the screenshots | `store-assets/**` |

## Keeping docs current

| What changed | Update |
| --- | --- |
| A file, service or window added, moved or removed | The Architecture table above |
| Home Assistant entities, setup steps or what Home Assistant can do | `docs/home-assistant.md` (its YAML examples and screenshots), Behaviour above |
| Arbitration, the switch sequence or another rule users can see | Behaviour above, `README.md` Features, the manual checks in `docs/development.md`, the policy tests |
| A UI pattern, shared style or control | `.agents/guides/ui-conventions.md` |
| An npm command | The Commands table above, `docs/development.md`, the `desktop` skill, and `.github/workflows/ci.yml` if `validate` or the Windows compile changes |
| App source, packaging or build configuration moved to a new top-level path | The Windows path filter in `.github/workflows/ci.yml` |
| Where the app writes data, or a new kind of data | The data table in `docs/development.md` |
| When a hub is off, or how it is turned off | `.agents/guides/usb-hubs.md`, the hub checks in `docs/development.md`, the policy tests |
| How settings load, save or migrate | `.agents/guides/settings.md`, `tests/HubDisplaySwitch.Settings.Tests/` |
| winui-app-kit pin bumped | The `uses:` tag in `store-publish.yml` and `credential-expiry.yml`; the kit's `.editorconfig` and `build/shared.gitignore` (the end of `.gitignore`) copied unchanged, then `npm run format` |
| Behaviour a listing claim or screenshot shows | `listings.json` and "Claims to keep true" in `listings.md`; recapture affected shots as `store-assets/README.md` describes, approved before committing |
| A device call added to `DisplayConfig`, `AudioDevices`, `UsbDevices` or `UsbTreeReader`, or hardware a screenshot shows | Its capture demo guard (`Services/Demo/`), `store-assets/capture/demo-hardware.json`, `tests/HubDisplaySwitch.Demo.Tests/` |
| A language or catalog rule | `.agents/guides/localization.md`, the `localization` block in `windows-build.json` |
| A package added, removed or updated | Nothing for the notices: the packaging script writes them; `npm run notices` (in `validate`) fails if a licence can't be shipped |
| A guide or skill moved or removed | The guidance map above and every skill that names it |
