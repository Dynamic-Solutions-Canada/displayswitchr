<p align="center">
  <img src="assets/generated/icon-256.png" alt="DisplaySwitchr" width="120">
</p>

<h1 align="center">DisplaySwitchr</h1>

<p align="center">
  Switch your displays, refresh rates and audio together, automatically or in one click: from the tray, from Home Assistant, or when a USB hub connects.
</p>

<p align="center">
  <a href="https://apps.microsoft.com/detail/9P1S2QJFXZFW"><img src="https://get.microsoft.com/images/en-us%20dark.svg" alt="Get DisplaySwitchr from the Microsoft Store" height="56" align="middle"></a>
</p>

<p align="center">
  <img src="store-assets/microsoft/screenshots/en-US/00-hero-dark.png" alt="DisplaySwitchr's name and the headline &quot;The right screens and speakers, every time.&quot; on an orange panel, beside DisplaySwitchr's real tray popup, enlarged: an Auto-switch toggle, the Desk setup marked Active with its monitor and speakers, and the TV setup marked Hub not connected." width="760">
</p>

<p align="center">
  <img src="store-assets/microsoft/screenshots/en-US/02-setup-dark.png" alt="The TV setup's page in the dark theme: it is used when a Generic USB Hub, shown as connected, is plugged in; the LG TV display is on at 120 Hz as the only and main display, at its highest refresh rate, while the DELL U2723QE desk monitor is connected but off; and LG TV is the playback device." width="250">
  &nbsp;
  <img src="store-assets/microsoft/screenshots/en-US/03-popup-dark.png" alt="A small dark popup at the bottom center of the screen, just above the taskbar, with a progress ring and the text Switching to TV, Audio: LG TV." width="250">
  &nbsp;
  <img src="docs/images/home-assistant-feature.png" alt="DisplaySwitchr's Home Assistant feature: the headline Switch screens from Home Assistant, the line Pick a setup from your phone, or let an automation switch to the TV when you turn it on, and the note Optional, requires Home Assistant, beside two phone screens from Home Assistant: a Living Room dashboard with a PC screen tile set to Desk, and the DisplaySwitchr device page with its Auto-switch, Setup and Switching controls." width="250">
</p>

For anyone who uses one PC in more than one place, like at a desk and on a TV. Save each one as a setup, then switch its displays, refresh rates and audio in one click from the tray or Home Assistant, or automatically when the USB hub for your keyboard, mouse or controller connects. You never change them by hand.

## Features

- **Setups:** each setup chooses which displays are on, the main display, the refresh rate for each, and the playback device and microphone. Displays can mirror, and the refresh rate and audio devices can each be left unchanged.
- **Use current layout:** arrange your displays in Windows, then one button records the whole arrangement into a setup: which displays are on, where each sits, its resolution, rotation and refresh rate, and the audio devices. The setup page draws the arrangement, and new setups start from the one you have.
- **Switch your way:** pick a setup from the tray, let Home Assistant pick it, or have it switch automatically. Each setup chooses: only when you pick it, when one of its USB hubs connects, or as the default when no hub setup is active.
- **Built for TVs:** the app waits for a TV to wake, waits for its HDMI audio to appear, keeps setting the refresh rate and audio device until they hold, and checks again afterwards in case the TV drops back to 60 Hz. Switch while the TV is still off and it gets its full refresh rate when you turn it on.
- **From the tray:** click the tray icon for a tile per setup; right-click for a quick menu with your setups, Settings, Open logs folder and Exit. While a setup uses a hub, the flyout and menu can also pause automatic switching.
- **Automatic with USB hubs (optional):** put the USB hub for your keyboard, mouse or controller where you play or watch, and its setup applies when the hub connects. With several hubs, the most recently connected one wins; unplug it and the previous hub's setup comes back, then the default. "Detect by unplugging" spots which USB device is the hub.
- **Turn off a hub you're not using (optional):** a setup can turn off the USB hub in another room while you use it, or keep a hub on for itself only, so children, guests or pets can't touch your keyboard and mouse there. The hub comes back on when you switch to another setup, exit the app or restart the PC, or when you unplug it and plug it back in. Windows asks for an administrator's approval once for each hub. You pick a hub by the devices plugged into it.
- **Keyboard shortcuts (optional):** turn them on in Settings to switch from any app: Ctrl+Alt+Shift+1 to 9 for your first nine setups, and Ctrl+Alt+Shift+] and [ for the next and previous setup. Record your own on each setup's page or in Settings.
- **See each switch:** a small popup shows progress and confirms when everything is set, without taking focus.
- **Home Assistant (optional):** turn it on in Settings and Home Assistant finds the PC as an ESPHome device, with a setup picker, the auto-switch toggle and a "switching" sensor, so a dashboard, automation or voice command can switch setups. It stays on your local network and is encrypted with a key you paste into Home Assistant. The [Home Assistant guide](docs/home-assistant.md) covers setup, a dashboard card and an automation that follows your TV.
- **Fits in:** follows Windows' light or dark theme and language, can start with Windows, and with hub setups, can apply the right one as soon as you sign in.

## Get it

Get DisplaySwitchr from the **[Microsoft Store](https://apps.microsoft.com/detail/9P1S2QJFXZFW)**. It installs and stays up to date automatically. To build it yourself instead, follow the [development guide](docs/development.md).

DisplaySwitchr collects no telemetry or crash reports.

### Requirements

- Windows 10 (22H2) or Windows 11, on x64 or ARM64.
- For automatic switching, a USB hub for the devices you move between places. Any hub works, and so does any other USB device you plug in and unplug. Not needed to switch from the tray or Home Assistant.
- For Home Assistant control, Home Assistant with its built-in ESPHome integration, on the same network.

## How it works

Switching starts as soon as you sign in to Windows; the sign-in screen keeps your last layout. A setup made with "Use current layout" puts each display back where it was recorded, rotation included. Without one, a display a setup turns back on returns the way Windows last arranged it alongside the same displays, so a monitor kept in portrait stays in portrait. Settings apply and save as soon as you change them.

On Windows 10, the tray icon may start among the hidden icons (the arrow next to the clock). Drag it onto the taskbar to keep it in view.

## Languages

DisplaySwitchr is available in English (United States and Canada), Spanish, French (France and Canada), German, Simplified Chinese, Brazilian Portuguese and Japanese. It follows Windows' language unless you pick one in Settings. Device and setup names are shown as they are.

## Developers

- [Development guide](docs/development.md): build, install, checks, and where the app stores data.
- [Agent instructions](AGENTS.md): architecture, behavior rules and conventions.

## License

Copyright (c) 2026 Dynamic Solutions. Licensed under the [PolyForm Noncommercial License 1.0.0](LICENSE), free for personal and other noncommercial use.
