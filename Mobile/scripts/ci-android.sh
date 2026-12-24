#!/usr/bin/env bash
# Both kinds of checks on CI's emulator. The Appium tests also run after a failed adb check, so that
# one run shows everything that is wrong.
#   Mobile/scripts/ci-android.sh <apk>
cd "$(dirname "$0")/../.." || exit
status=0
python3 Mobile/scripts/device.py "$1" --server http://10.0.2.2:4200 --live || status=1
Mobile/scripts/appium.sh -s || status=1
exit $status
