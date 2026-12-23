#!/usr/bin/env bash
# Installs what the mobile app needs, in the home folder (no sudo): the .NET SDK of global.json,
# the maui-android workload, Microsoft OpenJDK 21, the Android SDK, the emulator and one image.
# Safe to run again: each step checks first.
set -euo pipefail
cd "$(dirname "$0")/.."

sdk=$(python3 -c "import json;print(json.load(open('global.json'))['sdk']['version'])")
android_home=${ANDROID_HOME:-$HOME/Android/Sdk}
jdk=${JAVA_HOME:-$HOME/.local/jdk/21}
image="system-images;android-36;google_apis;x86_64"
avd=inform-api36
before=$(df -BM --output=used / | tail -1 | tr -dc 0-9)

if ! dotnet --list-sdks | grep -q "^${sdk%.*}"; then
    echo "Installing the .NET SDK $sdk"
    curl -fsSL https://dot.net/v1/dotnet-install.sh | bash -s -- --version "$sdk" --install-dir "$HOME/.dotnet"
fi

if ! dotnet workload list | grep -q maui-android; then
    dotnet workload install maui-android
fi

if [ ! -x "$jdk/bin/java" ]; then
    echo "Installing Microsoft OpenJDK 21 to $jdk"
    mkdir -p "$HOME/.local/jdk"
    curl -fsSL https://aka.ms/download-jdk/microsoft-jdk-21-linux-x64.tar.gz | tar -xz -C "$HOME/.local/jdk"
    ln -sfn "$(ls -d "$HOME"/.local/jdk/jdk-21* | tail -1)" "$HOME/.local/jdk/21"
fi

# The Android SDK packages that this project needs (platform, build tools, platform tools).
dotnet build src/FormBuilder.Mobile -t:InstallAndroidDependencies -f net11.0-android \
    -p:AndroidSdkDirectory="$android_home" -p:JavaSdkDirectory="$jdk" -p:AcceptAndroidSDKLicenses=True -v q --nologo

sdkmanager=$(ls "$android_home"/cmdline-tools/*/bin/sdkmanager | tail -1)
export JAVA_HOME=$jdk
if [ ! -d "$android_home/system-images/android-36/google_apis/x86_64" ]; then
    yes | "$sdkmanager" --sdk_root="$android_home" --install emulator "$image" > /dev/null 2>&1
fi
if [ ! -d "$HOME/.android/avd/$avd.avd" ]; then
    # avdmanager prints a stack trace about the newer platform's package.xml and exits non-zero,
    # but creates the device. The folder is the check.
    echo no | "$(dirname "$sdkmanager")/avdmanager" create avd --name "$avd" --package "$image" --device pixel_7 > /dev/null 2>&1 || true
    [ -d "$HOME/.android/avd/$avd.avd" ] || { echo "Could not create the emulator $avd"; exit 1; }
fi

after=$(df -BM --output=used / | tail -1 | tr -dc 0-9)
echo "Ready: SDK $sdk, maui-android, JDK $("$jdk/bin/java" -version 2>&1 | head -1 | cut -d'"' -f2), emulator $avd."
echo "Disk used by this run: $((after - before)) MB. Free: $(df -h --output=avail / | tail -1 | tr -d ' ')."
if [ ! -e /dev/kvm ]; then
    echo "/dev/kvm is missing: the emulator cannot start here. See Docs/mobile.md."
fi
