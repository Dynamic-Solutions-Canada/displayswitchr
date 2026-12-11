<#
DisplaySwitchr Store captures, one listing locale per run (ASCII only; the guest's Windows PowerShell
5.1 reads a file without a byte order mark as ANSI).

Run in the guest's desktop session with the windows-build-tools app-test helpers, after
screenshot-desktop.ps1 -Mode Prepare, with this folder copied to C:\apptest\capture and Windows already in
the locale's display language. app_test_ui passes no arguments, so run it through app_test_run, which
does: app_test_run '& C:\apptest\capture\shots.ps1 -Locale de-DE -Phase base' (store-assets/README.md,
"Localized captures", has every step). One run captures one locale: every language shares one throwaway
session, and capture-locale.sh runs the three phases once per language, after windows-build-tools'
capture-locales.sh has switched Windows' display language and restarted the guest. Each phase saves its
captures to C:\apptest\out\<Locale>\, named as in store-assets/manifest.json:

  base   writes the locale's capture demo fixture and synthetic settings, starts the app, and captures
         the tray flyout (00-flyout-dark) and the Settings page (03-general-dark)
  popup  plugs in the demo's hub (its named event), which makes the app switch to the TV, and captures
         the switching popup as a burst of frames (02-popup-dark-f<n>); keep the one that shows the
         spinner and the full text
  setup  once the switch to the TV is done: captures the TV setup's page (01-setup-dark)

The app runs as a capture demo (store-assets/README.md): its displays, audio devices and hub come from
capture-demo.json in its data folder, which only a build signed with the shared development certificate
reads. Switching changes only that fake hardware, never the guest's own screen.

Every element is found by its automation ID, the app's own window title or the tray tooltip's app name,
never by translated text, so the same script captures every language. Lengths are written in logical
pixels (the 1920 x 1080 desktop) and multiplied by the display scale, because UI Automation, the cursor
and the window helpers all work in physical pixels.

The capture phases ran on the VM at 200% in every listing locale (November 26, 2026), before the capture
demo; with the demo they have not run yet (December 11, 2026). The setup phase scrolls until the
playback device is in view, so a longer translation moves the page rather than hiding the row.
#>
param(
    # The listing locale to capture, such as de-DE: picks fixtures\<Locale>.json and the output folder.
    [Parameter(Mandatory)] [string]$Locale,

    [Parameter(Mandatory)] [ValidateSet('base', 'popup', 'setup')] [string]$Phase,

    # The display scale the guest runs at, in percent. Store captures use 200 (3840 x 2160).
    [ValidateSet(100, 200)] [int]$DisplayScale = 200
)
$ErrorActionPreference = 'Stop'
. C:\apptest\ui-lib.ps1
. (Join-Path $PSScriptRoot 'windows-strings.ps1')

# This script's folder: settings.base.json, demo-hardware.json and fixtures\ sit beside it, as in the repo.
$here = $PSScriptRoot
$outDir = Join-Path $UiOut $Locale
New-Item $outDir -ItemType Directory -Force | Out-Null
$log = Join-Path $outDir 'shots.txt'

<# Append a timestamped line to this locale's log. #>
function Note([string]$Message) {
    Add-Content $log "$(Get-Date -Format HH:mm:ss) [$Phase] $Message"
}

# Physical pixels per logical pixel.
$px = $DisplayScale / 100

<# A logical length or coordinate in physical pixels. #>
function P([double]$Logical) {
    [int]($Logical * $px)
}

# The helpers gained Find-ById for the localized captures; keep the script usable with an older copy.
if (-not (Get-Command Find-ById -ErrorAction SilentlyContinue)) {
    function Find-ById($Element, [string]$AutomationId, [string]$Type = $null) {
        $cond = New-Object System.Windows.Automation.PropertyCondition($UiA::AutomationIdProperty, $AutomationId)
        $Element.FindAll('Descendants', $cond) |
            Where-Object { -not $Type -or $_.Current.ControlType.ProgrammaticName -eq "ControlType.$Type" } |
            Select-Object -First 1
    }
}

