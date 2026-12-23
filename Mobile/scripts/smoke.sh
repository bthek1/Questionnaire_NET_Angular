#!/usr/bin/env bash
# Installs the app on the running emulator or phone, starts it, and checks that the first screen
# shows and the app does not crash. Saves a screenshot. Used by CI and by hand.
#   Mobile/scripts/smoke.sh <apk>
set -euo pipefail
apk=$1
package=io.github.bthek1.inform
adb=${ANDROID_HOME:-$HOME/Android/Sdk}/platform-tools/adb
out=$(dirname "$0")/../test-results/screenshots
mkdir -p "$out"

"$adb" install -r "$apk" > /dev/null
"$adb" logcat -c
start=$(date +%s%N)
"$adb" shell monkey -p $package -c android.intent.category.LAUNCHER 1 > /dev/null 2>&1
for _ in $(seq 60); do
    "$adb" shell uiautomator dump /sdcard/ui.xml > /dev/null 2>&1 || true
    if "$adb" shell cat /sdcard/ui.xml 2>/dev/null | grep -q 'Check connection'; then
        echo "First screen shown in $(( ($(date +%s%N) - start) / 1000000 )) ms (cold start, debug build)."
        "$adb" exec-out screencap -p > "$out/smoke.png"
        if "$adb" logcat -d | grep -A5 "FATAL EXCEPTION" | grep -q $package; then
            echo "The app crashed:"; "$adb" logcat -d | grep -A20 "FATAL EXCEPTION"; exit 1
        fi
        exit 0
    fi
    sleep 1
done
echo "The first screen did not show in 60 s."
"$adb" exec-out screencap -p > "$out/smoke-failed.png" || true
"$adb" logcat -d | tail -50
exit 1
