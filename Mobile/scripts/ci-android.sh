#!/usr/bin/env bash
# Both kinds of checks on CI's emulator. The Appium tests also run after a failed adb check, so that
# one run shows everything that is wrong. When the emulator itself disappears (seen on 2026-12-26: every
# adb connection closed at once), the Appium tests run once more. A failed test on an emulator that is
# still there is never repeated.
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

boot() { timeout 10 adb shell cat /proc/sys/kernel/random/boot_id 2> /dev/null; }
before=$(boot)
if ! Mobile/scripts/appium.sh -s; then
    after=$(boot)
    if [ -n "$after" ] && [ "$after" = "$before" ]; then
        status=1
    else
        echo "::warning::The emulator disappeared during the Appium tests (boot id '$before', now '$after')."
        adb devices -l
        free -m
        pgrep -af qemu-system | cut -c1-120
        cp "$results/appium.log" "$results/appium-first.log"
        # shellcheck disable=SC2016
        if timeout 180 adb wait-for-device shell 'while [ "$(getprop sys.boot_completed)" != 1 ]; do sleep 1; done'; then
            Mobile/scripts/appium.sh -s || status=1
        else
            echo "::error::The emulator did not come back in 3 minutes."
            status=1
        fi
    fi
fi
exit $status
