#!/usr/bin/env bash
# Makes the key that signs release packages, in ~/.config/inform-signing, and prints the commands that
# give it to CI. Never replaces a key: phones refuse an update that another key signed.
#   Mobile/scripts/signing-key.sh [folder]
set -euo pipefail
folder=${1:-$HOME/.config/inform-signing}
keytool=${JAVA_HOME:-$HOME/.local/jdk/21}/bin/keytool
umask 077
mkdir -p "$folder"
if [ -e "$folder/release.keystore" ]; then
    echo "There is a key already: $folder/release.keystore"
else
    openssl rand -hex 24 > "$folder/password"
    "$keytool" -genkeypair -keystore "$folder/release.keystore" -storetype PKCS12 -alias inform -keyalg RSA -keysize 4096 \
        -validity 10000 -dname "CN=Inform" -storepass:file "$folder/password" -keypass:file "$folder/password" 2> /dev/null
    echo "Made $folder/release.keystore, and its password in $folder/password."
fi
cat <<TEXT

Keep a copy of both files in a safe place. Without them, nobody can update an installed app.
To let CI sign, run:

  base64 -w0 $folder/release.keystore | gh secret set ANDROID_KEYSTORE
  gh secret set ANDROID_SIGNING_PASSWORD < $folder/password
  gh variable set MOBILE_SERVER_URL --body https://<your server>
TEXT
