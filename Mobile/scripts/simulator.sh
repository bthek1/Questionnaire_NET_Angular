#!/usr/bin/env bash
# Boots an iPhone simulator, installs the debug app and starts it (macOS with Xcode). Prints the
# simulator's id on the last line. Fails when the app does not stay open.
#   Mobile/scripts/simulator.sh [device]   default "iPhone 17"
set -euo pipefail
cd "$(dirname "$0")/.."
device=${1:-iPhone 17}
bundle=io.github.bthek1.inform
app=src/FormBuilder.Mobile/bin/Debug/net11.0-ios/iossimulator-arm64/FormBuilder.Mobile.app
shots=test-results/screenshots
mkdir -p "$shots"

# The newest iOS that has this device.
id=$(xcrun simctl list devices available -j | python3 -c '
import json, re, sys
found = [([int(n) for n in re.findall(r"\d+", runtime)], d["udid"])
         for runtime, devices in json.load(sys.stdin)["devices"].items() if ".iOS-" in runtime
         for d in devices if d["name"] == sys.argv[1]]
sys.exit(f"No simulator {sys.argv[1]!r}") if not found else print(max(found)[1])' "$device")
xcrun simctl bootstatus "$id" -b > /dev/null
xcrun simctl install "$id" "$app"
pid=$(xcrun simctl launch "$id" "$bundle" | sed 's/.*: //')
sleep 10
xcrun simctl io "$id" screenshot "$shots/ios-first-screen.png" >&2
# A simulator's app is a process of the Mac.
if ! kill -0 "$pid" 2> /dev/null; then
    echo "The app closed within 10 seconds of its start." >&2
    xcrun simctl spawn "$id" log show --last 1m --style compact --predicate 'process == "FormBuilder.Mobile"' | tail -60 >&2
    exit 1
fi
echo "$id"
