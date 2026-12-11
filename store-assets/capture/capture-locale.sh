# Per-language capture hook for windows-build-tools' vm/app-test/capture-locales.sh (run in a fresh
# bash with set -Eeuo pipefail and the app_test_* helpers, with LOCALE and CAPTURE_OUT set,
# after the language switch, restart and 200% prepare).
# The app runs as a capture demo, so switching never changes the guest's screen and each language
# starts clean: shots.ps1's base phase stops the app, writes this locale's demo fixture and settings,
# and starts it again on the Desk setup with the demo's hub out. The popup phase plugs the demo's hub
# in (from the desktop session, where the app's trigger lives) and captures the switch to the TV; the
# setup phase runs once the switch is done. Every file of the locale is copied to
# "$CAPTURE_OUT/$LOCALE", popup frames included, and the language fails unless every shot arrived.
# log is the driver's own function.
set -e
here="$(dirname "${BASH_SOURCE[0]}")"

# Run one PowerShell line in the desktop session (app_test_run) and print the last $2 lines of its
# output. Fails when the script threw or timed out: run-interactive.ps1 reports both as output lines,
# not as an exit status.
guest_run() {
    local out
    out="$(app_test_run "$1" | tr -d '\r')"
    tail -n "${2:-5}" <<<"$out"
    ! grep -q -E '^(ERROR: |TIMEOUT after )' <<<"$out"
}

# The captures. Without the popup there was no switch, so the language stops there.
app_test_put "$here/fixtures/$LOCALE.json" "capture/fixtures/$LOCALE.json"
guest_run "& C:\\apptest\\capture\\shots.ps1 -Locale $LOCALE -Phase base"
guest_run "& C:\\apptest\\capture\\shots.ps1 -Locale $LOCALE -Phase popup" 3
# The switch finishes in a few seconds; its quiet re-checks run on for up to 30.
sleep 20
guest_run "& C:\\apptest\\capture\\shots.ps1 -Locale $LOCALE -Phase setup"

# Everything the locale's phases wrote: the shots, their sidecars and element dumps, every popup
# frame (the best one is chosen by eye) and shots.txt. Then check every shot arrived.
app_test_get "out/$LOCALE/*" "$CAPTURE_OUT/$LOCALE/"
missing=()
for name in 00-flyout-dark 01-setup-dark 03-general-dark; do
    for ext in png json; do
        [[ -f "$CAPTURE_OUT/$LOCALE/$name.$ext" ]] || missing+=("$name.$ext")
    done
done
compgen -G "$CAPTURE_OUT/$LOCALE/02-popup-dark-f*.png" >/dev/null || missing+=("02-popup-dark-f*.png")
if (( ${#missing[@]} )); then
    log "$LOCALE: missing ${missing[*]}"
    exit 1
fi