# ---- The app and its synthetic data ------------------------------------------------------------------

# The dev and Store packages have different identity names; both contain HubDisplaySwitch.
$pkg = Get-AppxPackage '*HubDisplaySwitch*' | Select-Object -First 1
if (-not $pkg) { throw 'DisplaySwitchr is not installed' }
$app = "shell:AppsFolder\$($pkg.PackageFamilyName)!App"
$dataDir = Join-Path $env:LOCALAPPDATA "Packages\$($pkg.PackageFamilyName)\LocalCache\Roaming\HubDisplaySwitch"

# The setup ids are fixed in settings.base.json; the setup page is selected by id, not by its name.
$tvSetupId = '7d1e4b0c2f9a4e6b8c3d5a1f0e2b4c6d'

# The demo's plug trigger (DemoPlugTrigger in the app), in the desktop session's namespace. It exists
# only while the app runs as a capture demo.
$plugEventName = 'Local\HubDisplaySwitch.CaptureDemo.Plug'

<#
The names Windows gives the demo's devices, in $Language, keyed by their English names in
demo-hardware.json. Windows names a device once, in the language it was installed in (English on the
VM), so a PC set up in Japanese shows Japanese names where the VM shows English ones. They are read from
Windows' own driver strings for that language (windows-strings.ps1); nothing is translated by hand:

- the hub: usbhub3.inf's description of a USB 2.0 hub, the string the virtual hub had on the VM;
- the speakers: ks.inf's name for a speaker pin, which Windows gives a playback endpoint;
- the audio device in brackets: the description of the session's own HD Audio device.
#>
function Get-WindowsNames([string]$Language) {
    $hdAudio = Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue |
        Where-Object { $_.InstanceId -like 'HDAUDIO\FUNC_01*' } |
        Select-Object -First 1
    if (-not $hdAudio) { throw 'no HD Audio device in this session: its description names the audio devices' }

    $speakers = Get-InfString 'ks.inf' 'Pin.Speaker' $Language
    if (-not $speakers) { throw "no $Language name for speakers in ks.inf" }

    @{
        'Generic USB Hub'              = Resolve-DeviceText '@usbhub3.inf,%usbhub3.usb20hubdesc%;Generic USB Hub' $Language
        'Speakers'                     = $speakers
        'High Definition Audio Device' = Resolve-DeviceText (Get-DeviceDescReference $hdAudio.InstanceId) $Language
    }
}

<# $Text with every English Windows name in $Names replaced by its name in the display language. #>
function Convert-WindowsNames([string]$Text, [hashtable]$Names) {
    foreach ($english in $Names.Keys) {
        $Text = $Text.Replace($english, $Names[$english])
    }
    $Text
}

<#
Write this locale's capture demo fixture and the app's settings.json, as a user of that language would
have them:

- demo-hardware.json gives the demo's displays (their EDID names are the same in every language), audio
  endpoints and hub, with the ids settings.base.json's setups use; the names Windows gives a device are
  put into the display language (Get-WindowsNames) and written as capture-demo.json;
- settings.base.json gives the setups' ids, glyphs, options and devices, with each setup's playback
  device and hub named as the fixture now names them;
- the locale's fixture gives the setup names, the synthetic text a user typed.

