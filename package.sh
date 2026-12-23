#!/bin/bash
set -euo pipefail

cd "$(dirname "$0")"
app=$(bash build.sh --universal)
package="$PWD/build/视频下载器 1.8.1 安装包"
archive="$package.zip"
mkdir -p "$package"
/usr/bin/ditto "$app" "$package/视频下载器.app"
/usr/bin/install -m 755 install.command "$package/Install 安装.command"
/usr/bin/ditto -c -k --keepParent "$package" "$archive"
printf '%s\n' "$archive"
