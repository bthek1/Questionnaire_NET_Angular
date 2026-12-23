#!/usr/bin/env bash
# Generates the API clients of the endpoints the app uses from Backend/openapi/*.json (Kiota).
#   scripts/api.sh          write them to src/FormBuilder.Mobile.Core/Api
#   scripts/api.sh --check  fail if the committed clients differ from the documents
# A new endpoint for the app: add its path here, then run `just mobile-api`.
set -euo pipefail
cd "$(dirname "$0")/.."
openapi=../Backend/openapi
out=src/FormBuilder.Mobile.Core/Api
if [ "${1:-}" = --check ]; then out=$(mktemp -d); trap 'rm -rf "$out"' EXIT; fi

form=(
    '/api/health#GET'
    '/api/public/**#GET'
    '/api/share-links/{token}#GET'
    '/api/forms#GET' '/api/forms/counts#GET' '/api/batteries#GET'
    '/api/tenants/{tenant}/forms#GET' '/api/tenants/{tenant}/forms/counts#GET' '/api/tenants/{tenant}/batteries#GET'
    '/api/tenants/{tenant}/forms/by-token/{token}#GET' '/api/tenants/{tenant}/batteries/by-token/{token}#GET'
)
auth=(
    '/api/auth/health#GET' '/api/auth/config#GET' '/api/auth/token#POST'
    '/api/auth/login#POST' '/api/auth/logout#POST' '/api/auth/register#POST'
    '/api/auth/forgotPassword#POST' '/api/auth/resetPassword#POST'
    '/api/auth/manage/info' '/api/auth/resendConfirmationEmail#POST'
)

generate() { # <document> <folder> <client class> <paths...>
    local doc=$1 dir=$2 class=$3; shift 3
    local include=(); for p in "$@"; do include+=(-i "$p"); done
    dotnet kiota generate -l CSharp -d "$openapi/$doc" -o "$out/$dir" -c "$class" \
        -n "FormBuilder.Mobile.Core.Api.$dir" --exclude-backward-compatible --clean-output \
        --log-level Error "${include[@]}" > /dev/null
}

dotnet tool restore > /dev/null
generate FormBuilder.FormApi.json Form FormApiClient "${form[@]}"
generate FormBuilder.AuthApi.json Auth AuthApiClient "${auth[@]}"

if [ "${1:-}" = --check ]; then
    # The lock files name their document by a path relative to the output, so they differ here.
    if ! diff -r -x kiota-lock.json src/FormBuilder.Mobile.Core/Api/Form "$out/Form" > /dev/null \
        || ! diff -r -x kiota-lock.json src/FormBuilder.Mobile.Core/Api/Auth "$out/Auth" > /dev/null; then
        echo "The mobile API clients are out of date. Run: just mobile-api"
        exit 1
    fi
    echo "The mobile API clients match Backend/openapi."
fi
