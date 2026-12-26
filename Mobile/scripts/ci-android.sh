#!/usr/bin/env bash
# Both kinds of checks on CI's emulator. The Appium tests also run after a failed adb check, so that
# one run shows everything that is wrong. When the emulator disappears or Android's system process
# restarts (both seen on 2026-12-26), the Appium tests run once more. Any other failure is never repeated.
#   Mobile/scripts/ci-android.sh <apk>
cd "$(dirname "$0")/../.." || exit
results=Mobile/test-results
mkdir -p "$results"
status=0

# logcat ends when the connection does: this follows the emulator when it comes back.
(while true; do timeout 60 adb wait-for-device && adb logcat -v time; echo "--- connection lost $(date -u +%T)"; sleep 1; done) \
    > "$results/logcat.log" 2>&1 &
logcat=$!
trap 'kill $logcat 2> /dev/null; pkill -P $logcat 2> /dev/null' EXIT
adb shell head -3 /proc/meminfo

python3 Mobile/scripts/device.py "$1" --server http://10.0.2.2:4200 --live || status=1

# Changes when the emulator boots again, and when Android restarts its system process.
boot() { timeout 10 adb shell 'cat /proc/sys/kernel/random/boot_id && pidof system_server' 2> /dev/null | tr '\r\n' '  '; }
before=$(boot)
if ! Mobile/scripts/appium.sh -s; then
    after=$(boot)
    if [ -n "$after" ] && [ "$after" = "$before" ]; then
        status=1
    else
        echo "::warning::The emulator or Android's system process restarted during the Appium tests (boot and process id '$before', now '$after')."
        adb devices -l
        free -m
        pgrep -af qemu-system | cut -c1-120
        cp "$results/appium.log" "$results/appium-first.log"
        # sys.boot_completed can still be 1 from before the restart, so this asks the services themselves.
        if timeout 180 adb wait-for-device shell 'until pm path android && cmd activity get-current-user; do sleep 1; done > /dev/null 2>&1; sleep 20'; then
            Mobile/scripts/appium.sh -s || status=1
        else
            echo "::error::The emulator did not come back in 3 minutes."
            status=1
        fi
    fi
fi
exit $status
