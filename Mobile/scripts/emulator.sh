#!/usr/bin/env bash
# Starts the emulator of `Mobile/scripts/setup.sh` without a window, waits until Android has booted,
# and stops it when this script ends (Ctrl+C). Watch it from a laptop with scrcpy: Docs/mobile.md.
set -euo pipefail
android_home=${ANDROID_HOME:-$HOME/Android/Sdk}
avd=${1:-inform-api36}
if [ ! -e /dev/kvm ]; then
    echo "/dev/kvm is missing: pass it into this machine first (Docs/mobile.md)."
    exit 1
fi
if [ ! -w /dev/kvm ]; then
    echo "No access to /dev/kvm: add yourself to its group ($(stat -c %G /dev/kvm)), then log in again."
    exit 1
fi
adb=$android_home/platform-tools/adb
# No GPU here: the screen is drawn in software. No snapshot: every start is a clean boot.
"$android_home/emulator/emulator" -avd "$avd" -no-window -no-audio -no-boot-anim \
    -gpu swiftshader_indirect -no-snapshot-save -memory 3072 -cores 2 > /tmp/emulator-$avd.log 2>&1 &
pid=$!
trap 'kill $pid 2>/dev/null || true' EXIT INT TERM
start=$(date +%s)
"$adb" wait-for-device
until [ "$("$adb" shell getprop sys.boot_completed 2>/dev/null | tr -d '\r')" = 1 ]; do
    kill -0 $pid 2>/dev/null || { echo "The emulator stopped: /tmp/emulator-$avd.log"; exit 1; }
    [ $(( $(date +%s) - start )) -lt 300 ] || { echo "No boot in 5 minutes: /tmp/emulator-$avd.log"; exit 1; }
    sleep 2
done
echo "Emulator $avd booted in $(( $(date +%s) - start )) s. Ctrl+C stops it."
wait $pid
