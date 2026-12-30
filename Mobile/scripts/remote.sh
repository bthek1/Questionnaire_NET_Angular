#!/usr/bin/env bash
# The emulator on another machine, over SSH (Docs/mobile.md, "The emulator on another machine").
# start: emulator there, tunnel here, then wait until Android can reach `just dev`. Safe to run again.
# stop: ends the emulator and the tunnel that start made, and nothing else.
#   Mobile/scripts/remote.sh start|stop
set -euo pipefail
host=${EMULATOR_HOST:-emulator-host}
adb=${ANDROID_HOME:-$HOME/Android/Sdk}/platform-tools/adb
socket=${XDG_RUNTIME_DIR:-/tmp}/inform-emulator-tunnel-$UID
unit=inform-emulator

# Without the forwards of ~/.ssh/config, which only the tunnel may hold.
remote() { timeout 30 ssh -o BatchMode=yes -o ConnectTimeout=8 -o ClearAllForwardings=yes "$host" "$@"; }
device() { timeout 10 "$adb" -e "$@" 2> /dev/null; }
fail() { echo "$1" >&2; exit 1; }

start_emulator() {
    remote bash -s "$unit" <<'REMOTE'
unit=$1
sdk=${ANDROID_HOME:-$HOME/Android/Sdk}
"$sdk/platform-tools/adb" start-server > /dev/null 2>&1
if pgrep qemu-system > /dev/null; then echo "Emulator: running already."; exit; fi
window=(-no-window)
if systemctl --user show-environment | grep -qE '^(WAYLAND_)?DISPLAY='; then window=(); fi
# The emulator's memory grows while it runs. The limit ends the emulator, not the desktop beside it;
# 3500M was too low. Docs/mobile.md has the measurements.
systemd-run --user --quiet --unit="$unit" --collect -p MemoryMax=4500M -p MemorySwapMax=0 \
    "$sdk/emulator/emulator" -avd inform-api36 "${window[@]}" -gpu swiftshader_indirect \
    -no-audio -no-boot-anim -no-snapshot-save -memory 2048 -cores 3 || exit 1
if [ ${#window[@]} = 0 ]; then echo "Emulator: started, in a window."; else echo "Emulator: started, without a window."; fi
REMOTE
}

# Comes before any adb command: without a tunnel, adb starts a server here that takes the port.
open_tunnel() {
    if ssh -S "$socket" -O check "$host" 2> /dev/null; then echo "Tunnel: open already."; return; fi
    local holder
    holder=$(ss -Hltnp 'sport = :5037')
    case $holder in
        '') ;;
        *'"ssh"'*) echo "Tunnel: using the one that is open already."; return ;;
        *) fail "Port 5037 is taken, probably by a local adb server. Stop it, then try again: $adb kill-server" ;;
    esac
    ssh -f -N -M -S "$socket" -o BatchMode=yes -o ConnectTimeout=8 "$host" > /dev/null 2>&1 < /dev/null \
        || fail "No SSH connection to $host."
    [ -n "$(ss -Hltn 'sport = :5037')" ] || fail "The tunnel does not forward port 5037: check $host in ~/.ssh/config."
    echo "Tunnel: opened."
}

wait_for_android() {
    local begin=$SECONDS
    until [ "$(device shell getprop sys.boot_completed | tr -d '\r')" = 1 ]; do
        remote pgrep qemu-system > /dev/null || fail "The emulator stopped. On $host: journalctl --user -u $unit -n 20"
        [ $((SECONDS - begin)) -lt 240 ] || fail "No boot in 4 minutes. On $host: journalctl --user -u $unit -n 20"
        sleep 3
    done
    # The network comes up some seconds after the boot.
    until device shell '(echo -e "GET /api/health HTTP/1.0\r\n\r\n"; sleep 1) | nc 10.0.2.2 4200' | grep -q ' 200 '; do
        [ $((SECONDS - begin)) -lt 300 ] || fail "Android runs, but does not reach just dev at 10.0.2.2:4200: check the RemoteForward of $host in ~/.ssh/config."
        sleep 2
    done
    echo "Android: ready, and reaches just dev ($((SECONDS - begin)) s)."
}

case ${1:-} in
    start)
        curl -fs -m 10 -o /dev/null http://localhost:4200/api/health || fail "Nothing answers on :4200/api/health. Start just dev first."
        start_emulator || fail "Could not start the emulator on $host."
        open_tunnel
        wait_for_android
        ;;
    stop)
        remote "systemctl --user stop $unit 2> /dev/null" || true
        ssh -S "$socket" -O exit "$host" 2> /dev/null || true
        echo "Stopped the emulator and the tunnel of just mobile-remote."
        ;;
    *) fail "Usage: remote.sh start|stop" ;;
esac