The app's language is left at "Use system setting", which is what the Settings shot's alt text
describes and what a new user has; Windows' display language must already be the locale's, and the
script stops when it is not, so the app cannot silently fall back to another language.
#>
function Write-LocaleData {
    $utf8 = New-Object Text.UTF8Encoding $false
    $settings = [IO.File]::ReadAllText((Join-Path $here 'settings.base.json'), $utf8) | ConvertFrom-Json
    $demo = [IO.File]::ReadAllText((Join-Path $here 'demo-hardware.json'), $utf8) | ConvertFrom-Json
    $fixture = [IO.File]::ReadAllText((Join-Path $here "fixtures\$Locale.json"), $utf8) | ConvertFrom-Json
    $windowsLanguage = Get-DisplayLanguage
    if ($windowsLanguage -ne $fixture.language) {
        throw "Windows is in $windowsLanguage, not $($fixture.language); switch it first (app_test_language)"
    }

    # The demo's devices, named as Windows names them in this language.
    $names = Get-WindowsNames $windowsLanguage
    foreach ($endpoint in $demo.Audio) {
        $endpoint.Name = Convert-WindowsNames $endpoint.Name $names
    }
    $demo.Hub.Name = Convert-WindowsNames $demo.Hub.Name $names

    # Empty is the app's "Use system setting", so the app follows Windows' language.
    $settings.Language = ''

    foreach ($setup in $settings.Setups) {
        # The setup names, from the fixture.
        $name = $fixture.setupNames.$($setup.Id)
        if (-not $name) { throw "fixtures\$Locale.json has no name for setup $($setup.Id)" }
        $setup.Name = $name

        # The playback device and hub, as the demo names them.
        $endpoint = $demo.Audio | Where-Object { $_.Id -eq $setup.AudioId } | Select-Object -First 1
        if (-not $endpoint) { throw "demo-hardware.json has no audio endpoint $($setup.AudioId)" }
        $setup.AudioName = $endpoint.Name
        foreach ($hub in $setup.Hubs) {
            $hub.Name = $demo.Hub.Name
        }
    }

    New-Item $dataDir -ItemType Directory -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $dataDir 'capture-demo.json'), ($demo | ConvertTo-Json -Depth 6), $utf8)
    [IO.File]::WriteAllText((Join-Path $dataDir 'settings.json'), ($settings | ConvertTo-Json -Depth 6), $utf8)
    Note "settings written: language $($settings.Language), setups $(($settings.Setups | ForEach-Object Name) -join ', ')"
    Note "demo devices: audio $(($demo.Audio | ForEach-Object Name) -join ', '); hub '$($demo.Hub.Name)'"
}

<#
Wait up to $Seconds for the app's demo plug trigger, which exists only once the app has started as a
capture demo. Throws when it never appears: the package is not signed with the shared development
certificate, or the app could not read capture-demo.json (its log says which).
#>
function Wait-CaptureDemo([int]$Seconds = 30) {
    $trigger = $null
    for ($i = 0; $i -lt $Seconds; $i++) {
        if ([System.Threading.EventWaitHandle]::TryOpenExisting($plugEventName, [ref]$trigger)) {
            $trigger.Dispose()
            Note 'capture demo is on'
            return
        }
        Start-Sleep -Seconds 1
    }
    throw "the app is not running as a capture demo (no $plugEventName): is the package signed with the shared development certificate, and did it read capture-demo.json?"
}

# ---- Screen size -------------------------------------------------------------------------------------

<#
Check that this process sees physical pixels at the expected scale. A process that is not DPI aware
sees a virtualized 1920 x 1080 screen, and every click and window size here would be off by the scale.
#>
function Assert-Scale {
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    if ($bounds.Width -ne (P 1920)) {
        throw "The screen reads $($bounds.Width) wide, expected $(P 1920) at $DisplayScale%: set the scale first, or the process is not DPI aware"
    }
}

# ---- Windows and input -------------------------------------------------------------------------------

<# The app's top-level windows that are on the screen (the popup is parked off-screen between uses). #>
function Get-VisibleWindows {
    $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    Get-AppWindows HubDisplaySwitch | Where-Object {
        $r = $_.Current.BoundingRectangle
        $r.Width -gt 0 -and $r.X -ge 0 -and $r.Y -ge 0 -and $r.X -lt $screen.Width -and $r.Y -lt $screen.Height
    }
}

<# The settings window if it is on the screen: the only app window wider than 600 logical pixels. #>
function Get-SettingsWindow {
    Get-VisibleWindows | Where-Object { $_.Current.BoundingRectangle.Width -gt (P 600) } | Select-Object -First 1
}

