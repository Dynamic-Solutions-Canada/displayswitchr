> **Read when:** adding or changing any window, page, flyout, setup tile, popup, dialog or card.
> **Governs:** `HubDisplaySwitch/**/*.xaml`, `HubDisplaySwitch/**/*.xaml.cs`, `HubDisplaySwitch/Windows/**`, `HubDisplaySwitch/Pages/**`, `HubDisplaySwitch/App.xaml`

# UI conventions

This app's own interface conventions. The shared family rules are in the standards' [ui.md](https://github.com/Dynamic-Solutions-Canada/app-standards/blob/main/standards/ui.md) and [tray.md](https://github.com/Dynamic-Solutions-Canada/app-standards/blob/main/standards/tray.md); this file records only what is specific to this app.

## Settings window and pages

- `SettingsWindow` hosts the kit's `SettingsShell` (UI-1, UI-2): its title bar, navigation (a 240-wide pane from 860 epx, an icon rail below), the built-in Settings item and the fixed footer ("Our other apps", then About). The window only fills `MenuItems`, in code, through `RebuildSetupItems`: a "Setups" header, one item per setup (its name and glyph, tagged with the setup id), then "Add setup", an action item (`SelectsOnInvoked="False"`) that the shell reports through `ActionInvoked` and never selects.
- Renaming a setup or changing its icon updates its menu item in place (`UpdateSetupItem`); only adding or deleting a setup rebuilds the menu, so the open page is kept.
- Every page is `ScrollViewer` then `StackPanel Style="{StaticResource PageContentStyle}"`, a `PageTitleStyle` title, then sections. A section is a `SectionHeaderStyle` heading (`FirstSectionHeaderStyle` for the first one under the title or the setup header row) above a `CardBorderStyle` card. These styles come from winui-app-kit's shared XAML (merged in `App.xaml`); never write page padding, card brushes or header margins inline.
- The Settings page uses the kit's `StartupSetting`, `LanguageSetting` and `ThemeSetting` rows and saves what they report; app-specific controls sit in the same cards with their own `Header`. After an unreadable settings file, the kit's `SettingsResetNotice` sits under the title. The General page's sections run Behaviour, Keyboard shortcuts, Home Assistant, Appearance, Reset: the app's own settings first, then the kit's Home Assistant row in its own card (where every app puts it, after the app's settings and before Appearance), then the kit's shared rows. A keyboard shortcut is the kit's `ShortcutRecorder` with the app's label to its left in a two-column grid (label, recorder), as on the Keyboard shortcuts card and a setup's Switching card; the note about what the shortcuts do, or that another app holds one, is a caption under the switch.
- About is the kit's `AboutPage`, filled from `AboutContent.Create()`; never build an app About page or restyle its cards. Product-specific cards go in `AboutInfo.ExtraCards`.
- The footer items and the built-in Settings item use the kit's labels (`kit.nav.other-apps`, `kit.nav.about`, `kit.settings.title`).
- The setup page replaces the title with a header row: a 56 px icon button (opens the glyph picker flyout), the name `TextBox` in 24 px semibold, and Delete on the right.
- The setup page's sections run Displays, Audio, USB hubs, Switching (what it does first, then when it applies), then "Switch to this setup now".
- A setup's Displays card holds, in order: its caption, the layout map (`Controls/LayoutMap`, a read-only drawing of the captured arrangement: each display a box at its rotated shape, scaled to fit, the main one in `AccentFillColorDefaultBrush` with `TextOnAccentFillColorPrimaryBrush` text, the others on `ControlFillColorDefaultBrush`, all with a `CardStrokeColorDefaultBrush` border) or, without an arrangement, a caption saying Windows decides, then the display rows, the Mirror switch, and "Use current layout" with a caption under it saying what it replaces.
- A list built in code (a setup's hubs) uses `Classes/ListRow` for each row and `Classes/EmptyState` when there is none; a hub's row text is `Classes/HubInfo`: its name, the devices last seen in it, then its status and model as a caption.
- A hub is chosen in `Pages/HubPickerDialog`, by the devices people know: a multiple-selection list with one item per hub (`Classes/UsbChoiceItem`: name, then a caption line per device, "name · what it does"), a USB icon before each name, nested hubs indented under the one they are in and joined to it by tree lines (`ControlStrongStrokeColorDefaultBrush`, drawn from `UsbTree.Positions`), and hubs the setup already has disabled and marked "Already added". Where hubs are turned off, ticking one ticks and locks the hubs in it, which go off with it. Empty hubs, and single devices where one will do, appear only after the link under the list. "Detect by unplugging…" is a button in the dialog, never beside "Add hubs…" on the page.
- The USB hubs card has one list. Each hub the setup lists has its rule in a `ComboBox` under its text ("Off while this setup is in use" or "Only on for this setup"), which the picker also asks for, so a hub never follows the wrong rule in between. Hubs that are off here because another setup keeps them come last, without controls, and name that setup.
- Before Windows shows an administrator prompt, the app says in its own `ConfirmDialog` why, what the prompt will be called and what it changes. If it is declined, nothing is added and a caption in the card says so.
- Settings controls sit inside the card with their own `Header` (`ToggleSwitch`, `ComboBox`); a note under a control, or under a radio option, is a `CaptionTextBlockStyle` text block in `TextFillColorSecondaryBrush`.
- Settings apply and save on change. There is no Save or Cancel button.
- A problem the user must fix in Windows itself (the Home Assistant card's warning while a network is Public) is a warning `InfoBar` inside the affected card, not closable, open only while the problem lasts, with one action button that opens the Windows Settings page where it is fixed. The app re-checks when its window is activated again, so the bar goes away once the user comes back.
- A yes/no question (delete a setup, reset settings) goes through the kit's `ConfirmDialog.ConfirmAsync` on the settings window, with the action named on the confirm button; it defaults to Cancel (UI-6). A picker that needs room (detect a hub) is a `ContentDialog` shown from the settings window. Neither is ever shown from the flyout or the popup.

## Tray flyout

- `SwitcherWindow` is three rows: a `BodyStrongTextBlockStyle` header with the Auto-switch / Paused toggle, the setup tiles (built in code), and a footer on `LayerOnAcrylicFillColorDefaultBrush` with a top `CardStrokeColorDefaultBrush` border holding the status line and the Settings button.
- A setup tile is one borderless, transparent button across the whole row: a 40 px round glyph badge (accent fill when active, subtle fill otherwise), name and a caption with the displays and short audio name, and a state label on the right (Active, Default, Hub connected, Hub not connected, or none). The active tile also gets the subtle fill background. Clicking a tile dismisses the flyout, then switches.
- The flyout is rebuilt from the engine state each time it opens and on a language change.

## Popup

- `OsdWindow` is one row: a 32 px column holding a `ProgressRing` while switching or a 24 px accent `FontIcon` when done, then a title (`BodyStrongTextBlockStyle`, 15 px) and a secondary caption, both single-line and trimmed. The kit's `OsdController` sizes it to the text between 320 and 640 wide and gives it its background; never set one on its root, or Windows 10 loses the theme-following solid background. It never takes focus: it is driven only through `OsdController` (set the content, then `Show(hold)`), which owns the click-through window, the fade and the parking, gives it acrylic and rounded corners on Windows 11 and a solid background with square corners on Windows 10, and re-centres it on the tray's `DisplayChanged` through `Reposition()`.

## Buttons

- Button content with an icon is `StackPanel Style="{StaticResource IconLabelStyle}"` holding a `FontIcon Style="{StaticResource ButtonGlyphStyle}"`, then the label.
- An icon-only button has both `l10n:Localize.ToolTip` and `l10n:Localize.Name` (its automation name).

## Text

- Visible text follows [localization.md](localization.md).
