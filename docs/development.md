> **Scope:** Building, checking and installing DisplaySwitchr, and where it stores data.
> **Governs:** `Directory.Build.props`, `package.json`, `windows-build.json`, `HubDisplaySwitchMSIX/**`

# DisplaySwitchr development

## Prerequisites

- WSL with this repository cloned inside it, including submodules: clone with `--recurse-submodules`, or run `git submodule update --init` (the app builds on `external/winui-app-kit` and `external/promo`).
- [lefthook](https://lefthook.dev) for the git hooks in `lefthook.yml`: run `lefthook install` once after cloning. Its secrets and size check is winui-app-kit's `scripts/devkit precommit`, which needs Node 22.12 or later (below 25) and installs its pinned tools inside the kit on first use.
- Node.js for the root `npm run` commands, Python 3 for the catalog check, and either the .NET SDK pinned in `global.json` or Docker for formatting and tests.
- The [shared Windows build tools](https://github.com/Dynamic-Solutions-Canada/windows-build-tools), which run the Windows build from WSL and document their own Windows-side requirements, the disposable Windows TEMP copy and the local build VM.

## Build and install

Run these from the repository root in WSL. The build platform defaults to the Windows build host's architecture; add `-- --platform x64` or `-- --platform ARM64` to override it.

| Command | What it does | What it proves |
| --- | --- | --- |
| `npm run verify:desktop` | Debug compile on Windows | The app compiles, XAML included |
| `npm run package:desktop:dev` | Signed dev MSIX | The package builds; not that it installs or runs |
| `npm run install:desktop` | Builds the dev MSIX, updates the installed copy in place and launches it | That it installs and starts; check behaviour in the app |
| `npm run package:desktop` | Unsigned Store MSIX | The Store package builds, with every declared language in one `resources.pri` |

`npm run install:desktop -- --skip-build` reinstalls the last successful dev package, and `-- --no-launch` installs without launching. Never uninstall to get past an update error.

Packaging runs winui-app-kit's `build/build-msix.ps1`, configured by `windows-build.json` (the project, `msix_dir`, the output folder and the dev and Store identities). It keeps every scaled image and language in one `resources.pri` and fails if makepri splits it. `Directory.Build.props`, `Directory.Build.targets` and `Directory.Packages.props` import the kit's `build/` files; the app adds only `<Version>` and `System.Management`; the Home Assistant encryption's `BouncyCastle.Cryptography` comes with the kit. `<Version>` in `Directory.Build.props` is the only version source. Dev builds raise the revision only in the staged copy, so the tracked version changes only for a release.

The app icon and MSIX images come from the SVG masters in `assets/brand/` (`icon.svg`, and `icon-mono.svg` for the light taskbar), sized by devkit through `npm run icons`, which writes `HubDisplaySwitchMSIX/Images/`, `HubDisplaySwitch/Resources/HubDisplaySwitch.ico` and `.png`, and `assets/generated/` (the README, website and promo icon). The output is committed; never edit it by hand.

## Checks

`npm run validate` is the Linux gate. It runs, in order:

- `npm run format:check`: winui-app-kit's `scripts/format` checks that every C# project outside `external/` matches the root `.editorconfig`, which is winui-app-kit's file copied unchanged from the tag the app pins; never hand-edit it. `npm run format` rewrites the files.
- `npm run check:icons`: the committed app icons (`HubDisplaySwitchMSIX/Images/`, the `.ico` and `.png` and `assets/generated/`) are exactly what devkit makes from the masters in `assets/brand/`. After changing a master, run `npm run icons` and commit the output. It needs Node 22.12 or later, below 25.
- `npm run check:l10n`: winui-app-kit's catalog check, configured by the `localization` block in `windows-build.json`. Every key the code and XAML use exists, every catalog has the same keys, no empty values and the same `{{placeholders}}`, no key is unused, the shared `kit.*` labels are the kit's own, and the manifest languages match the family list.
- `npm run check:listing`: the Store listing source and the release notes for the current `<Version>`, checked by winui-app-kit's shared listing check as `store-assets/microsoft/listings.md` describes.
- `npm run notices`: the kit's notices generator (HYG-3), run on the last restore (`format:check` restores first). It writes a preview to `.artifacts/THIRD-PARTY-NOTICES.txt` and fails when a package's licence can't be shipped; the packaging script writes the real file into every package, so nothing is committed. The licence of the adapted windows-bt-proxy-for-ha code in the kit's Home Assistant module isn't a package, so the kit copies it into the output as its own file.
- `npm run check:screenshots`: the Store screenshots in `store-assets/manifest.json`, checked by winui-app-kit's renderer as `store-assets/README.md` describes (no Docker needed; `npm run shots:render` renders them, in a capped container).
- `npm run check:hero`: the generated first Store screenshot in each listing locale is exactly what devkit draws from the tray flyout capture, the icon and the `heroHeadline` and `heroSubline` in `listings.json`. After changing any of them, run `npm run hero` and commit the output. The first run downloads devkit's pinned fonts (about 27 MB) into the user's cache.
- The Home Assistant guide's images (`docs/images/`) are not checked: the two phone screenshots come from a real Home Assistant (dashboard and device page, phone size, dark theme), and `docs/images/feature/render.sh` draws the README's feature image from them, the app icon and `docs/images/feature/home-assistant.html` in Playwright's Chromium in Docker, with devkit's fonts. Re-render after changing the page or either screenshot.
- `npm test`: every portable harness under `tests/`, found by winui-app-kit's `scripts/run-tests` without a hand-kept list (it fails if it finds none). Each has a README saying what it covers and does not prove. Today there are two: the switching policy (including the Home Assistant entities' setup options) and the settings file (loading, upgrading old files, reset) against the kit's real store.

The ESPHome protocol, with its harness and the interop test against Home Assistant's own client, is the kit's (`WinUIAppKit/EspHome`, `npm run test:interop` in the kit); this repo tests only its own entities' policy, in the policy harness.

Formatting and tests run through winui-app-kit's `scripts/dotnet`, which uses the .NET SDK pinned in `global.json` when it is installed and otherwise its Docker image, capped at 3 GB (`KIT_DOTNET_MEMORY`). Run them as a non-root user. Run `npm run validate` and `npm run verify:desktop` before finishing a change.

CI runs `npm run validate` on every push to `main` and every pull request, and compiles x64 and ARM64 on `windows-2025` when app source, packaging or build configuration changed (`.github/workflows/ci.yml`). CodeQL scans the C# and the workflows (`.github/workflows/codeql.yml`), and Dependabot proposes NuGet and action updates weekly.

### Manual checks in the installed app

The harness cannot see the screen, the USB hubs or the audio devices. Before a release, install the build (`npm run install:desktop`) and check:

- Connecting a setup's hub switches to it: the popup appears without taking focus, the displays, main display and refresh rates change, and the playback device and microphone follow. Disconnecting it goes back to the previous connected hub's setup, then the default.
- A desk monitor rotated to portrait in Windows' display settings: switch to a setup that turns it off, then back. It comes back in portrait and in the same place, and the log's display line after the switch shows it taller than wide. The first time a set of displays is used Windows has no arrangement for it (the log says "Saved arrangement not applied"), so it comes back landscape once; rotate it again and it stays from then on. Check a mirror setup and a single-display setup once too.
- "Use current layout": with two displays on, one in portrait, press it on a setup's page. The map draws both in place, the portrait one taller than wide and marked rotated, the main one in the accent colour, and the displays, refresh rates and audio pickers match what is in use. Switch to another setup, rotate the monitor back to landscape in Windows, then switch back: it returns in portrait and in place. Turn a display on or off in the setup and the map gives way to the note that Windows decides; choose another main display and the map keeps the same arrangement with the new main display in the accent colour. "Add setup" starts with the current layout already captured. On Windows 10, check that the switch succeeds and that the log has no "Captured arrangement not applied" line.
- A captured setup whose display offers a resolution no longer: the log says "Captured arrangement not applied" and the switch still finishes, with Windows arranging the displays.
- A two-display setup whose main display is not the one Windows last put first (the desk monitor as main in a desk-plus-TV setup last used with the TV as main): after the switch the chosen display is main, both keep their full refresh rate and resolution, and the log has no "Making ... the main display failed" line.
- With a TV: the app waits for it to wake and for its HDMI audio, and corrects a drop back to 60 Hz afterwards.
- Switching to the TV's setup while the TV is off, then turning the TV on some time later (ideally hours, so it reaches deep standby): it ends at the setup's refresh rate, and the log shows a "Displays changed" line and, if the rate was wrong, a "Re-checking" line with the change. A rate changed by hand in Windows' settings stays until a display next turns on or changes.
- The tray: a click opens the flyout with one tile per setup and the auto-switch toggle; a tile switches by hand; the right-click menu lists the setups, Pause, Settings, Open logs folder and Exit.
- Switching on a setup's page: "Switch to this setup automatically" off shows only a note to pick it from the tray or Home Assistant, and plugging its hub in doesn't switch; on shows the hub choice (with its hubs, kept from before) and the default choice; a new setup starts with it off. With every setup either the default or pick-only, the flyout's Auto-switch toggle, the tray menu's Pause, the paused tray icon and the General page's Auto-switch and switch-on-start toggles are hidden, and restarting the app leaves the screens as they are. Turning it off on the default leaves no default; while setups use hubs, each setup's page then says unplugging a hub leaves the screens as they are. Home Assistant's Auto-switch stays on and ignores being turned off while no setup uses a hub.
- Settings: add, rename, change the icon of and delete a setup; "Detect by unplugging" finds a hub; start with Windows, switching on start, the popup toggle, theme, and a language change that relabels the windows and tray without reopening them.
- Upgrading over an earlier build keeps every setup and setting, and leaves one `settings.json.v0.bak` beside `settings.json`.
- The settings window can't be made smaller than 500 x 500; below about 860 wide its menu becomes an icon rail, and "Our other apps" cards put their button under the text when narrow.
- Reset settings (General page) asks first, then shows one default setup for the displays in use, the default theme and language, and leaves Start with Windows as it was; a `settings.json.<time>.reset` file holds the old settings.
- Exit from the tray menu ends the app at once, without a pause, and removes the tray icon; the log ends with "Exit requested" and has no "Orderly shutdown took longer" warning.
- About: the icon, the version, "Check for updates" opens the Store's updates page, the five links open (source, privacy policy, support, licence, third-party notices), and "Open logs folder" opens the folder with the current log.
- A settings file that can't be read (replace `settings.json` with text that isn't JSON, then start the app): the settings window opens on Settings with a "Settings were reset" bar naming `settings.json.bad`, and the next start shows no bar.
- Narrator reads the tray icon as "DisplaySwitchr" followed by the active setup, not "no setup".
- Keyboard shortcuts (Settings, Keyboard shortcuts): off by default, and nothing is registered while off. Turned on, Ctrl+Alt+Shift+1 switches to the first setup, ] and [ to the next and previous (wrapping), each with the popup saying "Switched by keyboard shortcut". Recording a new one on a setup's page or in Settings releases the shortcuts until it's done; Esc cancels; a plain key, modifiers alone or a combination already used here are refused with a message; the arrow restores the default and the cross removes it. Reordering setups moves their defaults. A combination another app holds shows a note beside it.
- Home Assistant (Settings, Home Assistant): turning it on brings no firewall prompt (the package adds inbound TCP rules for 6720 to 6729 and Windows' dynamic range, private and domain networks only, at install); the row says "Listening on port 6720", or another port when a different program already has 6720, and after an update from a release that used 6053 a device Home Assistant discovered reconnects on the new port by itself; on a network Windows treats as private (with the network set to Public, the Home Assistant card shows a warning naming it, its button opens the Wi-Fi or Ethernet settings, and the warning goes once the network is Private and the window is active again); Home Assistant shows a discovered ESPHome device named "DisplaySwitchr (<PC host name>)", with the PC's name shown once and asks for the key; after pasting it, the status says connected, and the device has Setup (every setup, the active one selected), Auto-switch and Switching. Picking a setup in Home Assistant switches with the popup saying "Switched from Home Assistant", also while the PC is locked; turning Auto-switch off pauses; renaming a setup reaches Home Assistant within about 10 s; New key makes Home Assistant ask again and keeps the same device; turning the setting off, exiting, or sleeping the PC makes the device unavailable in Home Assistant, and it comes back after waking.
- Light, dark and high contrast.
- Windows 10 22H2 (the `windows10-test` VM): it installs and starts; the tray icon is among the hidden icons and opens the flyout from there; a tile switches by hand and the popup shows with square corners on a solid background, without taking focus; the settings window and its pages draw every icon. Windows 11 keeps acrylic and rounded corners on the popup and the flyout.

## Releases

The full procedure is the [`release` skill](../.agents/skills/release/SKILL.md). In short: the notes for the new version are written as user-facing bullets in `release-notes/<version>.md` and one translation per other wording catalog, and approved first; then `<Version>` in `Directory.Build.props` and the notes are committed together as `Bump version to vX.Y.Z`, tagged `vX.Y.Z` (annotated) and pushed. The tag runs "Build and Package" (`.github/workflows/build-msix.yml`): the validate gate, an x64 and ARM64 package build, then a GitHub Release titled `DisplaySwitchr X.Y.Z` with the notes as its body. It fails if the notes are missing.

The same tag runs "Publish to Microsoft Store" (`.github/workflows/store-publish.yml`): winui-app-kit's reusable Store workflow runs the gate, builds both architectures, uploads them to Partner Center with each locale's "What's new" from the notes files, and stops at a draft (REL-7). Its summary names the draft ID. Submitting the draft for certification is a separate, deliberate step: run "Publish to Microsoft Store" manually on the same tag with `submit_draft` set to that ID and `no_commit` unchecked. A manual run with `dry_run` checks everything without any Store call or secret.

The app is reserved in Partner Center as `DynamicSolutionsCA.HubDisplaySwitch` (Store ID 9P1S2QJFXZFW), paid at Tier1012, and published in the Microsoft Store. `credential-expiry.yml` fails weekly from 60 days before the Store secret expires (the organisation variable `STORE_SECRET_EXPIRES`). Both Store workflows call the kit's reusable ones; their `uses:` tag must equal the `external/winui-app-kit` pin.

Signed dev builds (`package:desktop:dev`, `install:desktop`) install under the separate dev identity `TechnicallyReal.HubDisplaySwitch`, so they never replace a Store install; `npm run install:desktop -- --store-identity` builds a signed bundle with the Store identity to test an update over one (Windows rejects a plain MSIX over an installed bundle). That mode signs with the windows-build-tools dev key made for the Store publisher (`store_publisher` in `windows-build.json`), and it is the usual way to try a build day to day: it updates the installed app in place, keeping its settings and start-with-Windows entry, and the Store's next release replaces it. Use the separate dev identity only for a one-off test. `npm run package:desktop` keeps the Store identity for upload.

## Where the app stores data

DisplaySwitchr collects no telemetry or crash reports. With Home Assistant control turned on in Settings (off by default), it accepts encrypted connections from the local network on TCP port 6720, or a free port Windows picks when another program has that one (the package's firewall rules allow them on private and domain networks only, for this app only) and announces itself there over mDNS; nothing it sends leaves the local network. Otherwise it makes network requests only when the user asks: the "Our other apps" page downloads a public list of apps and their icons from GitHub when it is opened, and "Check for updates" on the About page asks GitHub for the latest release in a copy run without a package (a packaged copy opens the Microsoft Store's updates page instead).

It writes:

| What | Where | After uninstall |
| --- | --- | --- |
| Settings (`settings.json`) | `%AppData%\HubDisplaySwitch\` | Removed, see below |
| Settings backups: `settings.json.v<n>.bak` before an upgrade from schema version n (every install from before schema versions gets one `.v0.bak`), `settings.json.bad` for a file that could not be read, `settings.json.<UTC time>.reset` after Reset settings | `%AppData%\HubDisplaySwitch\` | Removed, see below |
| Logs (`logs.<start time>.txt`, the last few kept) | `%AppData%\HubDisplaySwitch\` | Removed, see below |
| Home Assistant pairing (`protected-home-assistant.dat`: the encryption key, the device id Home Assistant knows the PC by, and the port last listened on), encrypted to the Windows user, made the first time Home Assistant control is turned on; Reset settings keeps it | `%AppData%\HubDisplaySwitch\` | Removed, see below; Home Assistant then sees a new device after a reinstall |
| "Our other apps" list and icons | The package's local folder, `PromotedApps\` | Removed with the package |
| Start with Windows | The package's startup task | Removed with the package |
| Display layout, refresh rates and default audio devices | Windows' own display and sound settings | Kept: they are Windows settings, left as the last switch set them |

Every install, including dev installs from `install:desktop`, is an MSIX package, so Windows redirects `%AppData%\HubDisplaySwitch\` into the package's own data folder and deletes it on uninstall. The About page's "Open logs folder" opens the real location. A copy run without a package (straight from a build output folder) writes to the real `%AppData%\HubDisplaySwitch\`, puts the "Our other apps" cache in `%LocalAppData%\TechnicallyReal\PromotedApps\`, and, for start with Windows, adds a `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` value; all of these remain until removed by hand. A packaged copy removes such Run values when it starts.

Windows redirects only folders the packaged app creates itself: if `%AppData%\HubDisplaySwitch\` already existed when the package was first installed (from an unpackaged or PowerShell-era copy), the packaged app keeps using the real folder, and it remains after uninstall. Seen on 2026-11-16 on a machine upgraded from the unpackaged builds.

This list has not yet been confirmed against a real uninstall.

There is nothing to back up or export beyond `settings.json`. Reset settings (General page) starts again from the defaults and keeps the old file as a `.reset` backup. To delete all data, uninstall the app.
