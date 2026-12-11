# Store assets

| Folder | Holds |
| --- | --- |
| `microsoft/listings.json`, `listings.md` | The Store listing text in every locale, and the claims it makes (see `listings.md`) |
| `manifest.json` | Every Store screenshot in listing order: its raw source, theme, crop, en-US caption and alt text (LIST-8) |
| `capture/` | The capture script (`shots.ps1`) and its helper for Windows' own device names (`windows-strings.ps1`), the two hooks for windows-build-tools' capture driver (`session-setup.sh`, `capture-locale.sh`), the capture demo's hardware (`demo-hardware.json`), the synthetic settings (`settings.base.json`) and each locale's translated sample data (`fixtures/<locale>.json`) |
| `raw/microsoft/<locale>/` | The raw captures, one folder per listing locale: the test VM's whole desktop at 1:1, each with the `.json` sidecar the capture helper writes |
| `microsoft/screenshots/<locale>/` | The listing screenshots, rendered from that locale's raw captures, with its generated first screenshot (`00-hero-dark.png`) |

## Screenshots

Captured from the real installed app with synthetic settings and simulated hardware (the capture demo, below), never from a personal machine (LIST-8). Every shot is in dark mode on the Windows 11 dark wallpaper (`img19.jpg`). The manifest names a capture per listing locale (below), each on a 1920 x 1080 desktop at 200% scale. The captions in `manifest.json` are the en-US `screenshotCaptions` in `listings.json`, in the same order and count; each other locale has its own translation there. A new or changed screenshot is approved by the maintainer before it is committed.