<# Move the pointer to the top right corner, away from anything with a hover state. #>
function Park-Pointer {
    [UiNative]::SetCursorPos((P 1900), (P 20)) | Out-Null
    Start-Sleep -Milliseconds 500
}

<# Press and release one virtual key. #>
function Send-Key([byte]$VirtualKey) {
    [UiNative]::keybd_event($VirtualKey, 0, 0, [UIntPtr]::Zero)
    [UiNative]::keybd_event($VirtualKey, 0, 2, [UIntPtr]::Zero)
}

<# Turn the mouse wheel by $Delta (120 is one notch; positive scrolls up), then pause. #>
function Send-Wheel([int]$Delta, [int]$PauseMs = 200) {
    [UiNative]::mouse_event(0x0800, 0, 0, [uint32][BitConverter]::ToUInt32([BitConverter]::GetBytes([int]$Delta), 0), [UIntPtr]::Zero)
    Start-Sleep -Milliseconds $PauseMs
}

<#
Clear the keyboard focus rectangle that automation leaves, with a plain click on blank page space to
the right of a section heading (found by its automation ID); nothing there reacts to a click.
#>
function Clear-Focus($Window, [string]$HeadingId) {
    $heading = Find-ById $Window $HeadingId
    if (-not $heading) { throw "no heading $HeadingId" }
    $r = $heading.Current.BoundingRectangle
    if ($r.IsEmpty -or [double]::IsInfinity($r.X) -or [double]::IsNaN($r.X)) {
        # Scrolled out of view (UI Automation gives it no rectangle): click blank space near the
        # window's right edge, level with the top of the visible page, instead.
        $w = $Window.Current.BoundingRectangle
        Note "heading $HeadingId is out of view; clearing focus at the window's right edge"
        [UiNative]::SetCursorPos([int]($w.Right - (P 40)), [int]($w.Y + (P 120))) | Out-Null
    }
    else {
        # Right of the heading, but inside the window: section headings stretch across the page, so
        # 300 px past one's end lands on the desktop at 200%, which leaves the focus rectangle showing.
        $w = $Window.Current.BoundingRectangle
        $x = [Math]::Min($r.X + $r.Width + (P 300), $w.Right - (P 40))
        [UiNative]::SetCursorPos([int]$x, [int]($r.Y + $r.Height / 2)) | Out-Null
    }
    Start-Sleep -Milliseconds 200
    [UiNative]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
    [UiNative]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 500
}

<# Open the settings window (a second launch hands "show settings" to the running copy), centred. #>
function Open-Settings {
    Start-Process $app
    $win = $null
    for ($i = 0; $i -lt 20 -and -not $win; $i++) {
        Start-Sleep -Seconds 1
        $win = Get-SettingsWindow
    }
    if (-not $win) { throw 'no settings window' }
    Start-Sleep -Seconds 2
    Set-WindowCentered $win (P 1100) (P 700)
    Set-WindowActive $win
    $win
}

<# Select a navigation item by its automation ID, through its selection pattern or a click. #>
function Select-Nav($Window, [string]$AutomationId) {
    $item = Find-ById $Window $AutomationId
    if (-not $item) { throw "no nav item $AutomationId" }
    try {
        $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    }
    catch {
        Invoke-Click $item
    }
    Start-Sleep -Seconds 3
}

<# Save a capture under this locale's folder, and log the window's frame. #>
function Save-LocaleCapture([string]$Name, $Window) {
    Save-DesktopCapture "$Locale\$Name" $Window | Out-Null
    $f = Get-WindowFrame $Window
    Note "$Name frame $($f.X),$($f.Y) $($f.Width)x$($f.Height)"
}

