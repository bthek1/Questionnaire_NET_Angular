#!/usr/bin/env bash
# Builds the release package for phones and checks its signature.
#   Mobile/scripts/release.sh <https server address> [version code]
# Signs with MOBILE_KEYSTORE (default: the file of signing-key.sh) and ANDROID_SIGNING_PASSWORD
# (default: the password file next to it). Without a key it gets Android's debug signature, which is
# only good for a try on your own phone.
set -euo pipefail
cd "$(dirname "$0")/.."
server=$1 version=${2:-1}
folder=$HOME/.config/inform-signing
keystore=${MOBILE_KEYSTORE:-$folder/release.keystore}
[[ $server == https://* ]] || { echo "The server address must start with https://."; exit 1; }

signing=()
if [ -f "$keystore" ]; then
    export ANDROID_SIGNING_PASSWORD=${ANDROID_SIGNING_PASSWORD:-$(cat "$folder/password")}
    # env: keeps the password out of the command line and the build log.
    signing=(-p:AndroidKeyStore=true "-p:AndroidSigningKeyStore=$keystore" -p:AndroidSigningKeyAlias=inform
        -p:AndroidSigningStorePass=env:ANDROID_SIGNING_PASSWORD -p:AndroidSigningKeyPass=env:ANDROID_SIGNING_PASSWORD)
fi
# One build process: the trimmer runs out of memory beside other builds.
dotnet build src/FormBuilder.Mobile -f net11.0-android -c Release -m:1 -r android-arm64 -v q --nologo \
    -p:ServerUrl="$server" -p:ApplicationVersion="$version" "${signing[@]}"
apk=$(ls src/FormBuilder.Mobile/bin/Release/net11.0-android/android-arm64/*-Signed.apk)
scripts/signature.sh "$apk" ${signing:+release}
echo "$(du -m "$apk" | cut -f1) MB  Mobile/$apk"
