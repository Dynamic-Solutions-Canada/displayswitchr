# Once-per-session setup hook for windows-build-tools' vm/app-test/capture-locales.sh (sourced there,
# with the app_test_* helpers loaded). The app runs as a capture demo (store-assets/README.md): its
# displays, audio devices and hub come from a fixture shots.ps1 writes, so the session needs no extra
# hardware, only the driver's default one.
# Installs the Windows App Runtime and the newest dev package built from this repo
# (.artifacts/windows-build, or CAPTURE_MSIX), and the capture scripts into C:\apptest\capture. Stops
# the run (return 1), listing every problem at once, unless:
#   - the installed package is signed with the shared development certificate, the only build that
#     reads the capture demo's fixture;
#   - the session has an HD Audio device, whose description in each language names the demo's audio
#     devices (shots.ps1, Get-WindowsNames).
here="$(dirname "${BASH_SOURCE[0]}")"
msix="${CAPTURE_MSIX:-$(ls -t .artifacts/windows-build/*/artifacts/*-x64.msix | head -1)}"
# The shared development certificate's publisher (winui-app-kit's CaptureDemo.DevPublisher).
dev_publisher='CN=C21E6CEF-D0D1-4497-93F9-3718D054DA0E'
problems=()
log "package $(basename "$msix")"

app_test_put_runtime
app_test_put "$msix" app.msix
app_test_run '& C:\apptest\install-package.ps1 -Msix C:\apptest\app.msix' | tr -d '\r' | tail -2

publisher="$(app_test_ssh "powershell -NoProfile -Command \"(Get-AppxPackage '*HubDisplaySwitch*' | Select-Object -First 1).Publisher\"" | tr -d '\r')"
log "installed publisher: $publisher"
[[ "$publisher" == "$dev_publisher" ]] || problems+=("the installed package's publisher is '$publisher', not the shared development certificate's; build it with npm run package:desktop:dev")

audio="$(app_test_ssh "powershell -NoProfile -Command \"@(Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | Where-Object { \$_.InstanceId -like 'HDAUDIO\\FUNC_01*' }).Count\"" | tr -d '\r')"
log "HD Audio devices: $audio"
[[ "$audio" -ge 1 ]] 2>/dev/null || problems+=("no HD Audio device, whose description names the demo's audio devices")

# The capture scripts; each language's fixture is copied by capture-locale.sh.
app_test_ssh 'if not exist C:\apptest\capture\fixtures mkdir C:\apptest\capture\fixtures'
for f in shots.ps1 settings.base.json demo-hardware.json windows-strings.ps1; do
    app_test_put "$here/$f" "capture/$f"
done

if (( ${#problems[@]} )); then
    for p in "${problems[@]}"; do
        log "setup: $p"
    done
    return 1
fi
