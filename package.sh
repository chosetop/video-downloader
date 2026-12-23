#!/bin/bash
set -euo pipefail

cd "$(dirname "$0")"
if [[ $# -gt 1 || ( $# -eq 1 && ${1:-} != --dmg ) ]]; then
  echo "Usage: bash package.sh [--dmg]" >&2
  exit 2
fi

app=$(bash build.sh --universal)
version=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$app/Contents/Info.plist")
package="$PWD/build/视频下载器 $version 安装包"
if [[ ${1:-} == --dmg ]]; then
  archive="$package.dmg"
  # Use the same Command Line Tools SDK as build.sh for the Finder artwork.
  sdk="$(xcode-select -p)/SDKs/MacOSX.sdk"
  if [[ -z ${SDKROOT:-} && -d "$sdk" ]]; then export SDKROOT="$sdk"; fi
  python3 macOS/dmg.py "$app" "$archive"
else
  archive="$package.zip"
  staging=$(mktemp -d "$PWD/build/.package.XXXXXX")
  trap 'rm -R -- "$staging"' EXIT
  folder="$staging/$(basename "$package")"
  /usr/bin/ditto "$app" "$folder/视频下载器.app"
  /usr/bin/install -m 755 install.command "$folder/Install 安装.command"
  /usr/bin/ditto -c -k --norsrc --keepParent "$folder" "$archive"
fi
printf '%s\n' "$archive"
