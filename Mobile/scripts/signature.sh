#!/usr/bin/env bash
# Shows who signed an Android package. With "release" it fails for Android's debug key, which every
# developer machine makes for itself: a phone refuses an update that another key signed.
#   Mobile/scripts/signature.sh <apk> [release]
set -euo pipefail
sdk=${ANDROID_HOME:-$HOME/Android/Sdk}
apksigner=$(ls "$sdk"/build-tools/*/apksigner | sort -V | tail -1)
export PATH="${JAVA_HOME:-$HOME/.local/jdk/21}/bin:$PATH"
signer=$("$apksigner" verify --print-certs "$1" | grep -E "certificate (DN|SHA-256)")
echo "$signer"
if [ "${2:-}" = release ] && grep -q "CN=Android Debug" <<< "$signer"; then
    echo "This package has the debug signature."
    exit 1
fi
