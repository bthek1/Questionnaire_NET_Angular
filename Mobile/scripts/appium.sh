#!/usr/bin/env bash
# The Appium tests (Mobile/tests/device) on the running emulator or phone, against the app that is
# installed there. Installs a pinned Appium in ~/.cache/inform-appium on the first run, starts its
# server, runs pytest, and stops the server.
#   Mobile/scripts/appium.sh [pytest arguments]
#   MOBILE_SIMULATOR=<id> Mobile/scripts/appium.sh ...   the tests in tests/ios, on that iPhone simulator (macOS)
# Needs the servers of just dev on :4200. With the emulator on another machine, the SSH tunnel also
# needs -L 8200 and -L 8201 (Docs/mobile.md).
set -euo pipefail
cd "$(dirname "$0")/.."
appium=4.1.0
if [ -n "${MOBILE_SIMULATOR:-}" ]; then
    tests=tests/ios driver=appium-xcuitest-driver@13.13.1 insecure=()
else
    tests=tests/device driver=appium-uiautomator2-driver@10.11.0
    insecure=(--allow-insecure=uiautomator2:chromedriver_autodownload,uiautomator2:adb_shell)
fi
export APPIUM_HOME=${APPIUM_HOME:-$HOME/.cache/inform-appium}
export ANDROID_HOME=${ANDROID_HOME:-$HOME/Android/Sdk}
export JAVA_HOME=${JAVA_HOME:-$HOME/.local/jdk/21}
# Node 24 from Frontend/.nvmrc. CI has it on the PATH, next to an nvm that does not know it.
node=$(cat ../Frontend/.nvmrc)
if [[ $(node --version 2> /dev/null) != "v$node."* ]]; then . "$HOME/.nvm/nvm.sh" && nvm use "$node" > /dev/null; fi

if ! grep -qs "$appium $driver" "$APPIUM_HOME/versions"; then
    mkdir -p "$APPIUM_HOME"
    npm install --prefix "$APPIUM_HOME" --no-fund --no-audit --loglevel error "appium@$appium" "$driver"
    echo "$appium $driver" > "$APPIUM_HOME/versions"
fi

mkdir -p test-results
# The first iOS session builds WebDriverAgent and gets no answer until then: more than the default 600 s in CI.
"$APPIUM_HOME/node_modules/.bin/appium" server --address 127.0.0.1 --port 4723 --log-timestamp --keep-alive-timeout 1200 \
    ${insecure[@]+"${insecure[@]}"} > test-results/appium.log 2>&1 &
server=$!
trap 'kill $server 2>/dev/null || true' EXIT
for _ in $(seq 60); do
    curl -sf http://127.0.0.1:4723/status > /dev/null && break
    kill -0 $server 2>/dev/null || { cat test-results/appium.log; exit 1; }
    sleep 0.5
done
uv run --no-project --with pytest==9.2.0 --with Appium-Python-Client==6.7.12 --with pillow==13.0.0 \
    pytest "$tests" -p no:cacheprovider "$@"