The test VM has no hub, TV or speakers, so the app runs as a **capture demo**: its displays, audio devices and hub come from a fixture instead of Windows, and everything above them (the setups, the switch engine, the popup, the flyout and the settings pages) is the real app. The demo is available only in a package signed with the shared development certificate (windows-build-tools' "Shared development signing", the one `npm run package:desktop:dev` builds), and only while `capture-demo.json` is in the app's data folder; Store builds and unpackaged runs always use the real devices (winui-app-kit's `CaptureDemo`). Switching in the demo changes only its in-memory hardware, never the guest's own screen or sound settings, so every capture keeps the 3840 x 2160 desktop.

| Element | Source |
| --- | --- |
| The desk monitor ("DELL U2723QE", on and main at the start) | The demo fixture, `capture/demo-hardware.json` |
| The TV ("LG TV", 3840 x 2160, 60 and 120 Hz, off at the start) | The demo fixture |
| The audio devices (the desk speakers and the TV's audio) | The demo fixture, named in the display language at capture time (below) |
| The hub ("Generic USB Hub", VID 0409, PID 55AA) | The demo fixture; `shots.ps1` plugs it in through the app's demo trigger (a named event, `Local\HubDisplaySwitch.CaptureDemo.Plug`, that exists only in demo mode), which makes the app switch to the TV setup |

The fixture's ids are the ones `capture/settings.base.json`'s setups use, which the demo harness (`tests/HubDisplaySwitch.Demo.Tests`) checks.

Shot 01 shows the tray flyout and uses the `tray` crop; 03 shows the switching popup, which sits just above the taskbar, and uses the `bottom` crop; 02 and 04 are the Settings window and use the default `window` crop. Shot 00 is the generated hero (below).

1. **Capture** every listing locale as in "Localized captures" below; the run ends its throwaway session with a rollback, so nothing persists on the VM.
2. **Render** with `npm run shots:render` (winui-app-kit's renderer; its README has the rules): each capture is cropped to 1366 x 768 (a 200% capture in logical pixels, then halved), with nothing composited or shaved, and written without an alpha channel to `microsoft/screenshots/` (ASSET-9). Recaptioning needs no recapture; a new look does.
3. **Check** with `npm run check:screenshots` (part of `npm run validate`): every listing locale has its captures, each with its sidecar, taken dark, at 100% or 200% scale, with effects on and the dark wallpaper; every screenshot was written by the renderer at exactly 1366 x 768; the captions match the en-US `screenshotCaptions`; no stray file is present.
4. **Sync** with the next Store release: the Store workflow's `screenshots` input uploads every locale's set, its hero first, with that locale's captions from `listings.json`, and keeps the listing's logos. Check the draft in Partner Center before submitting it.

A UI change that shows in a screenshot means recapturing that shot.

## Localized captures

Every screenshot is a capture per listing locale (en-US, es-ES, fr-FR, de-DE, zh-CN, pt-BR and ja-JP; en-CA and fr-CA reuse en-US's and fr-FR's through `copyFrom`), so Windows, the app and its sample data all show the listing's language, at 200% display scale (3840 x 2160 for the 1920 x 1080 desktop). The kit's renderer crops a 200% capture in logical pixels and halves it to 1366 x 768. Status: recaptured on the `win11` test VM at 200% in every listing locale with the capture demo's fake displays, audio and hub (December 11, 2026), replacing the November 26, 2026 set, and approved by the maintainer from en-US and de-DE (December 11, 2026). `npm run validate` fails when a listing locale's captures are missing (the Store workflow runs it before publishing). A new set goes to the maintainer for approval as the en-US and one other locale; the rest must pass the checks.

- **What is translated:** the setup names, the text a user typed, come from `capture/fixtures/<locale>.json` (Desk and TV; for example Schreibtisch and Fernseher in de-DE). The names Windows gives, the hub (Generic USB Hub in English), the desk speakers (Speakers) and the audio device in brackets after each playback device (High Definition Audio Device), are Windows' own names in the display language, read at capture time from its driver strings for that language (`C:\Windows\System32\DriverStore\<language>\*.inf_loc`, through `capture/windows-strings.ps1`); nothing is translated by hand. They have to be set, because Windows names a device once, in the language it was installed in, and the VM was installed in English: `shots.ps1` writes them into that locale's demo fixture (`capture-demo.json`) and settings, taking the bracketed audio device's description from the session's own HD Audio device. Windows itself leaves some untranslated, such as the hub in pt-BR. The monitor names (DELL U2723QE, LG TV) are the displays' own EDID names and the TV's audio endpoint is named LG TV, so they stay the same in every language.
- **What the app does not translate:** nothing in these screens; every catalog string has its translation in all six languages. Device names come from Windows and the hardware.
- **The app's language** stays at "Use system setting" (an empty `Language` in `settings.json`), as the Settings shot's alt text says, so the app follows Windows' display language; the script stops when Windows is not in the fixture's `language`.
- **No translated text in the script:** `shots.ps1` finds everything by automation ID (`SetupNavItem_<setup id>`, `ArrangementMap`, `BehaviourHeader`, `AudioHeader`, and WinUI's own `SettingsItem`), the popup's window title or the tray tooltip's app name. The demo's hub is plugged in by a named event, not through any window.

All seven languages are captured in one throwaway session on the `win11` test VM by windows-build-tools' `vm/app-test/capture-locales.sh` (its README, "Localized captures"), with this repo's two hooks. The session uses the driver's default hardware; the demo replaces everything else. From the repo root, with the newest dev package built (`npm run package:desktop:dev`, signed with the shared development certificate) and `--date` the day the pinned clock shows:

```bash
source /development/windows-build-tools/vm/app-test/app-test.sh && app_test_use win11
APP_TEST_LOCK_MINUTES=90 app_test_lock
/development/windows-build-tools/vm/app-test/capture-locales.sh \
    --setup store-assets/capture/session-setup.sh --capture store-assets/capture/capture-locale.sh \
    --date YYYY-MM-DD --out .artifacts/captures en-US de-DE es-ES fr-FR zh-CN pt-BR ja-JP
app_test_unlock
```

1. **Session and languages:** the driver starts the session with its default hardware (its own 3840 x 2160 VirtIO display and one HD Audio device), pins the clock and prepares the 200% screenshot desktop; per language it switches Windows' display language, restarts and checks the desktop shows it. The language packs are installed once on the base disk (`Install-Language <locale> -ExcludeFeatures`, then `guest-slim.ps1 -Step Clean`), which stays in en-US.
2. **Setup, once (`capture/session-setup.sh`):** installs the Windows App Runtime and the newest dev package, and copies the capture scripts to `C:\apptest\capture`. It stops the run, listing every problem, unless the installed package is signed with the shared development certificate (any other build ignores the demo fixture) and the session has an HD Audio device, whose description names the audio devices in each language.
3. **Capture, per language (`capture/capture-locale.sh`):** copies the locale's fixture and runs `shots.ps1 -Locale <locale>` through `app_test_run` (`app_test_ui` passes no arguments): `-Phase base` stops the app, writes this locale's `capture-demo.json` and `settings.json` and starts it, which puts it back on the Desk setup with the hub out (the demo's hardware lives only in the running app), and checks that the demo is on; `-Phase popup` plugs the demo's hub in from the desktop session, where the app's trigger is, and captures the popup; `-Phase setup` runs once the switch is done. It copies every file of the locale back to `.artifacts/captures/<locale>/`.
4. **Choose and copy:** keep, as `02-popup-dark`, the frame that shows the full switching text with the progress ring drawn largest (the ring is an animated arc, so frames differ). Copy each `.png` and `.json` into `raw/microsoft/<locale>/` under the manifest's names.
5. **Render and check** with `npm run shots:render`, `npm run hero` and `npm run validate`: the check fails for any listing locale without its capture, so a locale is done only when all of its captures are committed.

## The first screenshot: a generated hero

Store search shows only the first screenshot, at about 320 x 180, so it is a generated hero (D-123): an orange panel with the icon, name, headline and subline, beside the real tray flyout from that locale's `raw/microsoft/<locale>/00-flyout-dark.png`, enlarged whole. Each listing locale has its own, drawn from its own capture and its `heroHeadline` and `heroSubline` in `listings.json`; en-CA and fr-CA use en-US's and fr-FR's. Its caption is the subline. `npm run hero` draws them (devkit, through winui-app-kit's `scripts/devkit`), and `npm run check:hero` in `validate` fails when one no longer matches its inputs. New or changed headlines are approved by the maintainer, like any screenshot. The current headline, "The right screens and speakers, every time.", replaced the hub-led one and was approved by the maintainer on December 6, 2026 (en-US and de-DE).