<#
The Playback (output) box on the setup page: the first combo box below the Audio heading (found by its
automation ID), or $null while either is scrolled out of view. Its own name is translated text.
#>
function Get-PlaybackBox($Window) {
    $header = Find-ById $Window 'AudioHeader'
    if (-not $header) { return $null }
    $top = $header.Current.BoundingRectangle.Y
    if ($header.Current.IsOffscreen -or [double]::IsInfinity($top)) { return $null }
    $combo = New-Object System.Windows.Automation.PropertyCondition($UiA::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)
    $Window.FindAll('Descendants', $combo) |
        Where-Object { -not $_.Current.IsOffscreen -and $_.Current.BoundingRectangle.Y -gt $top } |
        Sort-Object { $_.Current.BoundingRectangle.Y } |
        Select-Object -First 1
}

# ---- Phases ------------------------------------------------------------------------------------------

switch ($Phase) {
    'base' {
        Set-Content $log "shots $Locale $(Get-Date -Format o)"
        Get-Process HubDisplaySwitch -ErrorAction SilentlyContinue | Stop-Process -Force
        Start-Sleep -Seconds 2
        Write-LocaleData

        # Show the tray icon in the notification area rather than the overflow.
        Get-ChildItem 'HKCU:\Control Panel\NotifyIconSettings' | ForEach-Object {
            $p = Get-ItemProperty $_.PSPath
            if ($p.ExecutablePath -like '*HubDisplaySwitch*') {
                Set-ItemProperty $_.PSPath IsPromoted 1
                Note "promoted $($_.PSChildName)"
            }
        }

        Start-Process $app
        # The Desk setup is in place in the demo, so the start switches nothing. The demo is on before the
        # tray icon exists (it starts with the settings), so wait for the icon as well.
        Wait-CaptureDemo
        for ($i = 0; $i -lt 30 -and -not (Find-TrayIcon 'DisplaySwitchr'); $i++) {
            Start-Sleep -Seconds 1
        }
        Start-Sleep -Seconds 3
        Assert-Scale

        # Close any settings window, so the flyout capture shows only the desktop and the flyout.
        $open = Get-SettingsWindow
        if ($open) {
            Note 'closed a settings window'
            $open.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
        }
        Start-Sleep -Seconds 2

        # 00: the tray flyout. The tooltip starts with the app's name in every language.
        $icon = Find-TrayIcon 'DisplaySwitchr'
        if (-not $icon) { throw 'no tray icon' }
        Note "tray icon: $($icon.Current.Name)"
        Invoke-Click $icon
        Start-Sleep -Seconds 3
        $fly = Get-VisibleWindows | Select-Object -First 1
        if (-not $fly) { throw 'no flyout' }
        Park-Pointer
        Save-LocaleCapture '00-flyout-dark' $fly
        Send-Key 0x1B   # Esc closes the flyout
        Start-Sleep -Seconds 2

        # 03: Settings (the General page). The built-in item's ID comes from WinUI's NavigationView.
        $win = Open-Settings
        Select-Nav $win 'SettingsItem'
        Clear-Focus $win 'BehaviourHeader'
        Park-Pointer
        Save-LocaleCapture '03-general-dark' $win
        $win.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
        Start-Sleep -Seconds 2
    }

    'popup' {
        # The popup window always exists (parked off-screen between uses), so it counts as shown only
        # while its frame is on the screen. Its title is the app's name, which is not translated.
        function Get-ShownPopup {
            $w = Get-AppWindows HubDisplaySwitch | Where-Object { $_.Current.Name -eq 'DisplaySwitchr Popup' } | Select-Object -First 1
            if (-not $w) { return $null }
            $f = Get-WindowFrame $w
            $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
            if ($f.X -ge 0 -and $f.Y -ge 0 -and $f.X + $f.Width -le $screen.Width -and $f.Y + $f.Height -le $screen.Height) {
                return $w
            }
            return $null
        }

        Assert-Scale
        Park-Pointer

        # Plug in the demo's hub: the app sees a hub connect and switches to the TV setup.
        $trigger = $null
        if (-not [System.Threading.EventWaitHandle]::TryOpenExisting($plugEventName, [ref]$trigger)) {
            throw "the app is not running as a capture demo (no $plugEventName); run the base phase first"
        }
        $trigger.Set() | Out-Null
        $trigger.Dispose()
        Note 'plugged in the demo hub; waiting for the popup'
        $osd = $null
        for ($i = 0; $i -lt 300 -and -not $osd; $i++) {
            Start-Sleep -Milliseconds 100
            $osd = Get-ShownPopup
        }
        if (-not $osd) { throw 'no popup shown within 30 s' }

        # The popup never activates by design (WS_EX_NOACTIVATE), so skip the helper's activation step.
        function Set-WindowActive($Window, [int]$Attempts = 5) { }

        # A burst of frames while the switch runs (a few seconds); the best one is kept by eye.
        $n = 0
        $missing = 0
        while ($n -lt 30 -and $missing -lt 8) {
            $osd = Get-ShownPopup
            if (-not $osd) {
                $missing++
                Start-Sleep -Milliseconds 300
                continue
            }
            $missing = 0
            $n++
            try {
                Save-LocaleCapture "02-popup-dark-f$n" $osd
            }
            catch {
                Note "f$n failed: $_"
            }
            # As many frames as the switch allows: the progress ring is an animated arc, and the host
            # keeps the frame where it is drawn largest.
            Start-Sleep -Milliseconds 50
        }
        Note "captured $n frames"
    }

    'setup' {
        # Dismiss anything a previous run left open (Esc cancels a dialog), then close the window.
        Send-Key 0x1B
        Start-Sleep -Seconds 1
        $open = Get-SettingsWindow
        if ($open) { $open.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() }
        Start-Sleep -Seconds 2

        Assert-Scale
        $win = Open-Settings
        Select-Nav $win "SetupNavItem_$tvSetupId"

        # Scroll to the top, then down in small steps until the playback device (named in the alt
        # text) sits just inside the window's bottom edge: the layout map, the displays and the
        # playback device are all in view, and the Switching section (with the hub) is below the
        # frame. Anchored on the playback box, because translated captions wrap to different heights.
        $b = $win.Current.BoundingRectangle
        [UiNative]::SetCursorPos([int]($b.X + (P 1000)), [int]($b.Y + (P 400))) | Out-Null
        for ($i = 0; $i -lt 20; $i++) { Send-Wheel 120 }
        Start-Sleep -Seconds 1

        # Just inside the frame: the Recording box's label, 12 px below, stays out of view.
        $limit = $b.Bottom - (P 10)
        $playback = $null
        for ($i = 0; $i -lt 60; $i++) {
            $playback = Get-PlaybackBox $win
            if ($playback -and $playback.Current.BoundingRectangle.Bottom -le $limit) { break }
            $gap = if ($playback) { $playback.Current.BoundingRectangle.Bottom - $limit } else { [double]::PositiveInfinity }
            # Coarse, then finer as the box nears the edge, so it stops within a few pixels of it and
            # the Recording box's label below stays hidden.
            if ($gap -gt (P 100)) { Send-Wheel -120 700 }
            elseif ($gap -gt (P 30)) { Send-Wheel -20 500 }
            else { Send-Wheel -10 500 }
        }
        if (-not $playback) { throw 'the playback device never came into view' }

        # The layout map (named in the alt text) must be in view too; a long translation that pushes it
        # under the title bar is reported for a look rather than failing the shot.
        $map = Find-ById $win 'ArrangementMap'
        if (-not $map) { throw 'the layout map is missing: is the TV setup captured in settings.base.json?' }
        $mapY = $map.Current.BoundingRectangle.Y
        Note "playback bottom $($playback.Current.BoundingRectangle.Bottom), limit $limit; layout map y $mapY, window y $($b.Y)"
        if ([double]::IsInfinity($mapY) -or $mapY -lt $b.Y + (P 48)) { Note 'WARNING: the layout map is partly under the title bar' }

        Clear-Focus $win 'AudioHeader'
        Park-Pointer
        # The scroll bar shows after any scroll or click inside the page and fades a few seconds
        # later; wait it out so no locale's shot shows it.
        Start-Sleep -Seconds 6
        Save-LocaleCapture '01-setup-dark' $win
    }
}
Note 'done'
